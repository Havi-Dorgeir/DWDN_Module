"""Clean owner-supplied lute MIDI files into a separate directory.

Requires mido. The output preserves filenames, tracks, note starts and all
unrelated events. A Greensleeves reference is copied byte for byte.
"""

import argparse
from bisect import bisect_right
from collections import defaultdict, deque
from dataclasses import dataclass
from hashlib import sha256
import json
from math import ceil
from pathlib import Path
import shutil
from statistics import median
import tempfile

import mido

MIN_NOTE_US = 50_000
REFERENCE_NAME = "greensleeves.mid"
REFERENCE_SHA256 = "b4b92fd289f1e20cbd19e2ed68c0a87c4f7d91b9623a65468d5bb1a916a6f798"


@dataclass(frozen=True)
class Event:
    tick: int
    index: int
    message: object


@dataclass(frozen=True)
class Note:
    onset: Event
    release: Event


def track_events(track):
    tick = 0
    events = []
    for index, message in enumerate(track):
        tick += message.time
        events.append(Event(tick, index, message))
    return events


class TempoMap:
    def __init__(self, ticks_per_beat, tracks):
        # Track order and event order break ties, as in the game's parser.
        changes = {0: 500_000}
        for track in tracks:
            for event in track:
                if event.message.type == "set_tempo":
                    if event.message.tempo <= 0:
                        raise ValueError(f"Invalid tempo at tick {event.tick}")
                    changes[event.tick] = event.message.tempo
        self.ppq = ticks_per_beat
        self.ticks = sorted(changes)
        self.tempos = [changes[tick] for tick in self.ticks]
        self.elapsed = [0]
        for i in range(1, len(self.ticks)):
            interval = self.ticks[i] - self.ticks[i-1]
            self.elapsed.append(self.elapsed[-1] + interval * self.tempos[i-1])

    def scaled_microseconds(self, tick):
        i = bisect_right(self.ticks, tick) - 1
        return self.elapsed[i] + (tick - self.ticks[i]) * self.tempos[i]

    def duration(self, note):
        return self.scaled_microseconds(note.release.tick) - self.scaled_microseconds(note.onset.tick)

    def is_click(self, note):
        # Both sides use units of microseconds multiplied by ticks per beat.
        return self.duration(note) < MIN_NOTE_US * self.ppq


def pair_notes(events):
    by_pitch = defaultdict(list)
    active = defaultdict(deque)
    for event in events:
        message = event.message
        if message.type not in ("note_on", "note_off"):
            continue
        key = (message.channel, message.note)
        if message.type == "note_on" and message.velocity > 0:
            active[key].append(event)
        else:
            if not active[key]:
                raise ValueError(f"Unpaired note release at tick {event.tick}, channel/pitch {key}")
            # SMF has no note IDs. Match overlapping retriggers in onset order.
            by_pitch[key].append(Note(active[key].popleft(), event))
    if any(active.values()):
        raise ValueError("Unreleased note at end of track")
    return by_pitch


def velocity_summary(values):
    return {"min": min(values), "median": median(values)} if values else {"min": None, "median": None}


def velocity_cutoff(kept_velocities):
    middle = median(kept_velocities) if kept_velocities else 0
    return min(ceil(middle), max(60, ceil(.75 * middle)))


def lift_velocity(velocity, cutoff):
    if velocity >= cutoff:
        return velocity
    # Close four fifths of the distance while keeping the low dynamics ordered.
    return velocity + (4 * (cutoff - velocity) + 2) // 5


def clean_track(events, by_pitch, timing, cutoff):
    removed = {event.index for event in events if event.message.type == "pitchwheel"}
    clicks = 0
    releases = {}
    velocities = {}
    expected_notes = {}
    for key, notes in by_pitch.items():
        kept = [note for note in notes if not timing.is_click(note)]
        expected_notes[key] = []
        next_kept_index = 0
        previous = None
        for note in notes:
            if next_kept_index < len(kept) and note is kept[next_kept_index]:
                next_kept_index += 1
                previous = note
                velocities[note.onset.index] = lift_velocity(note.onset.message.velocity, cutoff)
                continue
            clicks += 1
            removed.update((note.onset.index, note.release.index))
            if previous is None or previous.release.tick > note.onset.tick:
                continue
            end = note.release.tick
            if next_kept_index < len(kept):
                end = min(end, kept[next_kept_index].onset.tick)
            old_end = releases.get(previous.release.index, previous.release.tick)
            if end > old_end:
                releases[previous.release.index] = end
        for note in kept:
            expected_notes[key].append((
                note.onset.tick,
                releases.get(note.release.index, note.release.tick),
                velocities[note.onset.index],
            ))

    output = []
    for event in events:
        if event.index in removed:
            continue
        message = event.message
        if event.index in velocities:
            message = message.copy(velocity=velocities[event.index])
        output.append(Event(releases.get(event.index, event.tick), event.index, message))
    output.sort(key=lambda event: (event.tick, event.index))
    delta_track = mido.MidiTrack()
    previous_tick = 0
    for event in output:
        delta_track.append(event.message.copy(time=event.tick-previous_tick))
        previous_tick = event.tick
    return delta_track, output, expected_notes, clicks, len(releases)


