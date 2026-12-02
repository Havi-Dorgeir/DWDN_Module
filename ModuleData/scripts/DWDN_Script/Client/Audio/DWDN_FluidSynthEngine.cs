#if !SERVER
using System;
using System.IO;

namespace DWDN_Script.Client.Audio
{
    /// <summary>
    /// Managed, thread-safe, IDisposable wrapper around FluidSynth (settings, synth, SoundFont, audio driver).
    /// Supports both live hardware playback (WASAPI / DirectSound / WaveOut) and headless float buffer rendering.
    /// Gracefully degrades when native DLLs or SoundFont files are unavailable.
    /// </summary>
    public sealed class DWDN_FluidSynthEngine : IDisposable
    {
        private readonly object _syncLock = new object();
        private IntPtr _settings;
        private IntPtr _synth;
        private IntPtr _audioDriver;
        private int _soundFontId = -1;
        private bool _disposed;
        private string _activeDriver = string.Empty;
        private string _lastError = string.Empty;

        public bool IsInitialized
        {
            get
            {
                lock (_syncLock)
                {
                    return !_disposed && _synth != IntPtr.Zero && _soundFontId >= 0;
                }
            }
        }

        public bool HasAudioDriver
        {
            get
            {
                lock (_syncLock)
                {
                    return !_disposed && _audioDriver != IntPtr.Zero;
                }
            }
        }

        public string ActiveDriver
        {
            get
            {
                lock (_syncLock)
                {
                    return _activeDriver;
                }
            }
        }

        public string LastError
        {
            get
            {
                lock (_syncLock)
                {
                    return _lastError;
                }
            }
        }

        public int SoundFontId
        {
            get
            {
                lock (_syncLock)
                {
                    return _soundFontId;
                }
            }
        }

        ~DWDN_FluidSynthEngine()
        {
            DisposeInternal();
        }

        /// <summary>
        /// Initializes FluidSynth, loads the specified SoundFont, and optionally opens a live audio driver.
        /// Never throws on missing DLLs or SoundFont files; returns false and sets LastError instead.
        /// </summary>
        public bool Initialize(
            string moduleOrBinDirectory,
            string soundFontPath,
            bool enableAudioDriver = true,
            string preferredDriver = null,
            double sampleRate = 48000.0,
            float masterGain = 0.65f,
            int polyphony = 128)
        {
            lock (_syncLock)
            {
                if (_disposed)
                {
                    _lastError = "Engine has already been disposed.";
                    return false;
                }

                CleanupHandlesLocked();
                _lastError = string.Empty;

                if (string.IsNullOrEmpty(soundFontPath) || !File.Exists(soundFontPath))
                {
                    _lastError = string.Format("SoundFont file not found: '{0}'.", soundFontPath ?? "<null>");
                    return false;
                }

                string dllLoadError;
                if (!DWDN_FluidSynthNative.EnsureLoaded(moduleOrBinDirectory, out dllLoadError))
                {
                    _lastError = dllLoadError;
                    return false;
                }

                try
                {
                    _settings = DWDN_FluidSynthNative.new_fluid_settings();
                    if (_settings == IntPtr.Zero)
                    {
                        _lastError = "new_fluid_settings() returned null.";
                        CleanupHandlesLocked();
                        return false;
                    }

                    SetNumLocked("synth.sample-rate", sampleRate);
                    SetNumLocked("synth.gain", masterGain);
                    SetIntLocked("synth.polyphony", polyphony);
                    SetIntLocked("synth.reverb.active", 1);
                    SetIntLocked("synth.chorus.active", 0);
                    SetIntLocked("audio.periods", 4);
                    SetIntLocked("audio.period-size", 256);

                    _synth = DWDN_FluidSynthNative.new_fluid_synth(_settings);
                    if (_synth == IntPtr.Zero)
                    {
                        _lastError = "new_fluid_synth() returned null.";
                        CleanupHandlesLocked();
                        return false;
                    }

                    DWDN_FluidSynthNative.fluid_synth_set_gain(_synth, masterGain);
                    DWDN_FluidSynthNative.fluid_synth_set_polyphony(_synth, polyphony);

                    int sfId = DWDN_FluidSynthNative.fluid_synth_sfload(
                        _synth,
                        DWDN_FluidSynthNative.ToUtf8NullTerminated(soundFontPath),
                        0);
                    if (sfId == DWDN_FluidSynthNative.FLUID_FAILED || sfId < 0)
                    {
                        _lastError = string.Format("fluid_synth_sfload() failed for '{0}'.", soundFontPath);
                        CleanupHandlesLocked();
                        return false;
                    }
                    _soundFontId = sfId;

                    if (enableAudioDriver)
                    {
                        string[] drivers = string.IsNullOrEmpty(preferredDriver)
                            ? new[] { "wasapi", "dsound", "waveout" }
                            : new[] { preferredDriver, "wasapi", "dsound", "waveout" };

                        for (int i = 0; i < drivers.Length; i++)
                        {
                            string drv = drivers[i];
                            if (string.IsNullOrEmpty(drv)) continue;
                            SetStrLocked("audio.driver", drv);
                            IntPtr audioDrv = DWDN_FluidSynthNative.new_fluid_audio_driver(_settings, _synth);
                            if (audioDrv != IntPtr.Zero)
                            {
                                _audioDriver = audioDrv;
                                _activeDriver = drv;
                                break;
                            }
                        }

                        if (_audioDriver == IntPtr.Zero)
                        {
                            _lastError = "Failed to initialize FluidSynth audio driver (tried wasapi, dsound, waveout).";
                            CleanupHandlesLocked();
                            return false;
                        }
                    }
                    else
                    {
                        _activeDriver = "offline";
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = string.Format("FluidSynth initialization exception: {0}", ex.Message);
                    CleanupHandlesLocked();
                    return false;
                }
            }
        }

        public void SetMasterGain(float gain)
        {
            if (gain < 0f) gain = 0f;
            if (gain > 2.0f) gain = 2.0f;

            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return;
                DWDN_FluidSynthNative.fluid_synth_set_gain(_synth, gain);
            }
        }

