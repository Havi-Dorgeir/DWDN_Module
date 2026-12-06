"""Render the positional instrument bank with the module's Windows audio DLLs."""

import argparse
from array import array
import ctypes as C
import math
import os
import shutil
from statistics import median
import subprocess
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
BIN = ROOT / "bin/Win64_Shipping_Client"
SOUNDFONT = ROOT / "ModuleData/Audio/SoundFonts/DWDN_Minstrel.sf2"
RATE = 44_100
HORN_NOTES = range(43, 68)
HORN_DURATION = 3.5
INT = C.c_int
PTR = C.c_void_p
STR = C.c_char_p
FLOATS = C.POINTER(C.c_float)


class SoundFileInfo(C.Structure):
    _fields_ = [("frames", C.c_int64), ("samplerate", INT), ("channels", INT),
                ("format", INT), ("sections", INT), ("seekable", INT)]


def bind(dll, name, result, *args):
    function = getattr(dll, name)
    function.restype = result
    function.argtypes = args
    return function


class Synth:
    def __init__(self):
        dll = C.CDLL(str(BIN / "libfluidsynth-3.dll"))
        self.delete_settings = bind(dll, "delete_fluid_settings", None, PTR)
        self.delete_synth = bind(dll, "delete_fluid_synth", None, PTR)
        self.select = bind(dll, "fluid_synth_program_select", INT, PTR, INT, INT, INT, INT)
        self.on = bind(dll, "fluid_synth_noteon", INT, PTR, INT, INT, INT)
        self.off = bind(dll, "fluid_synth_noteoff", INT, PTR, INT, INT)
        self.silence = bind(dll, "fluid_synth_all_sounds_off", INT, PTR, INT)
        self.write = bind(dll, "fluid_synth_write_float", INT, PTR, INT,
                          FLOATS, INT, INT, FLOATS, INT, INT)

        set_int = bind(dll, "fluid_settings_setint", INT, PTR, STR, INT)
        set_num = bind(dll, "fluid_settings_setnum", INT, PTR, STR, C.c_double)
        new_synth = bind(dll, "new_fluid_synth", PTR, PTR)
        self.settings = bind(dll, "new_fluid_settings", PTR)()
        if not self.settings:
            raise RuntimeError("Could not allocate FluidSynth settings")

        self.handle = None
        try:
            set_num(self.settings, b"synth.sample-rate", RATE)
            set_int(self.settings, b"synth.reverb.active", 0)
            set_int(self.settings, b"synth.chorus.active", 0)
            self.handle = new_synth(self.settings)
            if not self.handle:
                raise RuntimeError("Could not allocate FluidSynth")
            self.font = bind(dll, "fluid_synth_sfload", INT, PTR, STR, INT)(
                self.handle, str(SOUNDFONT).encode("utf-8"), 0)
            if self.font < 0:
                raise RuntimeError(f"Could not load {SOUNDFONT}")
            get_font = bind(dll, "fluid_synth_get_sfont_by_id", PTR, PTR, INT)
            font = get_font(self.handle, self.font)
            start = bind(dll, "fluid_sfont_iteration_start", None, PTR)
            next_preset = bind(dll, "fluid_sfont_iteration_next", PTR, PTR)
            name = bind(dll, "fluid_preset_get_name", STR, PTR)
            bank = bind(dll, "fluid_preset_get_banknum", INT, PTR)
            program = bind(dll, "fluid_preset_get_num", INT, PTR)
            self.presets = {}
            start(font)
            while preset := next_preset(font):
                self.presets[bank(preset), program(preset)] = name(preset).decode(
                    "utf-8", errors="replace")
        except Exception:
            self.close()
            raise

    def close(self):
        if self.handle:
            self.delete_synth(self.handle)
        self.delete_settings(self.settings)

    def render(self, preset, note, velocity, frames, hold_frames):
        left = (C.c_float * frames)()
        right = (C.c_float * frames)()
        self.silence(self.handle, 0)
        if self.select(self.handle, 0, self.font, *preset) != 0:
            raise RuntimeError(f"Could not select preset {preset}")
        if self.on(self.handle, 0, note, velocity) != 0:
            raise RuntimeError(f"Could not start MIDI note {note}")
        if self.write(self.handle, hold_frames, left, 0, 1, right, 0, 1) != 0:
            raise RuntimeError("Could not render note")
        self.off(self.handle, 0, note)
        if self.write(self.handle, frames - hold_frames,
                      left, hold_frames, 1, right, hold_frames, 1) != 0:
            raise RuntimeError("Could not render release")
        return [(l + r) * 0.5 for l, r in zip(left, right)]


