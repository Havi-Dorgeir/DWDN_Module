#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DWDN_Script.Client.Audio;
using DWDN_Script.Common.Minstrel;

namespace DWDN_MechanicsTester.Suites
{
    public static class MinstrelGameplayTestSuite
    {
        public static TestSuiteResult Run(string modRootDir)
        {
            var suite = new TestSuiteResult
            {
                SuiteName = "Minstrel Gameplay, Rate-Limiter, Keyboard & Custom MIDI",
                Description = "Validates server rate-limiter/batching, weapon/death stop rules, 2-octave keyboard mapping, custom .mid scanning, and streamed FluidSynth audio."
            };
            var sw = Stopwatch.StartNew();

            RunTest(suite, "Test_ServerRateLimiter_CapsNoteOns_AndPreservesNoteOffs", () =>
            {
                var limiter = new DWDN_MinstrelRateLimiter(
                    noteOnsPerSecond: 24.0,
                    maxNoteOnBurst: 24.0,
                    packetsPerSecond: 25.0,
                    maxPacketBurst: 12.0);

                var batch1 = new List<DWDN_MinstrelNoteEvent>();
                for (int i = 0; i < 16; i++)
                {
                    batch1.Add(new DWDN_MinstrelNoteEvent((byte)(60 + (i % 12)), 100, 10));
                }

                var accepted = new List<DWDN_MinstrelNoteEvent>();
                bool ok1 = limiter.TryFilterBatch(1.00, batch1, accepted, out int dropped1);
                Assert.IsTrue(ok1, "First 16 NoteOns must fit inside 24-note burst");
                Assert.AreEqual(16, accepted.Count, "Expected 16 accepted notes in batch 1");
                Assert.AreEqual(0, dropped1, "Expected 0 dropped notes in batch 1");

                // Immediately send another 16 NoteOns (only 8 NoteOn tokens remain) + 4 NoteOffs
                var batch2 = new List<DWDN_MinstrelNoteEvent>();
                for (int i = 0; i < 12; i++)
                {
                    batch2.Add(new DWDN_MinstrelNoteEvent((byte)(60 + i), 90, 5));
                }
                for (int i = 0; i < 4; i++)
                {
                    batch2.Add(new DWDN_MinstrelNoteEvent((byte)(60 + i), 0, 5)); // NoteOff
                }

                bool ok2 = limiter.TryFilterBatch(1.01, batch2, accepted, out int dropped2);
                Assert.IsTrue(ok2, "Batch 2 must pass partially");
                int acceptedOns = 0;
                int acceptedOffs = 0;
                foreach (var n in accepted)
                {
                    if (n.Velocity == 0) acceptedOffs++;
                    else acceptedOns++;
                }
                Assert.AreEqual(8, acceptedOns, "Only 8 NoteOns remained in the 24/sec budget");
                Assert.AreEqual(4, acceptedOffs, "All 4 NoteOffs must be preserved to prevent stuck notes");
                Assert.AreEqual(4, dropped2, "4 excess NoteOns must be clipped");

                // Refill after 1.0 second
                var batch3 = new List<DWDN_MinstrelNoteEvent>
                {
                    new DWDN_MinstrelNoteEvent(200, 250, 9999)
                };
                bool ok3 = limiter.TryFilterBatch(2.05, batch3, accepted, out int dropped3);
                Assert.IsTrue(ok3, "Token bucket must refill after 1 second");
                Assert.AreEqual(1, accepted.Count, "Refilled note must be accepted");
                Assert.AreEqual((byte)127, accepted[0].Note, "MIDI note must be clamped to 127");
                Assert.AreEqual((byte)127, accepted[0].Velocity, "MIDI velocity must be clamped to 127");
                Assert.AreEqual((ushort)DWDN_MinstrelConstants.MaxDeltaMs, accepted[0].DeltaMs, "DeltaMs must be clamped to 4095");
            });

            RunTest(suite, "Test_ClientNoteBatcher_TimeAndCountFlush_AndDeltaMs", () =>
            {
                var batcher = new DWDN_MinstrelNoteBatcher(flushIntervalSeconds: 0.075, flushCountThreshold: 12);
                var outBatch = new List<DWDN_MinstrelNoteEvent>();

                batcher.EnqueueNote(10.000, 24, 60, 96);
                batcher.EnqueueNote(10.025, 24, 64, 96);
                Assert.IsFalse(batcher.FlushIfReady(10.040, force: false, outBatch, out _),
                    "Should not flush before 75ms or 12-note threshold");

                // At 75ms elapsed from batch start, flush is ready
                Assert.IsTrue(batcher.FlushIfReady(10.075, force: false, outBatch, out int prog),
                    "Should flush once 75ms window elapses");
                Assert.AreEqual(24, prog, "Program should match enqueued program");
                Assert.AreEqual(2, outBatch.Count, "Batch must contain both enqueued notes");
                Assert.AreEqual((ushort)0, outBatch[0].DeltaMs, "First note in batch must have deltaMs=0");
                Assert.AreEqual((ushort)25, outBatch[1].DeltaMs, "Second note deltaMs must equal 25ms");

                // Exceeding 12 notes triggers count flush and respects 16-note packet cap
                for (int i = 0; i < 20; i++)
                {
                    batcher.EnqueueNote(20.0 + i * 0.005, 24, (byte)(48 + i), 80);
                }
                Assert.IsTrue(batcher.FlushIfReady(20.010, force: false, outBatch, out _),
                    "Count >= 12 must trigger immediate flush");
                Assert.AreEqual(16, outBatch.Count, "Single batch must cap at 16 notes");
                Assert.AreEqual(4, batcher.PendingCount, "Remaining 4 notes stay queued");
            });

            RunTest(suite, "Test_MinstrelStateValidator_LuteInHand_WeaponSwitch_And_Death", () =>
            {
                Assert.IsTrue(DWDN_MinstrelStateValidator.CanPlayLute(
                    isAlive: true, isHuman: true,
                    primaryItemId: DWDN_MinstrelConstants.LuteItemId, offhandItemId: "",
                    isUsingOtherObject: false),
                    "Alive human wielding dwdn_minstrel_lute must be allowed to play");

                Assert.IsTrue(DWDN_MinstrelStateValidator.CanPlayLute(
                    isAlive: true, isHuman: true,
                    primaryItemId: "", offhandItemId: DWDN_MinstrelConstants.LuteItemId,
                    isUsingOtherObject: false),
                    "Holding lute in offhand must also be valid");

                Assert.IsFalse(DWDN_MinstrelStateValidator.CanPlayLute(
                    isAlive: true, isHuman: true,
                    primaryItemId: "dwdn_falchion", offhandItemId: "",
                    isUsingOtherObject: false),
                    "Switching away from lute to another weapon must stop playback");

                Assert.IsFalse(DWDN_MinstrelStateValidator.CanPlayLute(
                    isAlive: false, isHuman: true,
                    primaryItemId: DWDN_MinstrelConstants.LuteItemId, offhandItemId: "",
                    isUsingOtherObject: false),
                    "Dead agent must not continue playing");

                Assert.IsFalse(DWDN_MinstrelStateValidator.CanPlayLute(
                    isAlive: true, isHuman: true,
                    primaryItemId: DWDN_MinstrelConstants.LuteItemId, offhandItemId: "",
                    isUsingOtherObject: true),
                    "Agent using another MissionObject (siege/ladder) must stop playing");
            });

            RunTest(suite, "Test_KeyboardMap_TwoOctaves_And_OctaveShift", () =>
            {
                Assert.AreEqual(25, DWDN_MinstrelKeyboardMap.AllBindings.Count, "2-octave layout must expose 25 chromatic keys");

                Assert.IsTrue(DWDN_MinstrelKeyboardMap.TryGetMidiNote(DWDN_MinstrelPianoKey.Z, 0, out byte z0), "Z key must resolve");
                Assert.AreEqual((byte)48, z0, "Z at octave 0 must map to C3 (48)");

                Assert.IsTrue(DWDN_MinstrelKeyboardMap.TryGetMidiNote(DWDN_MinstrelPianoKey.M, 0, out byte m0), "M key must resolve");
                Assert.AreEqual((byte)59, m0, "M at octave 0 must map to B3 (59)");

                Assert.IsTrue(DWDN_MinstrelKeyboardMap.TryGetMidiNote(DWDN_MinstrelPianoKey.Q, 0, out byte q0), "Q key must resolve");
                Assert.AreEqual((byte)60, q0, "Q at octave 0 must map to C4 (60)");

                Assert.IsTrue(DWDN_MinstrelKeyboardMap.TryGetMidiNote(DWDN_MinstrelPianoKey.I, 0, out byte i0), "I key must resolve");
                Assert.AreEqual((byte)72, i0, "I at octave 0 must map to C5 (72)");

                Assert.IsTrue(DWDN_MinstrelKeyboardMap.TryGetMidiNote(DWDN_MinstrelPianoKey.Q, +1, out byte qPlus1), "Q at +1 octave must resolve");
                Assert.AreEqual((byte)72, qPlus1, "Q at octave +1 must shift up 12 semitones to C5 (72)");

                Assert.IsTrue(DWDN_MinstrelKeyboardMap.TryGetMidiNote(DWDN_MinstrelPianoKey.Z, -99, out byte zClampedLow), "Z at clamped low octave must resolve");
                Assert.AreEqual((byte)24, zClampedLow, "Octave shift must clamp at -2 (C1 = 24)");

                Assert.IsTrue(DWDN_MinstrelKeyboardMap.TryGetMidiNote(DWDN_MinstrelPianoKey.I, +99, out byte iClampedHigh), "I at clamped high octave must resolve");
                Assert.AreEqual((byte)96, iClampedHigh, "Octave shift must clamp at +2 (C7 = 96)");

                Assert.AreEqual("C4", DWDN_MinstrelKeyboardMap.FormatNoteName(60), "MIDI 60 must format as C4");
                Assert.AreEqual("C3 - C5", DWDN_MinstrelKeyboardMap.FormatOctaveRange(0), "Octave 0 range must be C3 - C5");
            });

            RunTest(suite, "Test_CustomMidiCatalog_ScansFilters_AndRejectsCorruptedMTrkMTrk", () =>
            {
                string tempRoot = Path.Combine(Path.GetTempPath(), "dwdn_midi_scan_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempRoot);
                try
                {
                    string validSource = Path.Combine(modRootDir, "ModuleData", "Audio", "midi", "skye_boat_song.mid");
                    Assert.IsTrue(File.Exists(validSource), $"Starter MIDI missing: {validSource}");

                    string validCopy = Path.Combine(tempRoot, "01_valid_skye.mid");
                    File.Copy(validSource, validCopy);

                    string corruptPath = Path.Combine(tempRoot, "02_corrupt_mtrk.mid");
                    File.WriteAllBytes(corruptPath, new byte[]
                    {
                        (byte)'M', (byte)'T', (byte)'h', (byte)'d',
                        0x00, 0x00, 0x00, 0x06,
                        0x00, 0x01, 0x00, 0x01, 0x03, 0xC0,
                        (byte)'M', (byte)'T', (byte)'r', (byte)'k',
                        (byte)'M', (byte)'T', (byte)'r', (byte)'k',
                        0x00, 0x00, 0x00, 0x10,
                        0x00, 0x90, 0x3C, 0x40
                    });

                    // Non-MIDI file that must be ignored
                    File.WriteAllText(Path.Combine(tempRoot, "readme.txt"), "ignore me");

                    var entries = DWDN_MinstrelCustomMidiCatalog.ScanDirectories(new[]
                    {
                        new KeyValuePair<string, string>(Path.Combine(tempRoot, "missing_subdir"), "Missing"),
                        new KeyValuePair<string, string>(tempRoot, "TempTest")
                    });

                    Assert.AreEqual(2, entries.Count, "Scanner must include only .mid/.midi files and ignore .txt/missing dirs");

                    Assert.IsTrue(entries[0].IsValid, "Valid MIDI entry must pass validation");
                    Assert.IsTrue(entries[0].DurationSeconds > 5.0, "Valid MIDI entry must populate duration");

                    Assert.IsFalse(entries[1].IsValid, "Corrupted MTrkMTrk MIDI must be marked invalid without throwing");
                    Assert.IsTrue(entries[1].ErrorMessage.Contains("MTrkMTrk", StringComparison.OrdinalIgnoreCase),
                        $"Expected MTrkMTrk error, got: {entries[1].ErrorMessage}");

                    var loadOk = DWDN_MinstrelCustomMidiCatalog.TryLoadTrack(validCopy);
                    Assert.IsTrue(loadOk.Success && loadOk.Track != null, "TryLoadTrack must succeed on valid MIDI");

                    var loadBad = DWDN_MinstrelCustomMidiCatalog.TryLoadTrack(corruptPath);
                    Assert.IsFalse(loadBad.Success, "TryLoadTrack must fail safely on corrupted MIDI");
                    Assert.IsTrue(loadBad.ErrorMessage.Contains("MTrkMTrk", StringComparison.OrdinalIgnoreCase),
                        $"TryLoadTrack error should explain MTrkMTrk corruption: {loadBad.ErrorMessage}");
                }
                finally
                {
                    try { Directory.Delete(tempRoot, recursive: true); } catch { }
                }
            });

            RunTest(suite, "Test_AudioMixer_StreamedKeyboardNotes_RenderNonZeroPcm", () =>
            {
                string binDir = Path.Combine(modRootDir, "bin", "Win64_Shipping_Client");
                var playlist = DWDN_MinstrelPlaylist.LoadFromModuleRoot(modRootDir);
                using var engine = new DWDN_FluidSynthEngine();
                bool ok = engine.Initialize(binDir, playlist.ResolvedSoundFontPath, enableAudioDriver: false);
                Assert.IsTrue(ok, $"FluidSynth offline init failed: {engine.LastError}");

                using var mixer = new DWDN_MinstrelAudioMixer(engine);
                var listenerPos = new DWDN_AudioVec3(0f, 0f, 0f);
                var listenerRight = new DWDN_AudioVec3(1f, 0f, 0f);
                var bardPos = new DWDN_AudioVec3(1f, 2f, 0f);

                mixer.StartOrUpdateStreamSource(77, bardPos, DWDN_MinstrelConstants.DefaultLuteProgram);
                mixer.EnqueueStreamNote(77, bardPos, DWDN_MinstrelConstants.DefaultLuteProgram, 60, 100, delaySeconds: 0.0);
                mixer.EnqueueStreamNote(77, bardPos, DWDN_MinstrelConstants.DefaultLuteProgram, 64, 100, delaySeconds: 0.05);
                mixer.EnqueueStreamNote(77, bardPos, DWDN_MinstrelConstants.DefaultLuteProgram, 67, 100, delaySeconds: 0.10);

                const int sampleRate = 48000;
                const int blockFrames = 256;
                float dt = blockFrames / (float)sampleRate;
                var left = new float[blockFrames];
                var right = new float[blockFrames];
                double sumSq = 0.0;
                long count = 0;

                int blocks = (int)(0.5 * sampleRate / blockFrames);
                for (int b = 0; b < blocks; b++)
                {
                    mixer.Update(dt, listenerPos, listenerRight);
                    Assert.IsTrue(engine.RenderFloat(left, right, blockFrames), "RenderFloat must succeed");
                    for (int i = 0; i < blockFrames; i++)
                    {
                        sumSq += left[i] * left[i] + right[i] * right[i];
                        count += 2;
                    }
                }

                double rms = Math.Sqrt(sumSq / count);
                Assert.IsTrue(rms > 0.001, $"Streamed keyboard notes must synthesize audible PCM (RMS={rms:F6})");
            });

            sw.Stop();
            suite.DurationMs = sw.Elapsed.TotalMilliseconds;
            return suite;
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
            => TestRunner.RunTest(suite, testName, testAction);
    }
}
#nullable disable
