#nullable enable
using System;
using DWDN_Script.Common.Minstrel;
using DWDN_MinstrelPlaylist = DWDN_Script.Common.Minstrel.DWDN_MinstrelPlaylist;
using DWDN_MinstrelTrackInfo = DWDN_Script.Client.Audio.DWDN_MinstrelTrackInfo;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DWDN_Script.Client.Audio;
using DwdnTools.Common;

namespace DWDN_MechanicsTester.Suites
{
    public static class MinstrelAudioTestSuite
    {
        public static TestSuiteResult Run(string modRootDir)
        {
            var suite = new TestSuiteResult
            {
                SuiteName = "Minstrel FluidSynth, MIDI & 3D Mixer",
                Description = "Validates starter playlist MIDI parsing, corrupted MTrkMTrk rejection, 3D attenuation/panning, 4-source limit, and real FluidSynth PCM synthesis."
            };
            var sw = Stopwatch.StartNew();

            RunTest(suite, "Test_Lute_Playlist_And_All_Midi_Tracks_Parse", () =>
            {
                Assert.IsTrue(Directory.Exists(modRootDir), $"Module root not found: {modRootDir}");

                var tracks = LoadLuteTracks(modRootDir);
                string luteFolder = Path.Combine(modRootDir, "ModuleData", "Audio", "midi", "lute");
                Assert.AreEqual(Directory.GetFiles(luteFolder, "*.mid").Length, tracks.Count, "Every bundled lute MIDI must load");
                string soundFont = ResolveSoundFont(modRootDir);
                Assert.IsTrue(File.Exists(soundFont), $"Resolved SoundFont not found: {soundFont}");

                foreach (var track in tracks)
                {
                    Assert.IsNotNull(track.ParsedTrack, $"Track '{track.Id}' has null Song");
                    Assert.IsTrue(track.DurationSeconds > 5.0, $"Track '{track.Id}' duration too short: {track.DurationSeconds:F2}s");
                    Assert.IsTrue(track.ParsedTrack.Events.Length > 30, $"Track '{track.Id}' has too few events: {track.ParsedTrack.Events.Length}");

                    int noteOns = 0;
                    foreach (var ev in track.ParsedTrack.Events)
                    {
                        if (ev.Kind == DWDN_MidiEventKind.NoteOn) noteOns++;
                    }
                    Assert.IsTrue(noteOns > 20, $"Track '{track.Id}' must have > 20 NoteOn events (found {noteOns})");
                }
            });

            RunTest(suite, "Test_MidiParser_Rejects_Corrupted_And_MTrkMTrk_Safely", () =>
            {
                // 1. Duplicated MTrkMTrk chunk header (synthetic reproduction of GreensleevesDuet.mid bug)
                byte[] dupMtrk = new byte[]
                {
                    (byte)'M', (byte)'T', (byte)'h', (byte)'d',
                    0x00, 0x00, 0x00, 0x06,
                    0x00, 0x01, 0x00, 0x01, 0x03, 0xC0,
                    (byte)'M', (byte)'T', (byte)'r', (byte)'k',
                    (byte)'M', (byte)'T', (byte)'r', (byte)'k', // 0x4D54726B = ~1.29 GB if unchecked!
                    0x00, 0x00, 0x00, 0x10,
                    0x00, 0x90, 0x3C, 0x40
                };
                var rDup = DWDN_MidiParser.TryParse(dupMtrk);
                Assert.IsFalse(rDup.Success, "Duplicated MTrkMTrk header must fail safely");
                Assert.IsTrue(rDup.ErrorMessage.Contains("MTrkMTrk", StringComparison.OrdinalIgnoreCase),
                    $"Expected MTrkMTrk diagnostic, got: {rDup.ErrorMessage}");

                // 2. Also verify external GreensleevesDuet.mid if present on developer machine
                string greensleevesPath = @"C:\Users\rusla\Downloads\GreensleevesDuet.mid";
                if (File.Exists(greensleevesPath))
                {
                    var rExt = DWDN_MidiParser.TryParseFile(greensleevesPath);
                    Assert.IsFalse(rExt.Success, "Corrupted GreensleevesDuet.mid must fail safely without throwing");
                }

                // 3. Invalid MThd magic, Format 2, and truncated VLQ
                var rBadHeader = DWDN_MidiParser.TryParse(new byte[] { 1, 2, 3, 4, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96 });
                Assert.IsFalse(rBadHeader.Success, "Bad header magic must fail safely");

                byte[] format2 = new byte[]
                {
                    (byte)'M', (byte)'T', (byte)'h', (byte)'d',
                    0x00, 0x00, 0x00, 0x06,
                    0x00, 0x02, 0x00, 0x01, 0x01, 0xE0
                };
                Assert.IsFalse(DWDN_MidiParser.TryParse(format2).Success, "SMF Type 2 must be rejected safely");

                byte[] truncatedTrack = new byte[]
                {
                    (byte)'M', (byte)'T', (byte)'h', (byte)'d',
                    0x00, 0x00, 0x00, 0x06,
                    0x00, 0x00, 0x00, 0x01, 0x01, 0xE0,
                    (byte)'M', (byte)'T', (byte)'r', (byte)'k',
                    0x00, 0x00, 0x00, 0x20,
                    0x00, 0x90, 0x3C
                };
                Assert.IsFalse(DWDN_MidiParser.TryParse(truncatedTrack).Success, "Truncated MTrk chunk must fail safely");
            });

            RunTest(suite, "Test_SpatialMixer_Attenuation_Panning_And_FourSourceLimit", () =>
            {
                var listenerPos = new DWDN_AudioVec3(0f, 0f, 0f);
                var listenerRight = new DWDN_AudioVec3(1f, 0f, 0f);

                // Near (<= 2m): full volume, center pan
                var near = DWDN_MinstrelAudioMixer.ComputeSpatialParams(new DWDN_AudioVec3(0f, 1.5f, 0f), listenerPos, listenerRight);
                Assert.IsTrue(near.IsAudible, "1.5m source must be audible");
                Assert.AreEqual(127, near.MidiVolumeCC7, "Source within 2m must have max CC7=127");
                Assert.AreEqual(64, near.MidiPanCC10, "Directly ahead source must have center pan CC10=64");

                // Mid-range (15m): attenuated, hard right (+X)
                var rightMid = DWDN_MinstrelAudioMixer.ComputeSpatialParams(new DWDN_AudioVec3(15f, 0f, 0f), listenerPos, listenerRight);
                Assert.IsTrue(rightMid.IsAudible, "15m source must be audible");
                Assert.IsTrue(rightMid.MidiVolumeCC7 > 15 && rightMid.MidiVolumeCC7 < 50,
                    $"Expected smooth quadratic rolloff at 15m, got CC7={rightMid.MidiVolumeCC7}");
                Assert.AreEqual(127, rightMid.MidiPanCC10, "Hard right (+X) source must pan CC10=127");

                // Hard left (-X)
                var leftNear = DWDN_MinstrelAudioMixer.ComputeSpatialParams(new DWDN_AudioVec3(-5f, 0f, 0f), listenerPos, listenerRight);
                Assert.AreEqual(1, leftNear.MidiPanCC10, "Hard left (-X) source must pan CC10=1");

                // Out of range (>= 28m)
                var far = DWDN_MinstrelAudioMixer.ComputeSpatialParams(new DWDN_AudioVec3(0f, 29f, 0f), listenerPos, listenerRight);
                Assert.IsFalse(far.IsAudible, "29m source must be inaudible");
                Assert.AreEqual(0, far.MidiVolumeCC7, "Out-of-range source must have CC7=0");

                // 4-source proximity limit test across 6 bards
                var dummySong = new DWDN_MidiSong { DurationSeconds = 10.0, Events = Array.Empty<DWDN_MidiEvent>() };
                var dummyTrack = new DWDN_MinstrelTrackInfo();
                var trackProp = typeof(DWDN_MinstrelTrackInfo).GetProperty(nameof(DWDN_MinstrelTrackInfo.Song));
                trackProp!.SetValue(dummyTrack, dummySong);
                typeof(DWDN_MinstrelTrackInfo).GetProperty(nameof(DWDN_MinstrelTrackInfo.Program))!.SetValue(dummyTrack, 24);
                typeof(DWDN_MinstrelTrackInfo).GetProperty(nameof(DWDN_MinstrelTrackInfo.Volume))!.SetValue(dummyTrack, 1.0f);
                typeof(DWDN_MinstrelTrackInfo).GetProperty(nameof(DWDN_MinstrelTrackInfo.Loop))!.SetValue(dummyTrack, true);

                using var mixer = new DWDN_MinstrelAudioMixer(null!);
                mixer.StartOrUpdateSource(101, new DWDN_AudioVec3(20f, 0f, 0f), dummyTrack);
                mixer.StartOrUpdateSource(102, new DWDN_AudioVec3(3f, 0f, 0f), dummyTrack);
                mixer.StartOrUpdateSource(103, new DWDN_AudioVec3(35f, 0f, 0f), dummyTrack); // beyond 28m
                mixer.StartOrUpdateSource(104, new DWDN_AudioVec3(10f, 0f, 0f), dummyTrack);
                mixer.StartOrUpdateSource(105, new DWDN_AudioVec3(6f, 0f, 0f), dummyTrack);
                mixer.StartOrUpdateSource(106, new DWDN_AudioVec3(14f, 0f, 0f), dummyTrack);

                mixer.Update(0.016f, listenerPos, listenerRight);
                Assert.AreEqual(4, mixer.ActiveVoiceSlotCount, "Mixer must limit simultaneous active channels to 4");

                var field = typeof(DWDN_MinstrelAudioMixer).GetField("_sources", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var map = (Dictionary<int, DWDN_MinstrelAudioSource>)field.GetValue(mixer)!;
                var closest = DWDN_MinstrelAudioMixer.SelectClosestAudibleSourceIds(map.Values, listenerPos);
                Assert.AreEqual(4, closest.Count, "Selector must return 4 closest audible sources");
                Assert.AreEqual(102, closest[0], "1st closest must be source 102 (3m)");
                Assert.AreEqual(105, closest[1], "2nd closest must be source 105 (6m)");
                Assert.AreEqual(104, closest[2], "3rd closest must be source 104 (10m)");
                Assert.AreEqual(106, closest[3], "4th closest must be source 106 (14m)");
                Assert.IsTrue(map[101].AssignedChannel == -1, "5th closest source (20m) must not occupy a channel");
                Assert.IsTrue(map[103].AssignedChannel == -1, "Out-of-range source (35m) must not occupy a channel");

                // Move source 101 to 2m -> must preempt 106 (14m)
                mixer.UpdateSourcePosition(101, new DWDN_AudioVec3(2f, 0f, 0f));
                mixer.Update(0.016f, listenerPos, listenerRight);
                Assert.IsTrue(map[101].AssignedChannel >= 0, "Promoted closer source 101 must receive a channel");
                Assert.AreEqual(-1, map[106].AssignedChannel, "Evicted 5th source 106 must release its channel");
            });

            RunTest(suite, "Test_FluidSynth_Real_Synthesis_Rms_NonZero", () =>
            {
                string binDir = Path.Combine(modRootDir, "bin", "Win64_Shipping_Client");
                Assert.IsTrue(File.Exists(Path.Combine(binDir, "libfluidsynth-3.dll")), "libfluidsynth-3.dll missing from client bin");
                Assert.IsTrue(File.Exists(Path.Combine(binDir, "sndfile.dll")), "sndfile.dll missing from client bin");

                // Graceful fallback check when SoundFont path does not exist
                using (var badEngine = new DWDN_FluidSynthEngine())
                {
                    bool okBad = badEngine.Initialize(binDir, Path.Combine(modRootDir, "nonexistent_soundfont.sf2"), enableAudioDriver: false);
                    Assert.IsFalse(okBad, "Missing SoundFont must fail gracefully without throwing");
                    Assert.IsTrue(!string.IsNullOrEmpty(badEngine.LastError), "Missing SoundFont must populate LastError");
                }

                var tracks = LoadLuteTracks(modRootDir);
                Assert.IsTrue(tracks.Count > 0, "Starter playlist must contain at least one track");
                var firstTrack = ToMixerTrack(tracks[0]);

                using var engine = new DWDN_FluidSynthEngine();
                bool ok = engine.Initialize(binDir, ResolveSoundFont(modRootDir), enableAudioDriver: false);
                Assert.IsTrue(ok, $"FluidSynth offline init failed: {engine.LastError}");

                using var mixer = new DWDN_MinstrelAudioMixer(engine);
                var listenerPos = new DWDN_AudioVec3(0f, 0f, 0f);
                var listenerRight = new DWDN_AudioVec3(1f, 0f, 0f);
                mixer.StartOrUpdateSource(1, new DWDN_AudioVec3(1.0f, 2.0f, 0f), firstTrack);

                const int sampleRate = 48000;
                const int blockFrames = 256;
                float dt = blockFrames / (float)sampleRate;
                var left = new float[blockFrames];
                var right = new float[blockFrames];

                double sumSquares = 0.0;
                long sampleCount = 0;
                float peak = 0f;

                // Render 2.5 seconds of real music from the first starter track
                int totalBlocks = (int)(2.5 * sampleRate / blockFrames);
                for (int b = 0; b < totalBlocks; b++)
                {
                    mixer.Update(dt, listenerPos, listenerRight);
                    bool rendered = engine.RenderFloat(left, right, blockFrames);
                    Assert.IsTrue(rendered, "fluid_synth_write_float failed during PCM synthesis");

                    for (int i = 0; i < blockFrames; i++)
                    {
                        float sl = left[i];
                        float sr = right[i];
                        sumSquares += sl * sl + sr * sr;
                        sampleCount += 2;
                        float absL = Math.Abs(sl);
                        float absR = Math.Abs(sr);
                        if (absL > peak) peak = absL;
                        if (absR > peak) peak = absR;
                    }
                }

                double rms = Math.Sqrt(sumSquares / sampleCount);
                Assert.IsTrue(rms > 0.001, $"Synthesized PCM RMS must be > 0.001 (got {rms:F6})");
                Assert.IsTrue(peak > 0.01f && peak <= 1.5f, $"Synthesized peak must be audible and non-clipping (got {peak:F4})");
            });

            RunTest(suite, "Test_FluidSynth_Live_AudioDriver_Init_And_Teardown", () =>
            {
                string binDir = Path.Combine(modRootDir, "bin", "Win64_Shipping_Client");
                using var engine = new DWDN_FluidSynthEngine();
                bool ok = engine.Initialize(binDir, ResolveSoundFont(modRootDir), enableAudioDriver: true);
                if (!ok && engine.LastError.Contains("audio driver", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Skip($"No hardware audio output device available: {engine.LastError}");
                }

                Assert.IsTrue(ok, $"FluidSynth live audio driver init failed: {engine.LastError}");
                Assert.IsTrue(engine.HasAudioDriver, "Audio driver handle must be active");
                engine.ProgramChange(0, DWDN_MinstrelConstants.DefaultLuteProgram);
                engine.NoteOn(0, 60, 70);
                Thread.Sleep(60);
                engine.NoteOff(0, 60);
                engine.AllNotesOff(-1);
            });

            sw.Stop();
            suite.DurationMs = sw.Elapsed.TotalMilliseconds;
            return suite;
        }

        /// <summary>
        /// Interactive CLI helper (--play-minstrel) to audition a starter track live via FluidSynth.
        /// </summary>
        public static int PlayLiveAudition(string modRootDir, string? trackId, double durationSeconds)
        {
            string binDir = Path.Combine(modRootDir, "bin", "Win64_Shipping_Client");
            var tracks = LoadLuteTracks(modRootDir);
            if (tracks.Count == 0)
            {
                Console.Error.WriteLine("[Minstrel] No lute MIDI tracks loaded.");
                return 1;
            }

            var selected = tracks[0];
            foreach (var candidate in tracks)
            {
                if (string.Equals(candidate.Id, trackId, StringComparison.OrdinalIgnoreCase))
                {
                    selected = candidate;
                    break;
                }
            }
            var track = ToMixerTrack(selected);
            string soundFont = ResolveSoundFont(modRootDir);

            using var engine = new DWDN_FluidSynthEngine();
            if (!engine.Initialize(binDir, soundFont, enableAudioDriver: true))
            {
                Console.Error.WriteLine($"[Minstrel] Audio init failed: {engine.LastError}");
                return 1;
            }

            Console.WriteLine($"[Minstrel] Playing '{track.Title}' ({track.Id}, GM Program={track.Program}, Driver={engine.ActiveDriver}, SF2={Path.GetFileName(soundFont)}) for {durationSeconds:F1}s...");

            using var mixer = new DWDN_MinstrelAudioMixer(engine);
            var listenerPos = new DWDN_AudioVec3(0f, 0f, 0f);
            var listenerRight = new DWDN_AudioVec3(1f, 0f, 0f);
            mixer.StartOrUpdateSource(1, new DWDN_AudioVec3(1.5f, 2.0f, 0f), track);

            var sw = Stopwatch.StartNew();
            double lastSec = 0.0;
            while (sw.Elapsed.TotalSeconds < durationSeconds)
            {
                double now = sw.Elapsed.TotalSeconds;
                float dt = (float)(now - lastSec);
                lastSec = now;
                mixer.Update(dt, listenerPos, listenerRight);
                Thread.Sleep(10);
            }

            mixer.StopAll();
            Console.WriteLine("[Minstrel] Playback finished cleanly.");
            return 0;
        }

        private static IReadOnlyList<DWDN_Script.Common.Minstrel.DWDN_MinstrelTrackInfo> LoadLuteTracks(string modRootDir)
        {
            DWDN_InstrumentProfiles.TryGetByItemId("dwdn_minstrel_lute", out var lute);
            return DWDN_MinstrelPlaylist.LoadFromModuleRoot(modRootDir).GetTracks(lute);
        }

        private static DWDN_MinstrelTrackInfo ToMixerTrack(DWDN_Script.Common.Minstrel.DWDN_MinstrelTrackInfo track) =>
            new DWDN_MinstrelTrackInfo
            {
                Id = track.Id,
                Title = track.Title,
                Song = track.ParsedTrack,
                Program = DWDN_MinstrelConstants.DefaultLuteProgram,
                OverrideProgram = true,
                Volume = 1f,
                Loop = true
            };

        private static string ResolveSoundFont(string modRootDir)
        {
            string directory = Path.Combine(modRootDir, "ModuleData", "Audio", "SoundFonts");
            string preferred = Path.Combine(directory, "FluidR3_GM.sf2");
            return File.Exists(preferred) ? preferred : Path.Combine(directory, "DWDN_Minstrel.sf2");
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
            => TestRunner.RunTest(suite, testName, testAction);
    }
}
#nullable disable