def synthetic_horn(note, frames, hold_frames):
    frequency = 440 * 2 ** ((note - 69) / 12)
    samples = []
    for frame in range(frames):
        t = frame / RATE
        attack = 1 - math.exp(-t / 0.027)
        release = math.exp(-12 * max(0, frame - hold_frames) / RATE)
        # Pitch settles into the note as the initial breath pressure rises.
        phase = math.tau * frequency * (t - 0.003 * (1 - math.exp(-t / 0.04)))
        tone = (math.sin(phase) + 0.76 * math.sin(2 * phase)
                + 0.43 * math.sin(3 * phase) + 0.22 * math.sin(4 * phase))
        samples.append(attack * release * tone)
    return samples


def shape_war_horn(samples):
    peak = max(map(abs, samples))
    if peak <= 1e-8:
        raise RuntimeError("Cannot shape a silent war horn sample")

    low_cut = 1 - math.exp(-math.tau * 350 / RATE)
    high_cut = 1 - math.exp(-math.tau * 1800 / RATE)
    low = mid = output = 0.0
    for i, sample in enumerate(samples):
        dry = sample / peak
        low += low_cut * (dry - low)
        mid += high_cut * (dry - low - mid)
        # Drive the brass mids and vary the pressure to add growl to the sustain.
        t = i / RATE
        attack = 1 + 0.7 * math.exp(-((t - 0.075) / 0.065) ** 2)
        pressure = 1 + 0.11 * math.sin(math.tau * 27 * t)
        driven = math.tanh((0.55 * dry + 2.4 * mid) * pressure * attack)
        output += high_cut * (driven - output)
        samples[i] = 0.23 * dry + 0.77 * output
    return samples


def fade_edges(samples, attack_seconds, release_seconds):
    attack_frames = round(attack_seconds * RATE)
    release_frames = round(release_seconds * RATE)
    for i in range(attack_frames):
        samples[i] *= 0.5 - 0.5 * math.cos(math.pi * i / attack_frames)
    for i in range(release_frames):
        samples[-1 - i] *= 0.5 - 0.5 * math.cos(math.pi * i / release_frames)
    return samples


def shape_lute(samples):
    # Second-order Butterworth low-pass biquad (Q = 1 / sqrt(2)).
    omega = math.tau * 4750 / RATE
    cosine = math.cos(omega)
    alpha = math.sin(omega) / math.sqrt(2)
    a0 = 1 + alpha
    b0 = (1 - cosine) / (2 * a0)
    b1 = 2 * b0
    a1 = -2 * cosine / a0
    a2 = (1 - alpha) / a0
    x1 = x2 = y1 = y2 = 0.0
    for i, sample in enumerate(samples):
        filtered = b0 * sample + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2
        samples[i] = filtered
        x1, x2 = sample, x1
        y1, y2 = filtered, y1
    return fade_edges(samples, 0.007, 0.040)


class VorbisWriter:
    def __init__(self):
        dll = C.CDLL(str(BIN / "sndfile.dll"))
        self.open = bind(dll, "sf_wchar_open", PTR, C.c_wchar_p, INT,
                         C.POINTER(SoundFileInfo))
        self.write = bind(dll, "sf_writef_float", C.c_int64, PTR, FLOATS, C.c_int64)
        self.close = bind(dll, "sf_close", INT, PTR)

    def save(self, path, samples, peak_db):
        peak = max(map(abs, samples))
        if peak <= 1e-8:
            raise RuntimeError(f"Refusing to encode silent sample {path}")
        gain = 10 ** (peak_db / 20) / peak
        data_samples = array("f", (sample * gain for sample in samples))
        data = (C.c_float * len(samples)).from_buffer_copy(data_samples)
        info = SoundFileInfo(0, RATE, 1, 0x200000 | 0x0060, 0, 0)  # Ogg | Vorbis
        path.parent.mkdir(parents=True, exist_ok=True)
        temporary = path.with_suffix(".ogg.tmp")
        try:
            handle = self.open(str(temporary), 0x20, C.byref(info))  # SFM_WRITE
            if not handle:
                raise RuntimeError(f"Could not open {temporary} for Vorbis encoding")
            try:
                written = self.write(handle, data, len(samples))
            finally:
                status = self.close(handle)
            if written != len(samples) or status != 0:
                raise RuntimeError(f"Could not encode all frames of {path}")
            temporary.replace(path)
        finally:
            temporary.unlink(missing_ok=True)