def verify_output(path, timing, expected_tracks, expected_notes):
    result = mido.MidiFile(path)
    if len(result.tracks) != len(expected_tracks):
        raise ValueError("Track count changed")
    for track, expected, pairs in zip(result.tracks, expected_tracks, expected_notes):
        actual = track_events(track)
        actual_events = [(e.tick, e.message.copy(time=0)) for e in actual]
        expected_events = [(e.tick, e.message.copy(time=0)) for e in expected]
        if actual_events != expected_events:
            raise ValueError("An event changed time, order or data during MIDI serialization")
        if any(event.message.type == "pitchwheel" for event in actual):
            raise ValueError("A pitchwheel message remains")
        actual_pairs = {}
        for key, notes in pair_notes(actual).items():
            if any(timing.is_click(note) for note in notes):
                raise ValueError("A note shorter than 50 ms remains")
            actual_pairs[key] = [(n.onset.tick, n.release.tick, n.onset.message.velocity) for n in notes]
        if actual_pairs != {key: notes for key, notes in pairs.items() if notes}:
            raise ValueError("A retained note's start, end or velocity changed unexpectedly")


def clean_file(source, destination):
    midi = mido.MidiFile(source)
    if midi.type not in (0, 1) or midi.ticks_per_beat <= 0:
        raise ValueError("The game requires synchronous SMF type 0 or 1 with positive PPQN")
    tracks = [track_events(track) for track in midi.tracks]
    timing = TempoMap(midi.ticks_per_beat, tracks)
    note_tracks = [pair_notes(events) for events in tracks]
    notes = [note for group in note_tracks for voice in group.values() for note in voice]
    before = [note.onset.message.velocity for note in notes]
    kept = [note for note in notes if not timing.is_click(note)]
    cutoff = velocity_cutoff([note.onset.message.velocity for note in kept])
    after = [lift_velocity(note.onset.message.velocity, cutoff) for note in kept]
    expected_tracks = []
    expected_notes = []
    clicks = tails = 0
    for i, (events, by_pitch) in enumerate(zip(tracks, note_tracks)):
        track, expected, pairs, removed_notes, extended_notes = clean_track(events, by_pitch, timing, cutoff)
        midi.tracks[i] = track
        expected_tracks.append(expected)
        expected_notes.append(pairs)
        clicks += removed_notes
        tails += extended_notes
    bends = sum(event.message.type == "pitchwheel" for track in tracks for event in track)

    with tempfile.NamedTemporaryFile(dir=destination.parent, delete=False) as temp:
        scratch = Path(temp.name)
    try:
        midi.save(scratch)
        verify_output(scratch, timing, expected_tracks, expected_notes)
        scratch.replace(destination)
    finally:
        scratch.unlink(missing_ok=True)
    return {
        "file": source.name,
        "removed_clicks": clicks,
        "extended_tails": tails,
        "removed_pitchwheel": bends,
        "velocity_before": velocity_summary(before),
        "velocity_after": velocity_summary(after),
        "velocity_cutoff": cutoff,
        "velocity_raised": sum(n.onset.message.velocity != v for n, v in zip(kept, after)),
        "retained_notes": len(kept),
        "retained_starts_unchanged": True,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-dir", type=Path, required=True)
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--report-json", type=Path)
    args = parser.parse_args()
    if args.source_dir.resolve() == args.output_dir.resolve():
        parser.error("Choose a separate output directory")
    sources = sorted(p for p in args.source_dir.iterdir() if p.is_file() and p.suffix.lower() == ".mid")
    if not sources:
        parser.error(f"No .mid files in {args.source_dir}")
    args.output_dir.mkdir(parents=True, exist_ok=True)
    statistics = []
    for source in sources:
        dest = args.output_dir / source.name
        if source.name.casefold() == REFERENCE_NAME:
            digest = sha256(source.read_bytes()).hexdigest()
            if digest != REFERENCE_SHA256:
                parser.error(f"Unexpected reference hash for {source}")
            shutil.copyfile(source, dest)
            continue
        stats = clean_file(source, dest)
        statistics.append(stats)
        print(json.dumps(stats, ensure_ascii=False))
    if args.report_json:
        args.report_json.write_text(json.dumps(statistics, ensure_ascii=False, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