        public bool ProgramChange(int channel, int program)
        {
            int ch = ClampMidiChannel(channel);
            int prog = ClampMidi7Bit(program);

            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return false;
                if (_soundFontId >= 0)
                {
                    int rc = DWDN_FluidSynthNative.fluid_synth_program_select(_synth, ch, _soundFontId, 0, prog);
                    if (rc == DWDN_FluidSynthNative.FLUID_OK)
                    {
                        return true;
                    }
                }
                return DWDN_FluidSynthNative.fluid_synth_program_change(_synth, ch, prog) == DWDN_FluidSynthNative.FLUID_OK;
            }
        }

        public void NoteOn(int channel, int key, int velocity)
        {
            int ch = ClampMidiChannel(channel);
            int k = ClampMidi7Bit(key);
            int v = ClampMidi7Bit(velocity);

            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return;
                if (v == 0)
                {
                    DWDN_FluidSynthNative.fluid_synth_noteoff(_synth, ch, k);
                }
                else
                {
                    DWDN_FluidSynthNative.fluid_synth_noteon(_synth, ch, k, v);
                }
            }
        }

        public void NoteOff(int channel, int key)
        {
            int ch = ClampMidiChannel(channel);
            int k = ClampMidi7Bit(key);

            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return;
                DWDN_FluidSynthNative.fluid_synth_noteoff(_synth, ch, k);
            }
        }

        public void SetControlChange(int channel, int controller, int value)
        {
            int ch = ClampMidiChannel(channel);
            int ctrl = ClampMidi7Bit(controller);
            int val = ClampMidi7Bit(value);

            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return;
                DWDN_FluidSynthNative.fluid_synth_cc(_synth, ch, ctrl, val);
            }
        }

        public void PitchBend(int channel, int value14Bit)
        {
            int ch = ClampMidiChannel(channel);
            int v = value14Bit < 0 ? 0 : (value14Bit > 16383 ? 16383 : value14Bit);

            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return;
                DWDN_FluidSynthNative.fluid_synth_pitch_bend(_synth, ch, v);
            }
        }

        public void AllNotesOff(int channel = -1)
        {
            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return;
                if (channel >= 0 && channel <= 15)
                {
                    DWDN_FluidSynthNative.fluid_synth_all_notes_off(_synth, channel);
                }
                else
                {
                    for (int ch = 0; ch < 16; ch++)
                    {
                        DWDN_FluidSynthNative.fluid_synth_all_notes_off(_synth, ch);
                    }
                }
            }
        }

        public void AllSoundsOff(int channel = -1)
        {
            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return;
                if (channel >= 0 && channel <= 15)
                {
                    DWDN_FluidSynthNative.fluid_synth_all_sounds_off(_synth, channel);
                }
                else
                {
                    for (int ch = 0; ch < 16; ch++)
                    {
                        DWDN_FluidSynthNative.fluid_synth_all_sounds_off(_synth, ch);
                    }
                }
            }
        }

        /// <summary>
        /// Renders synthesized stereo PCM float samples into the provided left/right buffers.
        /// Useful for offline unit tests and RMS verification without opening an audio device.
        /// </summary>
        public bool RenderFloat(float[] left, float[] right, int frameCount)
        {
            if (left == null || right == null || frameCount <= 0) return false;
            if (left.Length < frameCount || right.Length < frameCount) return false;

            lock (_syncLock)
            {
                if (!IsInitializedLocked()) return false;
                int rc = DWDN_FluidSynthNative.fluid_synth_write_float(
                    _synth,
                    frameCount,
                    left,
                    0,
                    1,
                    right,
                    0,
                    1);
                return rc == DWDN_FluidSynthNative.FLUID_OK;
            }
        }

        public void Dispose()
        {
            DisposeInternal();
            GC.SuppressFinalize(this);
        }

        private void DisposeInternal()
        {
            lock (_syncLock)
            {
                if (_disposed) return;
                _disposed = true;
                CleanupHandlesLocked();
            }
        }

        private bool IsInitializedLocked()
        {
            return !_disposed && _synth != IntPtr.Zero && _soundFontId >= 0;
        }

        private void CleanupHandlesLocked()
        {
            if (_audioDriver != IntPtr.Zero)
            {
                try { DWDN_FluidSynthNative.delete_fluid_audio_driver(_audioDriver); } catch { }
                _audioDriver = IntPtr.Zero;
            }

            if (_synth != IntPtr.Zero)
            {
                try { DWDN_FluidSynthNative.delete_fluid_synth(_synth); } catch { }
                _synth = IntPtr.Zero;
            }

            if (_settings != IntPtr.Zero)
            {
                try { DWDN_FluidSynthNative.delete_fluid_settings(_settings); } catch { }
                _settings = IntPtr.Zero;
            }

            _soundFontId = -1;
            _activeDriver = string.Empty;
        }

        private void SetStrLocked(string name, string value)
        {
            DWDN_FluidSynthNative.fluid_settings_setstr(
                _settings,
                DWDN_FluidSynthNative.ToUtf8NullTerminated(name),
                DWDN_FluidSynthNative.ToUtf8NullTerminated(value));
        }

        private void SetNumLocked(string name, double value)
        {
            DWDN_FluidSynthNative.fluid_settings_setnum(
                _settings,
                DWDN_FluidSynthNative.ToUtf8NullTerminated(name),
                value);
        }

        private void SetIntLocked(string name, int value)
        {
            DWDN_FluidSynthNative.fluid_settings_setint(
                _settings,
                DWDN_FluidSynthNative.ToUtf8NullTerminated(name),
                value);
        }

        private static int ClampMidiChannel(int channel)
        {
            return channel < 0 ? 0 : (channel > 15 ? 15 : channel);
        }

        private static int ClampMidi7Bit(int value)
        {
            return value < 0 ? 0 : (value > 127 ? 127 : value);
        }
    }
}
#endif