def ffmpeg_pcm(ffmpeg, input_args, filters=(), samples=None):
    command = [ffmpeg, "-nostdin", "-hide_banner", "-loglevel", "error", *input_args]
    if filters:
        command += ["-af", ",".join(filters)]
    command += ["-ac", "1", "-ar", str(RATE), "-f", "f32le", "pipe:1"]
    result = subprocess.run(command, input=samples, capture_output=True)
    if result.returncode:
        raise RuntimeError(result.stderr.decode(errors="replace").strip())
    return array("f", result.stdout)


def horn_fundamental(samples, min_hz=50, max_hz=650):
    # Box-filter before decimating so high harmonics cannot dominate the lag search.
    decimation = 4
    rate = RATE / decimation
    signal = [sum(samples[i:i + decimation]) / decimation
              for i in range(0, len(samples) - decimation + 1, decimation)]
    center = sum(signal) / len(signal)
    signal = [value - center for value in signal]
    scores = {}
    low_lag = max(2, math.floor(rate / max_hz))
    high_lag = min(math.ceil(rate / min_hz), len(signal) // 2)
    for lag in range(low_lag - 1, high_lag + 2):
        a, b = signal[:-lag], signal[lag:]
        energy = math.sqrt(sum(x * x for x in a) * sum(y * y for y in b))
        scores[lag] = sum(x * y for x, y in zip(a, b)) / energy if energy else 0
    peaks = [lag for lag in range(low_lag, high_lag + 1)
             if scores[lag - 1] < scores[lag] >= scores[lag + 1]]
    best = max((scores[lag] for lag in peaks), default=0)
    if best < 0.65:
        raise ValueError("No stable horn pitch in this window")
    # Prefer the first strong peak over a period multiple, then fit a sub-sample lag.
    lag = next(lag for lag in peaks if scores[lag] >= max(0.65, best * 0.91))
    left, middle, right = (scores[index] for index in (lag - 1, lag, lag + 1))
    adjustment = 0.5 * (left - right) / (left - 2 * middle + right)
    return rate / (lag + adjustment)


def load_horn_source(ffmpeg, source):
    samples = ffmpeg_pcm(ffmpeg, ["-i", str(source)])
    block = RATE // 25
    levels = [math.sqrt(sum(x * x for x in samples[i:i + block]) / block)
              for i in range(0, len(samples), block)]
    peak = max(levels, default=0)
    if peak < 1e-5:
        raise ValueError(f"Silent horn reference: {source}")
    onset = next(i for i, level in enumerate(levels) if level >= peak * 0.06)
    release = max(i for i, level in enumerate(levels) if level >= peak * 0.19)
    start = max(0, onset - 2) * block
    stop = min(len(samples), (release + 1) * block)
    samples = samples[start:stop]
    window = RATE // 5
    estimates = []
    # Exclude the attack and taper and take the median across the sustain.
    for offset in range(window, len(samples) - 2 * window, window):
        try:
            estimates.append(horn_fundamental(samples[offset:offset + window]))
        except ValueError:
            continue
    if not estimates:
        raise ValueError(f"Could not identify horn f0 in {source}")
    frequency = median(estimates)
    midi = 69 + 12 * math.log2(frequency / 440)
    print(f"Horn source: {source.name}, {start / RATE:.3f} to {stop / RATE:.3f} s, "
          f"f0 {frequency:.2f} Hz (MIDI {midi:.2f}; nearest {round(midi)})")
    return samples, frequency


def shift_horn(ffmpeg, source, frequency, note):
    frames = round(HORN_DURATION * RATE)
    target = 440 * 2 ** ((note - 69) / 12)
    shifted_rate = round(RATE * target / frequency)
    tempo = len(source) / frames * RATE / shifted_rate
    filters = [f"asetrate={shifted_rate}", f"aresample={RATE}:filter_size=64"]
    # atempo uses waveform alignment. Factor large changes to avoid dropping samples.
    while tempo < 0.5:
        filters.append("atempo=0.5")
        tempo *= 2
    while tempo > 2:
        filters.append("atempo=2")
        tempo /= 2
    filters += [f"atempo={tempo:.9f}", f"apad=whole_len={frames}", f"atrim=end_sample={frames}"]
    samples = ffmpeg_pcm(ffmpeg, ["-f", "f32le", "-ar", str(RATE), "-ac", "1", "-i", "pipe:0"],
                         filters, source.tobytes())
    return samples


def render_horn_bank(writer, source_path, ffmpeg):
    if source_path and source_path.is_file():
        source, frequency = load_horn_source(ffmpeg, source_path)
    else:
        source = None
        print(f"Horn source: {source_path or 'none supplied'}. Using additive synthesis.")

    for note in HORN_NOTES:
        path = ROOT / "ModuleSounds" / "dwdn_horn" / f"note_{note}.ogg"
        if source is None:
            frames = round(HORN_DURATION * RATE)
            samples = shape_war_horn(synthetic_horn(note, frames, round(2.8 * RATE)))
            writer.save(path, fade_edges(samples, 0.040, 0.280), -1)
            continue
        samples = fade_edges(shift_horn(ffmpeg, source, frequency, note), 0.040, 0.280)
        # Vorbis can change the peak. Compensate based on the decoded file.
        encode_peak = -1.0
        for _ in range(5):
            writer.save(path, samples, encode_peak)
            decoded = ffmpeg_pcm(ffmpeg, ["-i", str(path)])
            peak_db = 20 * math.log10(max(map(abs, decoded)))
            if abs(peak_db + 1) <= 0.15:
                break
            encode_peak += -1 - peak_db
        else:
            raise RuntimeError(f"Could not normalize {path.name} to -1 dBFS: {peak_db:.2f} dBFS")
    print(f"Rendered {len(HORN_NOTES)} horn sounds")


def render_bank(synth, writer, lute_only=False):
    lute = (0, 24)
    if lute not in synth.presets:
        raise RuntimeError(f"Missing lute preset (bank 0, program 24): {synth.presets}")
    horn = (0, 60) if (0, 60) in synth.presets else next(
        (key for key, name in synth.presets.items()
         if key[0] != 128 and any(word in name.lower() for word in ("horn", "brass", "trumpet", "trombone", "tuba", "bugle"))),
        None)
    print(f"Lute preset {lute}: {synth.presets[lute]}")
    if horn is None:
        print("Horn preset: additive horn fallback")
    else:
        print(f"Horn preset {horn}: {synth.presets[horn]}")

    root = ET.Element("base", {"xmlns:xsi": "http://www.w3.org/2001/XMLSchema-instance",
                               "xmlns:xsd": "http://www.w3.org/2001/XMLSchema",
                               "type": "module_sound"})
    sounds = ET.SubElement(root, "module_sounds")
    for instrument, notes, preset, duration, hold, category, layers in (
        ("lute", range(48, 85), lute, 2.8, 2.25, "mission_combat",
         (("_soft", 55, -11.0), ("_loud", 110, -5.0))),
        ("horn", HORN_NOTES, horn, 4.2, 2.8, "mission_combat", (("", 127, -1),)),
    ):
        if lute_only and instrument != "lute":
            continue
        frames = round(duration * RATE)
        hold_frames = round(hold * RATE)
        for note in notes:
            for suffix, velocity, peak_db in layers:
                name = f"note_{note}{suffix}"
                relative = f"dwdn_{instrument}/{name}.ogg"
                samples = (synthetic_horn(note, frames, hold_frames) if preset is None
                           else synth.render(preset, note, velocity, frames, hold_frames))
                if instrument == "horn":
                    samples = fade_edges(shape_war_horn(samples), 0.040, 0.280)
                else:
                    samples = shape_lute(samples)
                writer.save(ROOT / "ModuleSounds" / relative, samples, peak_db)
                ET.SubElement(sounds, "module_sound", name=f"dwdn/{instrument}/{name}",
                              is_2d="false", sound_category=category, path=relative)
    if not lute_only:
        ET.indent(root, space="  ")
        xml = ET.tostring(root, encoding="utf-8", xml_declaration=True)
        (ROOT / "ModuleData/module_sounds.xml").write_bytes(xml + bytes([10]))
    print(f"Rendered {len(sounds)} sounds")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--lute-only", action="store_true", help="Regenerate only lute Ogg files")
    mode.add_argument("--horn-only", action="store_true", help="Regenerate only war horn Ogg files")
    parser.add_argument("--horn-source", type=Path, help="Reference audio file, implies --horn-only")
    parser.add_argument("--ffmpeg", default="ffmpeg", help="FFmpeg executable for reference audio")
    args = parser.parse_args()
    if args.horn_source and args.lute_only:
        parser.error("--horn-source cannot be combined with --lute-only")
    if args.horn_source and not args.horn_source.is_file():
        parser.error(f"Horn source does not exist: {args.horn_source}")
    with os.add_dll_directory(str(BIN)):
        if args.horn_only or args.horn_source:
            ffmpeg = shutil.which(args.ffmpeg)
            if args.horn_source and args.horn_source.is_file() and not ffmpeg:
                parser.error("FFmpeg is required for --horn-source; use --ffmpeg or add it to PATH")
            render_horn_bank(VorbisWriter(), args.horn_source, ffmpeg)
            return
        synth = Synth()
        try:
            render_bank(synth, VorbisWriter(), args.lute_only)
        finally:
            synth.close()


if __name__ == "__main__":
    main()
