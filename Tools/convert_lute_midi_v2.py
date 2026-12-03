"""Arrange the lute repertoire from MP3 and cached htdemucs_6s stems.

Run with Python 3.11 and numpy, scipy, librosa, soundfile, mido, torch and
torchcrepe. Demucs is needed only for missing stems. For a dry run, pass
--output-dir to write to a staging directory. CUDA is the default. The game sample bank is used to
estimate the energy of the two fixed velocity layers.
"""

import argparse
from dataclasses import dataclass, replace
from math import ceil, gcd
from pathlib import Path
import tempfile

import librosa
import mido
import numpy as np
from scipy.fft import rfft
from scipy.ndimage import median_filter, uniform_filter1d
from scipy.signal import find_peaks, resample_poly
import soundfile as sf

TRACKS = {
    "Гадявские волки": "gadyavskie_volki",
    "Даэвденский походный марш": "daevdenskiy_pohodnyy_marsh",
    "Де Борн": "de_born",
    "За Всеотца": "za_vseotca",
    "Кодекс Вельможи": "kodeks_velmozhi",
    "Наши идут на Дворусту": "nashi_idut_na_dvorustu",
    "Пехота, запевай": "pehota_zapevay",
    "Пусти меня, десятник!": "pusti_menya_desyatnik",
    "Ночь из Рынды": "noch_iz_ryndy",
    "Слепое зло": "slepoe_zlo",
}
STEMS = ("vocals", "bass", "guitar", "other", "piano")
SR = 22050
F0_SR = 16000
F0_HOP = 160
FRAME_SECONDS = F0_HOP / F0_SR
TICKS = 480
STEPS_PER_BEAT = 4
MIN_LENGTH = .100
MIN_STABLE = .109
LEAD_VELOCITY = (105, 120)
BACKING_VELOCITY = (30, 46)
LUTE_LOUD_THRESHOLD = 75
PROFILES = (
    (6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88),
    (6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17),
)
SCALE_STEPS = ((0, 2, 4, 5, 7, 9, 11), (0, 2, 3, 5, 7, 8, 10))
PITCH_NAMES = "C C# D Eb E F F# G Ab A Bb B".split()


@dataclass
class PhraseNote:
    start: float
    end: float
    pitch: int
    confidence: float


@dataclass
class Note:
    start: int
    end: int
    pitch: int
    velocity: int


@dataclass
class Key:
    tonic: int
    minor: bool

    @property
    def scale(self):
        return {(self.tonic + step) % 12 for step in SCALE_STEPS[self.minor]}

    @property
    def name(self):
        return PITCH_NAMES[self.tonic] + (" minor" if self.minor else " major")

    @property
    def midi_name(self):
        names = (
            "C Db D Eb E F F# G Ab A Bb B", "Cm C#m Dm Ebm Em Fm F#m Gm G#m Am Bbm Bm",
        )
        return names[self.minor].split()[self.tonic]


def load(path):
    audio, rate = sf.read(path, dtype="float32", always_2d=True)
    return librosa.resample(audio.mean(axis=1), orig_sr=rate, target_sr=SR)


