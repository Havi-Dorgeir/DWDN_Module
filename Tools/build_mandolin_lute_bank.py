"""Build the positional lute bank with Python 3.10+, numpy, scipy and soundfile.

Run: python build_mandolin_lute_bank.py --output PATH [--strings PATH] [--report PATH]
The output directory can be a staging directory. Install the verified OGGs from
there into ModuleSounds/dwdn_lute.
"""

import argparse
from dataclasses import dataclass
from fractions import Fraction
import json
from pathlib import Path
import re
import tempfile
import xml.etree.ElementTree as ET

import numpy as np
from scipy.signal import butter, resample_poly, sosfiltfilt
import soundfile as sf


MODULE = Path(__file__).resolve().parents[1]
RATE = 44_100
DURATION = 2.8
NOTES = range(48, 85)
LAYERS = {"soft": ("piano", -11), "loud": ("forte", -5)}
PITCH_CLASSES = ("C", "Cs", "D", "Ds", "E", "F", "Fs", "G", "Gs", "A", "As", "B")
TAKE_NAME = re.compile(
    r"(mandolin|guitar)_([A-G]s?)(\d)_(very-long|long|normal)_(piano|forte)_normal"
)
DURATION_ORDER = ("very-long", "long", "normal")
RUMBLE_FILTER = butter(4, 70, "highpass", fs=RATE, output="sos")
GUITAR_UPPER_MIDS = butter(2, 550, "highpass", fs=RATE, output="sos")


@dataclass(frozen=True)
class Take:
    path: Path
    note: int
    duration: str
    dynamic: str


def find_takes(directory):
    takes = []
    for path in sorted(directory.glob("*.mp3")):
        match = TAKE_NAME.fullmatch(path.stem)
        if match:
            _, pitch, octave, duration, dynamic = match.groups()
            note = (int(octave) + 1) * 12 + PITCH_CLASSES.index(pitch)
            takes.append(Take(path, note, duration, dynamic))
    return takes


def choose_source(takes, note, dynamic):
    # If the dynamic is unavailable, keep the plucked articulation.
    matching = [take for take in takes if take.dynamic == dynamic]
    return min(matching or takes, key=lambda x: (
        abs(x.note - note), DURATION_ORDER.index(x.duration)
    ))


def read_pluck(take, note):
    channels, source_rate = sf.read(take.path, dtype="float64", always_2d=True)
    mono = channels.mean(axis=1)
    pitch_ratio = 2 ** ((note - take.note) / 12)
    ratio = Fraction(RATE / (source_rate * pitch_ratio)).limit_denominator(1000)
    waveform = resample_poly(mono, ratio.numerator, ratio.denominator)
    # Sub-bass handling noise precedes some takes and can mask the real onset.
    waveform = sosfiltfilt(RUMBLE_FILTER, waveform)

    # Find the sustained rise of the pluck rather than an isolated handling click.
    peak = np.max(np.abs(waveform))
    if not np.isfinite(peak) or peak == 0:
        raise ValueError(f"Invalid source waveform: {take.path}")
    hop = round(RATE * 0.0025)
    if len(waveform) < 8 * hop:
        raise ValueError(f"Source is too short to detect the onset: {take.path}")
    sum_squares = np.cumsum(np.pad(waveform ** 2, (1, 0)))
    starts = np.arange(0, len(waveform) - 4 * hop, hop)
    energy = sum_squares[starts + 4 * hop] - sum_squares[starts]
    rms = np.sqrt(np.maximum(energy, 0) / (4 * hop))
    threshold = np.max(rms)
    clear = np.flatnonzero((rms[:-3] > threshold * 0.12) & (rms[3:] > threshold * 0.12))
    trigger = clear[0] if clear.size else np.argmax(rms)
    lookback = max(0, trigger - 6)
    quiet = np.flatnonzero(rms[lookback:trigger] < threshold * 0.025)
    onset = starts[lookback + quiet[-1]] if quiet.size else starts[trigger]
    start = max(0, onset - round(RATE * 0.0025))
    return waveform[start:start + round(RATE * DURATION)]


def render(take, note, target_db, guitar_boost_db):
    waveform = read_pluck(take, note)
    if guitar_boost_db:
        # Bring the guitar's upper harmonics closer to the first mandolin notes.
        upper_mids = sosfiltfilt(GUITAR_UPPER_MIDS, waveform)
        waveform += (10 ** (guitar_boost_db / 20) - 1) * upper_mids
    fade_in = round(RATE * 0.0025)
    fade_out = round(RATE * 0.30)
    if len(waveform) < fade_in + fade_out:
        raise ValueError(f"Source is too short after trimming: {take.path}")
    waveform[:fade_in] *= np.sin(np.linspace(0, np.pi / 2, fade_in)) ** 2
    waveform[-fade_out:] *= np.cos(np.linspace(0, np.pi / 2, fade_out)) ** 2
    waveform *= 10 ** (target_db / 20) / np.max(np.abs(waveform))
    # Keep any short recorded decay intact and pad only after it has faded to zero.
    return np.pad(waveform, (0, max(0, round(RATE * 2.2) - len(waveform))))


def check_clip(path):
    info = sf.info(path)
    waveform, rate = sf.read(path, dtype="float64")
    if (info.format, info.subtype, info.channels, rate) != ("OGG", "VORBIS", 1, RATE):
        raise ValueError(f"Unexpected audio format: {path}")
    if not 2.2 <= len(waveform) / rate <= DURATION:
        raise ValueError(f"Unexpected duration: {path}")
    if not np.isfinite(waveform).all() or np.max(np.abs(waveform)) >= 1:
        raise ValueError(f"Clipped or non-finite audio: {path}")
    return {
        "duration_s": len(waveform) / rate,
        "peak_dbfs": float(20 * np.log10(np.max(np.abs(waveform)))),
        "rms_dbfs": float(20 * np.log10(np.sqrt(np.mean(waveform ** 2)))),
    }


def check_names(output):
    expected = {f"note_{note}_{layer}.ogg" for note in NOTES for layer in LAYERS}
    prefix = "dwdn_lute/"
    xml = ET.parse(MODULE / "ModuleData/module_sounds.xml")
    events = [
        (node.get("path")[len(prefix):], node.get("name"))
        for node in xml.iter("module_sound") if node.get("path", "").startswith(prefix)
    ]
    if len(events) != len(expected) or set(events) != {
        (name, f"dwdn/lute/{Path(name).stem}") for name in expected
    }:
        raise ValueError("The note bank and module_sounds.xml do not agree")
    existing = {p.name for p in output.glob("*.ogg")}
    if existing and existing != expected:
        raise ValueError(f"Unexpected output inventory: missing={expected - existing}, extra={existing - expected}")


def build(strings, output):
    check_names(output)
    mandolin = find_takes(strings / "mandolin")
    if not mandolin:
        raise ValueError("No normal mandolin takes found")
    lowest_mandolin = min(take.note for take in mandolin)
    guitar = find_takes(strings / "guitar") if min(NOTES) < lowest_mandolin - 4 else []
    if min(NOTES) < lowest_mandolin - 4 and not guitar:
        raise ValueError("The lowest notes require normal guitar takes")
    output.mkdir(parents=True, exist_ok=True)
    report = {}
    with tempfile.TemporaryDirectory(prefix="mandolin-", dir=output) as temp:
        staging = Path(temp)
        for note in NOTES:
            uses_guitar = note < lowest_mandolin - 4
            takes = guitar if uses_guitar else mandolin
            guitar_boost_db = max(0, 5 - 1.5 * (lowest_mandolin - 5 - note)) if uses_guitar else 0
            for layer, (dynamic, target) in LAYERS.items():
                take = choose_source(takes, note, dynamic)
                name = f"note_{note}_{layer}.ogg"
                path = staging / name
                sf.write(path, render(take, note, target, guitar_boost_db), RATE, subtype="VORBIS",
                         compression_level=0.8)
                report[name] = {
                    "source": take.path.relative_to(strings).as_posix(),
                    "shift_semitones": note - take.note,
                    **check_clip(path),
                }
        for name in report:
            (staging / name).replace(output / name)
    check_names(output)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--strings", type=Path, default=Path.home() / "Downloads/Strings")
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    report = build(args.strings, args.output)
    if args.report:
        args.report.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    for layer in LAYERS:
        rows = [row for name, row in report.items() if name.endswith(f"_{layer}.ogg")]
        print(f"{layer}: {len(rows)} files")
        for field in ("duration_s", "peak_dbfs", "rms_dbfs"):
            values = [row[field] for row in rows]
            print(f"  {field}: {min(values):.2f} to {max(values):.2f}")


if __name__ == "__main__":
    main()