def ensure_stems(path, dest, device, model):
    if all((dest / f"{stem}.wav").is_file() for stem in STEMS):
        return model
    import torch
    from demucs.apply import apply_model
    from demucs.pretrained import get_model

    if model is None:
        model = get_model("htdemucs_6s").eval().to(device)
    audio, rate = sf.read(path, dtype="float32", always_2d=True)
    if audio.shape[1] == 1:
        audio = audio.repeat(2, axis=1)
    if rate != model.samplerate:
        divisor = gcd(model.samplerate, rate)
        audio = resample_poly(audio, model.samplerate // divisor, rate // divisor, axis=0)
    mix = torch.from_numpy(audio.T.copy())
    ref = mix.mean(0)
    level = ref.std()
    if level <= 1e-8:
        raise ValueError(f"No signal in {path}")
    estimates = apply_model(model, ((mix - ref.mean()) / level)[None], shifts=1,
                            split=True, overlap=.25, device=device)[0]
    dest.mkdir(parents=True, exist_ok=True)
    for name, estimate in zip(model.sources, estimates):
        temp_path = dest / f"{name}.partial.wav"
        sf.write(temp_path, (estimate.cpu() * level).T.numpy(), model.samplerate, subtype="FLOAT")
        temp_path.replace(dest / f"{name}.wav")
    return model


def track_pitch(audio, device, tracker):
    y = librosa.resample(audio, orig_sr=SR, target_sr=F0_SR)
    level = librosa.feature.rms(y=y, frame_length=640, hop_length=F0_HOP)[0]
    if tracker == "pyin":
        f0, _, confidence = librosa.pyin(
            y, sr=F0_SR, fmin=70, fmax=850, frame_length=1024, hop_length=F0_HOP,
            resolution=.2, fill_na=np.nan,
        )
        threshold = .30
    else:
        import torch
        import torchcrepe

        frame_count = len(level)
        f0, confidence = np.empty(frame_count), np.empty(frame_count)
        chunk_frames, overlap = 2000, 20
        for start in range(0, frame_count, chunk_frames):
            left = max(0, start-overlap)
            end = min(frame_count, start+chunk_frames)
            right = min(len(y), (end+overlap)*F0_HOP)
            freq, prob = torchcrepe.predict(
                torch.from_numpy(y[left*F0_HOP:right])[None], F0_SR, F0_HOP, 70, 850,
                model="full", batch_size=256, device=device, return_periodicity=True,
            )
            f0[start:end] = freq[0, start-left:end-left].numpy()
            confidence[start:end] = prob[0, start-left:end-left].numpy()
        threshold = .53
    confidence = median_filter(confidence, size=5, mode="nearest")
    sounding = (confidence >= threshold) & (level >= max(.0006, np.quantile(level, .85) * .105))
    pitch = librosa.hz_to_midi(np.where(np.isfinite(f0), f0, 1.))
    pitch = median_filter(pitch, size=5, mode="nearest")
    return pitch, confidence, level, sounding


def tuning_offset(pitch, confidence, sounding):
    vector = np.sum(confidence[sounding] * np.exp(2j * np.pi * pitch[sounding]))
    weight = np.sum(confidence[sounding])
    return float(np.angle(vector) / (2 * np.pi)) if abs(vector) > .3 * weight else 0.


def runs(values):
    edges = np.r_[0, np.flatnonzero(np.diff(values)) + 1, len(values)]
    return list(zip(edges[:-1], edges[1:]))


def extract_notes(track, tuning, fallback=False):
    pitch, confidence, level, sounding = track
    rounded = np.where(sounding, np.rint(pitch - tuning), -1).astype(int)
    envelope = uniform_filter1d(level, 4)
    # A dropout inside a sustained vowel is inaudible if the pitch returns and the
    # amplitude never falls between the two voiced parts.
    for left, right in runs(rounded):
        if not (0 < left < right < len(rounded) and rounded[left-1] == rounded[right] >= 0):
            continue
        shoulder = min(envelope[left-1], envelope[right])
        sustained = np.min(envelope[left:right]) > .47 * shoulder
        if right-left <= 5 or (right-left <= 11 and sustained):
            rounded[left:right] = rounded[right]
    # Only a renewed attack after a dip articulates a repeated pitch.
    attack = np.log(np.maximum(envelope, 1e-5))
    rise = attack[6:] - attack[:-6]
    peaks = find_peaks(rise, height=.55 if fallback else .49, distance=15)[0] + 4
    result = []
    min_frames = ceil((.15 if fallback else MIN_STABLE) / FRAME_SECONDS)
    for left, right in runs(rounded):
        if rounded[left] < 0 or right - left < min_frames:
            continue
        centers = [left]
        for peak in peaks[(peaks >= left + min_frames) & (peaks <= right - min_frames)]:
            before = np.max(envelope[max(left, peak-16):peak])
            dip = np.min(envelope[max(left, peak-8):peak])
            after = np.max(envelope[peak:min(right, peak+8)])
            if (peak-centers[-1] >= min_frames and after > .38*np.max(envelope[left:right])
                    and dip < .70 * min(before, after)):
                centers.append(peak)
        for start, end in zip(centers, centers[1:] + [right]):
            stable = np.abs(pitch[start:end] - tuning - rounded[left]) <= .55
            reliability = float(np.median(confidence[start:end]))
            if np.mean(stable) < .76 or (fallback and reliability < .70):
                continue
            start_seconds = max(0., start * FRAME_SECONDS - .015)
            result.append(PhraseNote(start_seconds, end * FRAME_SECONDS - .015,
                                     int(rounded[left]), reliability))
    # A very short octave or fifth between the same notes is usually a partial.
    clean = []
    for note in result:
        if len(clean) >= 2:
            a, partial = clean[-2:]
            if (a.pitch == note.pitch and abs(partial.pitch-a.pitch) in (7, 12, 19, 24)
                    and partial.end-partial.start < .23 and note.start-a.end < .30
                    and partial.confidence < max(a.confidence, note.confidence)):
                clean[-2:] = [replace(a, end=note.end)]
                continue
        clean.append(note)
    return clean


def estimate_key(accompaniment, lead, tuning):
    chord_profile = np.zeros(12)
    chunk = 20 * SR
    for start in range(0, len(accompaniment), chunk):
        chroma = librosa.feature.chroma_stft(
            y=accompaniment[start:start+chunk], sr=SR, n_fft=4096, hop_length=1024, tuning=tuning)
        chord_profile += chroma.sum(axis=1)
    melody_profile = np.bincount([note.pitch % 12 for note in lead],
                                weights=[min(.6, note.end-note.start) for note in lead], minlength=12)
    return match_key(chord_profile / max(chord_profile.sum(), 1e-9) +
                     .65 * melody_profile / max(melody_profile.sum(), 1e-9))


def match_key(profile):
    _, mode, tonic = max(
        (np.dot(profile - np.mean(profile), np.roll(weights, tonic) - np.mean(weights)) / np.std(weights),
         mode, tonic)
        for mode, weights in enumerate(PROFILES) for tonic in range(12))
    return Key(tonic, bool(mode))


class BeatGrid:
    """Map audio time to sixteenth notes and encode variable beat lengths as MIDI tempos."""

    def __init__(self, audio):
        hop = 256
        onset = librosa.onset.onset_strength(y=audio, sr=SR, hop_length=hop)
        _, frames = librosa.beat.beat_track(onset_envelope=onset, sr=SR, hop_length=hop, trim=False)
        beats = librosa.frames_to_time(frames, sr=SR, hop_length=hop)
        period = float(np.median(np.diff(beats))) if len(beats) > 3 else .5
        if not .27 <= period <= .95:
            period = .5
            beats = np.array([])
        if len(beats) < 4:
            beats = np.arange(0., len(audio)/SR + period, period)
        # Stabilize frame-level jitter while following gradual changes in pulse.
        padded = np.r_[beats[0]-period, beats, beats[-1]+period]
        beats = uniform_filter1d(padded, 3)[1:-1]
        beats = np.r_[beats[0] - period * np.arange(ceil(beats[0]/period), 0, -1), beats]
        tail = max(2, ceil((len(audio)/SR - beats[-1])/period) + 2)
        beats = np.r_[beats, beats[-1] + period * np.arange(1, tail + 1)]
        times = np.interp(np.arange((len(beats)-1)*STEPS_PER_BEAT+1)/STEPS_PER_BEAT,
                          np.arange(len(beats)), beats)
        offset = max(0, np.searchsorted(times, 0.)-1)
        self.times = times[offset:] - times[offset]
        self.audio_times = times[offset:]
        self.beat_steps = np.arange((-offset) % STEPS_PER_BEAT, len(self.times)-STEPS_PER_BEAT,
                                    STEPS_PER_BEAT)
        self.bpm = 60. / period

    def step(self, seconds):
        return round(float(np.interp(seconds, self.audio_times, np.arange(len(self.times)))))

    def duration(self, start, end):
        return self.times[end] - self.times[start]

    def tempo_events(self, end):
        previous = None
        for step, length in enumerate(np.diff(self.times[:end+1])):
            tempo = round(length * STEPS_PER_BEAT * 1_000_000)
            if tempo != previous:
                yield step, tempo
                previous = tempo

def fold(pitch, low, high, center):
    options = range(low + (pitch-low) % 12, high + 1, 12)
    return min(options, key=lambda p: abs(p-center))


def quantize_lead(raw, key, grid):
    scale = key.scale
    pitches = np.array([note.pitch for note in raw])
    duration_weights = [min(.6, note.end-note.start) for note in raw]
    # Choose one octave per phrase collection to preserve the vocal intervals.
    shift = max(range(-36, 37, 12), key=lambda octave: (
        np.average((60 <= pitches+octave) & (pitches+octave <= 79), weights=duration_weights)
        - .020 * abs(np.average(pitches+octave, weights=duration_weights)-66.5)
    ))
    if np.average(pitches+shift, weights=duration_weights) < 60:
        shift += 12
    result = []
    for i, note in enumerate(raw):
        pitch = note.pitch + shift
        if not 54 <= pitch <= 84:
            pitch = fold(pitch, 54, 84, result[-1].pitch if result else 68)
        duration = note.end - note.start
        if pitch % 12 not in scale and (duration < .22 or note.confidence < .63):
            choices = [p for p in (pitch-1, pitch+1) if p % 12 in scale and 54 <= p <= 84]
            if not choices:
                continue
            nearby = raw[max(0, i-1):i] + raw[i+1:i+2]
            nearby = [(n.pitch + shift) % 12 for n in nearby]
            if duration < .15 and not any(p % 12 in nearby for p in choices):
                continue
            pitch = min(choices, key=lambda p: (p % 12 not in nearby, abs(p-(result[-1].pitch if result else 68))))
        start = grid.step(note.start)
        end = max(start + 1, grid.step(note.end))
        while grid.duration(start, end) < MIN_LENGTH + 1e-5:
            end += 1
        velocity = int(np.clip(round(105 + 15 * (note.confidence - .5) / .5), *LEAD_VELOCITY))
        if result and start < result[-1].end:
            before = result[-1]
            if grid.duration(before.start, start) >= MIN_LENGTH + 1e-5:
                before.end = start
            elif (end-start)*velocity > (before.end-before.start)*before.velocity:
                result.pop()
            else:
                continue
        result.append(Note(start, end, pitch, velocity))
    return result


def add_instrumental_lead(lead, stems, tuning, device, tracker):
    # At vocal breaks, prefer a clearly pitched instrumental phrase to bleed or strums.
    duration = len(stems["vocals"])/SR
    gaps = [(0., duration)]
    if lead:
        gaps = [(0., lead[0].start)] + [(a.end, b.start) for a,b in zip(lead, lead[1:])]
        gaps.append((lead[-1].end, duration))
    result = list(lead)
    for begin, end in gaps:
        if end - begin < 1.15:
            continue
        lo, hi = round(begin * SR), round(end * SR)
        region = max(0, lo-SR//10)
        offset = region / SR
        candidates = []
        for stem in ("other", "guitar"):
            audio = stems[stem][region:hi+SR//10]
            if np.sqrt(np.mean(audio**2)) < .002:
                continue
            pitches = extract_notes(track_pitch(audio, device, tracker), tuning, fallback=True)
            selected = [replace(n, start=n.start+offset, end=n.end+offset)
                        for n in pitches if n.start+offset >= begin and n.end+offset <= end]
            if len(selected) >= 2:
                score = sum(min(n.end-n.start, .6) * n.confidence**2 for n in selected)
                candidates.append((score, selected))
        if candidates:
            result.extend(max(candidates, key=lambda item: item[0])[1])
    return sorted(result, key=lambda note: note.start)


def analysis_windows(audio, times):
    sample_positions = np.maximum(0, np.rint(times * SR).astype(int))
    size, fft_size = 4096, 16384
    padded = np.pad(audio, size//2)
    frames = padded[sample_positions[:, None] + np.arange(size)]
    return np.abs(rfft(frames * np.hanning(size).astype(np.float32), n=fft_size))


def sample_spectrum(spectra, pitches, harmonic=1):
    frequency_bins = librosa.midi_to_hz(pitches) * harmonic * ((spectra.shape[1]-1)*2/SR)
    low = np.floor(frequency_bins).astype(int)
    fraction = frequency_bins - low
    return spectra[:, low] * (1-fraction) + spectra[:, low+1] * fraction


def bass_candidates(audio, times, tuning):
    pitches = np.arange(28, 57)
    spectra = analysis_windows(audio, times)
    fundamental = sample_spectrum(spectra, pitches + tuning)
    second = sample_spectrum(spectra, pitches + tuning, 2)
    third = sample_spectrum(spectra, pitches + tuning, 3)
    lower = sample_spectrum(spectra, pitches - 12 + tuning)
    score = np.maximum(fundamental + .40 * second + .18 * third - .60 * lower, 0)
    return pitches, score, fundamental


def sample_power(directory):
    """Measure the unmodified one-shot sounds used by the game."""
    power = {}
    for layer in ("loud", "soft"):
        for pitch in range(48, 85):
            samples, rate = sf.read(directory / f"note_{pitch}_{layer}.ogg", always_2d=True)
            mono = samples.mean(axis=1)
            power[layer, pitch] = float(np.dot(mono, mono) / rate)
    return power


def fit_bass(grid, stems, lead, key, tuning, bank):
    # Examine eighths when the arrangement needs more articulation. Only keep
    # supported accents, with priority given to the bass on the quarter notes.
    length = max(grid.times[lead[-1].end], len(stems["bass"])/SR)
    spacing = 2 if grid.bpm < 95 or len(lead)/length < 1.70 else STEPS_PER_BEAT
    steps = np.arange(grid.beat_steps[0], grid.beat_steps[-1]+1, spacing)
    steps = steps[grid.audio_times[steps] < len(stems["bass"])/SR-.15]
    if len(steps) < 2:
        return []
    times = grid.audio_times[steps] + .10
    pitches, bass, fundamental = bass_candidates(stems["bass"], times, tuning)
    _, guitar, _ = bass_candidates(stems["guitar"], times, tuning)
    bass_level = np.max(bass, axis=1)
    guitar_level = np.max(guitar, axis=1)
    bass_reference = max(np.quantile(bass_level, .80), .12)
    guitar_reference = max(np.quantile(guitar_level, .80), .12)
    bass /= bass_reference
    guitar /= guitar_reference
    present = bass_level / bass_reference
    guitar_present = guitar_level / guitar_reference
    scores = bass + np.where(present[:, None] > .16, .08, .42) * guitar
    scale = key.scale
    diatonic = np.isin(pitches % 12, sorted(scale))
    scores[:, ~diatonic] *= .73
    scores[:, 12:] -= .20 * np.minimum(bass[:, 12:], fundamental[:, :-12] / bass_reference)

    winners = np.argmax(scores, axis=1)
    classes = pitches[winners] % 12
    strengths = scores[np.arange(len(steps)), winners]
    changed = np.r_[True, classes[1:] != classes[:-1]]
    accent = np.minimum(present, 2.) + .3 * np.minimum(guitar_present, 2.) + .40 * changed
    beat = (steps-steps[0]) // STEPS_PER_BEAT
    on_beat = (steps-steps[0]) % STEPS_PER_BEAT == 0
    phase = max(range(2), key=lambda i: np.mean(accent[on_beat & (beat % 2 == i)]))
    harmony_audio = stems["guitar"] + .65 * stems["other"] + .45 * stems["piano"]
    spectra = analysis_windows(harmony_audio, times)
    mid = np.arange(60, 73)
    color = sample_spectrum(spectra, mid+tuning)

    lead_start = np.array([note.start for note in lead])
    lead_times = grid.times[lead_start]
    lead_energy = np.array([bank["loud", note.pitch] for note in lead])
    backing, reserves = [], []
    for i, step in enumerate(steps):
        if strengths[i] < .11:
            continue
        next_step = step + spacing
        time = grid.times[step]
        melody_nearby = np.abs(lead_times-time) < 3.5
        melody_level = float(np.sum(lead_energy[melody_nearby])) / max(1., 7 * grid.bpm / 60)
        if on_beat[i]:
            strong = beat[i] % 2 == phase or changed[i] or accent[i] > .86
        else:
            # Require both a change of root and an accent above its two neighbors.
            strong = changed[i] and accent[i] > 1.28 and accent[i] > 1.30*np.mean(accent[i-1:i+2])
        if not strong and strengths[i] < (.22 if on_beat[i] else .29):
            continue
        own_lead = lead[max(0, np.searchsorted(lead_start, step, side="left")-1):
                        np.searchsorted(lead_start, next_step, side="left")]
        own_lead = [n for n in own_lead if n.end > step]
        register_top = min((n.pitch-2 for n in own_lead), default=75)
        # Keep the measured root if it fits. A confirmed fifth or third can
        # support the chord when that root is too loud or collides with the lead.
        root_class = classes[i]
        candidates = []
        relative = scores[i] / max(1e-6, strengths[i])
        for j in np.argsort(relative)[::-1]:
            root = int(pitches[j])
            if relative[j] < .54:
                break
            if root % 12 not in scale or (root-root_class) % 12 not in (0, 3, 4, 5, 7, 8, 9):
                continue
            for pitch in range(48+(root-48) % 12, min(75, register_top)+1, 12):
                power = bank["soft", pitch]
                if own_lead and power > .78 * max(1e-5, melody_level):
                    continue
                change_of_root = 1.65 if pitch % 12 != root_class else 1.
                cost = change_of_root * power * (1+.045*abs(pitch-63)) / relative[j]
                candidates.append((cost, pitch))
        if not candidates:
            continue
        pitch = min(candidates)[1]
        end = next_step
        if not on_beat[i] or strengths[i] < .32:
            end = min(end, step+2)
        if grid.duration(step, end) < MIN_LENGTH + 1e-5:
            continue
        velocity = round(33 + 13 * min(strengths[i]/1.3, 1.))
        note = Note(int(step), int(end), pitch, velocity)
        if not strong:
            power = bank["soft", pitch] / max(melody_level, 1e-5)
            priority = float(accent[i]) + (.42 if on_beat[i] else 0.) - .45 * min(power, 2.)
            reserves.append((priority, note))
            continue
        backing.append(note)

        # In an extended melody rest, allow a quiet, long-spaced harmonic response.
        ahead = np.searchsorted(lead_times, time-.65)
        if (ahead < len(lead_times) and lead_times[ahead] < time+.9) or not on_beat[i]:
            continue
        if own_lead or beat[i] % 2 != phase or strengths[i] < .40:
            continue
        eligible = [j for j,p in enumerate(mid)
                    if p > pitch and p % 12 in scale and (p-pitch) % 12 in (3, 4, 8, 9)]
        if not eligible:
            continue
        j = max(eligible, key=lambda k: color[i,k])
        if color[i,j] >= max(.25, .48*np.max(color[i])):
            backing.append(Note(int(step), int(end), int(mid[j]), 30))
    deficit = ceil(2.62 * length) - len(lead) - len(backing)
    if deficit > 0:
        reserves.sort(key=lambda candidate: (-candidate[0], candidate[1].start))
        backing.extend(note for _, note in reserves[:deficit])
    return balance_accompaniment(grid, lead, backing, length, bank)


def balance_accompaniment(grid, lead, backing, length, bank):
    # Estimate accumulated one-shot energy around sung phrases. Treat synchronised
    # sample tails conservatively and remove the most masking soft notes first.
    spare = len(lead) + len(backing) - ceil(2.61 * length)
    if spare <= 0:
        return backing

    window = 18.
    starts = np.arange(0., max(1., length-window+1.), 2.)
    lead_times = grid.times[[n.start for n in lead]]
    bass_times = grid.times[[n.start for n in backing]]
    lead_power = np.array([bank["loud", n.pitch] for n in lead])
    bass_power = np.array([bank["soft", n.pitch] for n in backing])
    lead_in_window = (lead_times >= starts[:, None]-1.) & (lead_times < starts[:, None]+window-1.)
    bass_in_window = (bass_times >= starts[:, None]-1.) & (bass_times < starts[:, None]+window-1.)
    sung = np.sum(lead_in_window, axis=1) >= max(12, .70 * window * len(lead)/length)
    lead_measure = lead_in_window @ lead_power
    bass_measure = bass_in_window @ bass_power
    # Aim a little beyond +4 dB; the exact summed OGG waveforms are checked in QA.
    headroom = 10 ** (-5.5 / 10)
    active = np.ones(len(backing), dtype=bool)
    beat_phase = grid.beat_steps[0] % STEPS_PER_BEAT
    importance = np.array([1.3 if n.start % STEPS_PER_BEAT == beat_phase else 1. for n in backing])
    reference_energy = np.maximum(lead_measure, 1e-8)
    for _ in range(spare):
        excess = np.where(sung, bass_measure/reference_energy-headroom, 0.)
        if np.max(excess) <= 0:
            break
        score = (np.maximum(excess, 0.) @ bass_in_window) * bass_power / importance
        score[~active] = 0.
        chosen = int(np.argmax(score))
        if not score[chosen]:
            break
        active[chosen] = False
        bass_measure -= bass_in_window[:, chosen] * bass_power[chosen]
    return [note for note, keep in zip(backing, active) if keep]


def write_midi(path, notes, grid, key):
    midi = mido.MidiFile(type=0, ticks_per_beat=TICKS)
    track = midi.add_track()
    track.append(mido.MetaMessage("key_signature", key=key.midi_name))
    track.append(mido.Message("program_change", program=24, channel=0))
    events = [(step, 0, tempo, 0) for step, tempo in grid.tempo_events(max(n.end for n in notes))]
    for n in notes:
        if grid.duration(n.start, n.end) < MIN_LENGTH or not (BACKING_VELOCITY[0] <= n.velocity <= BACKING_VELOCITY[1]
                                                            or LEAD_VELOCITY[0] <= n.velocity <= LEAD_VELOCITY[1]):
            raise ValueError(f"Invalid duration or velocity in {path.name}")
        events.extend(((n.start, 2, n.pitch, n.velocity), (n.end, 1, n.pitch, 0)))
    active = {}
    starts = 0
    for step, kind, value, velocity in sorted(events):
        delta = (step-starts) * TICKS // STEPS_PER_BEAT
        if kind == 0:
            track.append(mido.MetaMessage("set_tempo", tempo=value, time=delta))
        else:
            if kind == 2:
                if not 48 <= value <= 84 or value in active:
                    raise ValueError(f"Invalid or overlapping pitch {value} in {path.name}")
                active[value] = velocity
                melody_voices = sum(v >= LUTE_LOUD_THRESHOLD for v in active.values())
                if len(active) > 2 or melody_voices > 1:
                    raise ValueError(f"Too many simultaneous voices in {path.name}")
            else:
                active.pop(value)
            track.append(mido.Message("note_on" if kind == 2 else "note_off", note=value,
                                      velocity=velocity, time=delta))
        starts = step
    if active:
        raise ValueError(f"Unreleased notes in {path.name}")
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as staging:
        scratch = Path(staging.name)
    try:
        midi.save(scratch)
        scratch.replace(path)
    finally:
        scratch.unlink(missing_ok=True)
    return midi.length


def convert(source, dest, output, device, tracker, model, bank):
    model = ensure_stems(source, dest, device, model)
    stems = {name: load(dest / f"{name}.wav") for name in STEMS}
    mix = load(source)
    rhythm = BeatGrid(mix)
    vocal = track_pitch(stems["vocals"], device, tracker)
    tuning = tuning_offset(vocal[0], vocal[1], vocal[3])
    raw = extract_notes(vocal, tuning)
    instrumental = stems["guitar"] + stems["other"] + stems["bass"] + stems["piano"]
    key = estimate_key(instrumental, raw, tuning)
    raw = add_instrumental_lead(raw, stems, tuning, device, tracker)
    if not raw:
        raise ValueError(f"No confident melody detected in {source.name}")
    lead = quantize_lead(raw, key, rhythm)
    if not lead:
        raise ValueError(f"No playable melody notes in {source.name}")
    backing = fit_bass(rhythm, stems, lead, key, tuning, bank)
    notes = lead + backing
    length = write_midi(output, notes, rhythm, key)
    print(f"{output.stem:28s} {rhythm.bpm:5.1f} BPM {key.name:9s} {len(lead):3d} lead "
          f"{len(backing):3d} backing {len(notes) / length:.2f} notes/s", flush=True)
    return model


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-dir", type=Path, default=Path.home() / "Downloads" / "Менестрель для короля")
    parser.add_argument("--stems-dir", type=Path, default=Path(tempfile.gettempdir()) / "dwdn_demucs_stems")
    parser.add_argument("--output-dir", type=Path,
                        default=Path(__file__).resolve().parents[1] / "ModuleData" / "Audio" / "midi" / "lute")
    parser.add_argument("--sample-dir", type=Path,
                        default=Path(__file__).resolve().parents[1] / "ModuleSounds" / "dwdn_lute")
    parser.add_argument("--device", default="cuda")
    parser.add_argument("--tracker", choices=("crepe", "pyin"), default="crepe")
    parser.add_argument("--track", choices=TRACKS.values(), action="append", help="Repeat to select multiple tracks.")
    args = parser.parse_args()
    args.output_dir.mkdir(parents=True, exist_ok=True)
    model = None
    bank = sample_power(args.sample_dir)
    # Torchcrepe dithers pitch bins with a NumPy-backed triangular distribution.
    for title, slug in TRACKS.items():
        if args.track and slug not in args.track:
            continue
        sources = [p for p in args.source_dir.glob("*.mp3") if title.casefold() in p.stem.casefold()]
        if len(sources) != 1:
            parser.error(f"Expected one MP3 for {slug} in {args.source_dir}, found {len(sources)}")
        print(f"Arranging {slug}", flush=True)
        np.random.seed(0)
        model = convert(sources[0], args.stems_dir / slug, args.output_dir / (slug+".mid"),
                        args.device, args.tracker, model, bank)


if __name__ == "__main__":
    main()
