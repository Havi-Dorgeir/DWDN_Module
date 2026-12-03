#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DWDN_Script.Client.Audio;
using DWDN_Script.Client.Behaviors;
using DWDN_Script.Common.Minstrel;
using LegacyPlaylist = DWDN_Script.Client.Audio.DWDN_MinstrelPlaylist;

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

            RunTest(suite, nameof(Test_MinstrelMenuXml_And_TrackSearchFilter),
                () => Test_MinstrelMenuXml_And_TrackSearchFilter(modRootDir));
            RunTest(suite, nameof(Test_MinstrelTrackLabelsStayInBounds),
                () => Test_MinstrelTrackLabelsStayInBounds(modRootDir));
            RunTest(suite, nameof(Test_LuteVisualSwitchesImmediately), Test_LuteVisualSwitchesImmediately);
            RunTest(suite, nameof(Test_LuteVisualHolsterAndRemoval), Test_LuteVisualHolsterAndRemoval);
            RunTest(suite, nameof(Test_LuteVisualDamageInterrupt), Test_LuteVisualDamageInterrupt);
            RunTest(suite, nameof(Test_DamageStopsMusicAndLutePose), () => Test_DamageStopsMusicAndLutePose(modRootDir));
            RunTest(suite, nameof(Test_LuteControllerSwapsVisualOnly), () => Test_LuteControllerSwapsVisualOnly(modRootDir));
            RunTest(suite, nameof(Test_LuteItemLGripMatchesPlayingPose), () => Test_LuteItemLGripMatchesPlayingPose(modRootDir));
            RunTest(suite, nameof(Test_HornItemLGripMatchesPlayingPose), Test_HornItemLGripMatchesPlayingPose);
            RunTest(suite, nameof(Test_HornItemRMasksAreRestored), Test_HornItemRMasksAreRestored);
            RunTest(suite, nameof(Test_HornWeaponSwitchClearsAttachment), () => Test_HornWeaponSwitchClearsAttachment(modRootDir));

            RunTest(suite, "Test_ServerTrackClock_PauseResumeGraceAndLateJoin", () =>
            {
                double elapsed = DWDN_MinstrelLogic.ComputeElapsedSeconds(0, 10, 13, false);
                Assert.AreEqual(3.0, elapsed, "Running clock advances");
                Assert.AreEqual(3.0, DWDN_MinstrelLogic.ComputeElapsedSeconds(elapsed, 13, 30, true), "Paused clock is frozen");
                Assert.AreEqual(5.0, DWDN_MinstrelLogic.ComputeElapsedSeconds(elapsed, 30, 32, false), "Resume retains accumulated time");
                Assert.IsFalse(DWDN_MinstrelLogic.ShouldAutoStopOnServer(6.499, 5), "Keep state during grace");
                Assert.IsTrue(DWDN_MinstrelLogic.ShouldAutoStopOnServer(6.5, 5), "Stop at the grace deadline");
                Assert.IsFalse(DWDN_MinstrelLogic.ShouldAutoStopOnServer(100, 0), "Streams have no duration deadline");
                Assert.IsTrue(DWDN_MinstrelLogic.ShouldSyncToLateJoiner(4, 5), "Allow exactly one second remaining");
                Assert.IsFalse(DWDN_MinstrelLogic.ShouldSyncToLateJoiner(4.001, 5), "Skip tracks with under one second remaining");
            });

            RunTest(suite, "Test_BuiltinMidiCatalogs_LuteAndHorn", () =>
            {
                var catalog = DWDN_Script.Common.Minstrel.DWDN_MinstrelPlaylist.LoadFromModuleRoot(modRootDir);
                foreach (var profile in DWDN_InstrumentProfiles.All)
                {
                    Assert.IsTrue(DWDN_MinstrelStateValidator.IsSupportedInstrument(profile.ItemId), "Instrument must be supported");
                    var tracks = catalog.GetTracks(profile);
                    string folder = Path.Combine(modRootDir, "ModuleData", "Audio", "midi", profile.MidiSubfolder);
                    Assert.IsTrue(tracks.Count > 0, $"Catalog is empty for {profile.ItemId}");
                    Assert.AreEqual(Directory.GetFiles(folder, "*.mid").Length, tracks.Count, "Every bundled MIDI must parse");
                    foreach (var track in tracks)
                    {
                        Assert.AreEqual(profile.ItemId, track.ProfileItemId, "Track is assigned to its instrument");
                        Assert.IsTrue(track.DurationSeconds > 0, "Track duration must be positive");
                    }

                    if (!profile.IsMonophonic)
                    {
                        var expectedTitles = new[]
                        {
                            "Гадявские волки", "Даэвденский походный марш", "Де Борн", "За Всеотца", "Кодекс Вельможи",
                            "Наши идут на Дворусту", "Пехота, запевай",
                            "Пусти меня, десятник! (Обороне Тарвика посвящается)", "Слепое зло",
                            "Филин Арсатайс - Ночь из Рынды"
                        };
                        var expectedIds = expectedTitles.Select(title => "ПрушковецЪ - " + title).Append("greensleeves");
                        Assert.IsTrue(tracks.Select(track => track.Id).ToHashSet().SetEquals(expectedIds),
                            "The lute catalog must match the eleven bundled MIDI filenames");
                        Assert.IsTrue(tracks.Any(track => track.Id == "ПрушковецЪ - Гадявские волки" &&
                            string.Equals(track.Title, track.Id, StringComparison.OrdinalIgnoreCase)),
                            "The menu displays the bundled Russian title");
                        continue;
                    }

                    var signals = new[] { "01_charge", "02_rally", "03_retreat", "04_royal_fanfare" };
                    foreach (string signal in signals)
                    {
                        var track = catalog.FindTrack(profile, -1, signal);
                        Assert.IsTrue(track != null, $"Missing horn signal {signal}");
                        Assert.IsTrue(track.DurationSeconds >= 2 && track.DurationSeconds <= 5, "Horn signals last 2 to 5 seconds");
                        int active = 0;
                        foreach (var note in track.ParsedTrack.Events)
                        {
                            if (note.Kind == DWDN_MidiEventKind.NoteOn)
                            {
                                Assert.IsTrue(note.Data1 >= 48 && note.Data1 <= 62, "Horn signal pitch must be in the middle register");
                                Assert.AreEqual(0, active, "Horn signals are monophonic");
                                active++;
                            }
                            else if (note.Kind == DWDN_MidiEventKind.NoteOff)
                                active--;
                        }
                        Assert.AreEqual(0, active, "All horn notes end");
                    }
                }
            });

            RunTest(suite, nameof(Test_ModuleSoundsXml_And_OggBank_Completeness),
                () => Test_ModuleSoundsXml_And_OggBank_Completeness(modRootDir));
            RunTest(suite, nameof(Test_InstrumentNoteSelector_VelocityLayers_ChordPriority_And_Monophony),
                Test_InstrumentNoteSelector_VelocityLayers_ChordPriority_And_Monophony);

            RunTest(suite, nameof(Test_InstrumentProfiles_And_WarHornXml_And_LoadoutSlot3),
                () => Test_InstrumentProfiles_And_WarHornXml_And_LoadoutSlot3(modRootDir));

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
                    string validSource = Path.Combine(modRootDir, "ModuleData", "Audio", "midi", "lute",
                        "ПрушковецЪ - Гадявские волки.mid");
                    Assert.IsTrue(File.Exists(validSource), $"Starter MIDI missing: {validSource}");

                    string validCopy = Path.Combine(tempRoot, "01_valid_lute.mid");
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
                var playlist = LegacyPlaylist.LoadFromModuleRoot(modRootDir);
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

        private static void Test_MinstrelMenuXml_And_TrackSearchFilter(string modRootDir)
        {
            var menu = XDocument.Load(Path.Combine(modRootDir, "GUI", "Prefabs", "DWDN_MinstrelMenu.xml"));
            var attributes = menu.Descendants().Attributes().Select(attribute => attribute.Value).ToArray();
            foreach (string binding in new[] { "@SearchQuery", "ExecuteTogglePause", "ExecuteRefreshCustom", "@IsHornMode", "{FilteredTracks}" })
                Assert.IsTrue(attributes.Contains(binding), $"Missing Minstrel menu binding {binding}");

            foreach (var dimension in new[] { "Width", "Height" })
            {
                foreach (var widget in menu.Descendants().Where(widget => widget.Attribute("Suggested" + dimension) != null))
                    Assert.AreEqual("Fixed", (string?)widget.Attribute(dimension + "SizePolicy"), $"Fixed {dimension} for {widget.Name}");
            }

            var scrollPanels = menu.Descendants("ScrollablePanel").ToArray();
            Assert.AreEqual(2, scrollPanels.Length, "Both instruments have a scroll panel");
            var ids = menu.Descendants().Attributes("Id").Select(id => id.Value).ToArray();
            Assert.AreEqual(ids.Length, ids.Distinct().Count(), "Menu widget IDs must be unique");
            foreach (string instrument in new[] { "Lute", "Horn" })
            {
                var scroll = scrollPanels.Single(panel => (string?)panel.Attribute("Id") == instrument + "TrackScrollPanel");
                Assert.AreEqual("StretchToParent", (string?)scroll.Attribute("HeightSizePolicy"), $"{instrument} list fills remaining height");
                Assert.AreEqual(instrument + "TrackClip", (string?)scroll.Attribute("ClipRect"), $"{instrument} clip binding");
                Assert.AreEqual(instrument + "TrackClip\\" + instrument + "TrackList", (string?)scroll.Attribute("InnerPanel"), $"{instrument} list binding");
                Assert.AreEqual(instrument + "TrackScrollbar", (string?)scroll.Attribute("VerticalScrollbar"), $"{instrument} scrollbar binding");
            }

            string builtin = DWDN_MinstrelCustomMidiCatalog.FormatMenuTitle("Skye Boat Song", isCustom: false);
            string custom = DWDN_MinstrelCustomMidiCatalog.FormatMenuTitle("Evening Song", isCustom: true);
            Assert.AreEqual("Skye Boat Song", builtin, "Bundled tracks display their title");
            Assert.AreEqual("[Custom] Evening Song", custom, "Custom track tag");

            var titles = new[] { builtin, custom };
            Assert.AreEqual(2, titles.Count(title => DWDN_MinstrelCustomMidiCatalog.MatchesMenuSearch(title, "   ")), "Whitespace shows all tracks");
            Assert.AreEqual(2, titles.Count(title => DWDN_MinstrelCustomMidiCatalog.MatchesMenuSearch(title, " SONG ")), "Search ignores case and trims whitespace");
            Assert.AreEqual(builtin, titles.Single(title => DWDN_MinstrelCustomMidiCatalog.MatchesMenuSearch(title, "skye")), "Find built-in tracks by title");
            Assert.IsFalse(titles.Any(title => DWDN_MinstrelCustomMidiCatalog.MatchesMenuSearch(title, "[Daedwen]")),
                "The old built-in tag no longer appears in searches");
            Assert.AreEqual(custom, titles.Single(title => DWDN_MinstrelCustomMidiCatalog.MatchesMenuSearch(title, "[CUSTOM]")), "Find custom tracks by tag");
            Assert.IsFalse(titles.Any(title => DWDN_MinstrelCustomMidiCatalog.MatchesMenuSearch(title, "missing")), "Unmatched search results are empty");
        }

        private static void Test_MinstrelTrackLabelsStayInBounds(string modRootDir)
        {
            string prefabs = Path.Combine(modRootDir, "GUI", "Prefabs");
            var hud = XDocument.Load(Path.Combine(prefabs, "DWDN_MinstrelHUD.xml"));
            var strip = hud.Descendants("Widget").Single(widget => (string?)widget.Attribute("Id") == "MinstrelHudStrip");
            Assert.AreEqual("Fixed", (string?)strip.Attribute("HeightSizePolicy"), "HUD height is fixed");
            Assert.AreEqual("true", (string?)strip.Attribute("ClipContents"), "HUD clips its contents");

            var menu = XDocument.Load(Path.Combine(prefabs, "DWDN_MinstrelMenu.xml"));
            foreach (var binding in new[] { (hud, "@StatusText", 1), (menu, "@DisplayTitle", 2), (menu, "@CurrentTrackDisplay", 2) })
            {
                var labels = binding.Item1.Descendants("TextWidget")
                    .Where(widget => (string?)widget.Attribute("Text") == binding.Item2).ToArray();
                Assert.AreEqual(binding.Item3, labels.Length, $"Label count for {binding.Item2}");
                foreach (var label in labels)
                {
                    Assert.AreEqual("true", (string?)label.Attribute("ClipContents"), $"{binding.Item2} clips to its bounds");
                    Assert.IsFalse((string?)label.Attribute("HeightSizePolicy") == "CoverChildren",
                        $"{binding.Item2} cannot grow with its text");
                }
            }
        }

        private static void Test_ModuleSoundsXml_And_OggBank_Completeness(string modRootDir)
        {
            var root = XDocument.Load(Path.Combine(modRootDir, "ModuleData", "module_sounds.xml")).Root!;
            Assert.AreEqual("base", root.Name.LocalName, "Module sound XML root");
            Assert.AreEqual("module_sound", (string?)root.Attribute("type"), "Module sound XML type");
            var entries = root.Element("module_sounds")!.Elements("module_sound")
                .ToDictionary(element => (string)element.Attribute("name")!, StringComparer.Ordinal);
            Assert.AreEqual(99, entries.Count, "Exactly 99 unique sound events must exist");

            foreach (var bank in new[]
            {
                (Instrument: "lute", Min: 48, Max: 84, Category: "mission_combat", Suffixes: new[] { "_soft", "_loud" }),
                (Instrument: "horn", Min: 43, Max: 67, Category: "mission_combat", Suffixes: new[] { "" })
            })
            {
                for (int note = bank.Min; note <= bank.Max; note++)
                {
                    foreach (string suffix in bank.Suffixes)
                    {
                        string sample = $"note_{note}{suffix}";
                        string path = $"dwdn_{bank.Instrument}/{sample}.ogg";
                        var entry = entries[$"dwdn/{bank.Instrument}/{sample}"];
                        Assert.AreEqual("false", (string?)entry.Attribute("is_2d"), $"3D sound flag for {path}");
                        Assert.AreEqual(bank.Category, (string?)entry.Attribute("sound_category"), $"Category for {path}");
                        Assert.AreEqual(path, (string?)entry.Attribute("path"), $"Sample path for {path}");
                        var file = new FileInfo(Path.Combine(modRootDir, "ModuleSounds", path));
                        Assert.IsTrue(file.Exists && file.Length > 1024, $"Missing or truncated sample {path}");
                    }
                }
            }
        }

        private static void Test_InstrumentNoteSelector_VelocityLayers_ChordPriority_And_Monophony()
        {
            Assert.IsTrue(DWDN_InstrumentProfiles.TryGetByItemId("dwdn_minstrel_lute", out var lute), "Lute profile");
            Assert.IsTrue(DWDN_InstrumentProfiles.TryGetByItemId("dwdn_war_horn", out var horn), "Horn profile");
            var selected = new List<DWDN_SelectedNote>();
            DWDN_InstrumentNoteSelector.SelectNotesForTick(lute, new[]
            {
                new DWDN_MinstrelNoteEvent(36, 74, 0),
                new DWDN_MinstrelNoteEvent(96, 75, 0),
                new DWDN_MinstrelNoteEvent(60, 0, 0)
            }, selected);
            Assert.AreEqual(2, selected.Count, "NoteOff must be ignored");
            Assert.AreEqual((byte)48, selected[0].Note, "Fold low pitch up");
            Assert.AreEqual((byte)84, selected[1].Note, "Fold high pitch down");
            Assert.IsFalse(selected[0].IsLoud, "Velocity 74 must be soft");
            Assert.IsTrue(selected[1].IsLoud, "Velocity 75 must be loud");
            Assert.AreEqual("dwdn/lute/note_48_soft",
                DWDN_InstrumentNoteSelector.ResolveSoundEventName(lute, selected[0].Note, selected[0].IsLoud), "Soft event");
            Assert.AreEqual("dwdn/lute/note_84_loud",
                DWDN_InstrumentNoteSelector.ResolveSoundEventName(lute, selected[1].Note, selected[1].IsLoud), "Loud event");

            var chord = Enumerable.Range(55, 10)
                .Select(note => new DWDN_MinstrelNoteEvent((byte)note, (byte)(note + 40), 0)).ToList();
            chord.Insert(3, new DWDN_MinstrelNoteEvent(84, 1, 0));
            chord.Add(new DWDN_MinstrelNoteEvent(48, 1, 0));
            DWDN_InstrumentNoteSelector.SelectNotesForTick(lute, chord, selected);
            Assert.AreEqual(8, selected.Count, "Lute chord limit");
            Assert.IsTrue(selected.Select(note => (int)note.Note)
                .SequenceEqual(new[] { 48, 84, 64, 63, 62, 61, 60, 59 }), "Keep bass, melody and six loudest notes");

            DWDN_InstrumentNoteSelector.SelectNotesForTick(horn, new[]
            {
                new DWDN_MinstrelNoteEvent(67, 45, 0),
                new DWDN_MinstrelNoteEvent(66, 127, 0),
                new DWDN_MinstrelNoteEvent(79, 60, 0)
            }, selected);
            Assert.AreEqual(1, selected.Count, "Horn must play one note");
            Assert.AreEqual((byte)67, selected[0].Note, "Highest folded pitch must win");
            Assert.AreEqual((byte)60, selected[0].Velocity, "Higher velocity breaks equal pitch ties");
            Assert.IsTrue(selected[0].IsLoud, "Horn always selects its single layer");
            Assert.AreEqual("dwdn/horn/note_67",
                DWDN_InstrumentNoteSelector.ResolveSoundEventName(horn, selected[0].Note, selected[0].IsLoud), "Horn event");
        }

        private static void Test_InstrumentProfiles_And_WarHornXml_And_LoadoutSlot3(string modRootDir)
        {
            const string luteId = "dwdn_minstrel_lute";
            const string hornId = "dwdn_war_horn";
            const string kingId = "mp_ALberic_Devald_hero";
            const string sotnikId = "mp_Sotnik";

            Assert.IsTrue(DWDN_InstrumentProfiles.TryGetByItemId(luteId, out var lute), "Lute profile must exist");
            Assert.IsTrue(DWDN_InstrumentProfiles.TryGetByItemId(hornId, out var horn), "War horn profile must exist");
            Assert.IsFalse(DWDN_InstrumentProfiles.IsSupportedInstrument(""), "Empty slot must not be an instrument");
            Assert.AreEqual(((byte)48, (byte)84, 8, false),
                (lute.MinMidiNote, lute.MaxMidiNote, lute.MaxPolyphonyPerTick, lute.IsMonophonic), "Lute note range and polyphony");
            Assert.AreEqual(((byte)43, (byte)67, 1, true),
                (horn.MinMidiNote, horn.MaxMidiNote, horn.MaxPolyphonyPerTick, horn.IsMonophonic), "War horn note range and polyphony");
            Assert.AreEqual((35f, 42f), lute.GetEffectiveHearRadius(sotnikId), "Lute radii");
            Assert.AreEqual((35f, 42f), lute.GetEffectiveHearRadius(kingId), "King's lute radii");
            Assert.AreEqual((70f, 80f), horn.GetEffectiveHearRadius(sotnikId), "War horn radii");
            Assert.AreEqual((95f, 105f), horn.GetEffectiveHearRadius(kingId), "King's war horn radii");
            Assert.AreEqual((byte)59, lute.FoldNoteToRange(35), "Lute must fold up by whole octaves");
            Assert.AreEqual((byte)67, horn.FoldNoteToRange(79), "War horn must fold down by an octave");
            Assert.AreEqual((byte)55, horn.FoldNoteToRange(55), "In-range note must stay unchanged");

            string moduleData = Path.Combine(modRootDir, "ModuleData");
            var weaponsXml = XDocument.Load(Path.Combine(moduleData, "mpitems", "dwdn_weapon.xml"));
            var item = weaponsXml.Descendants("Item").Single(i => (string?)i.Attribute("id") == hornId);
            Assert.AreEqual("mace_right_hip:sword_left_hip", (string?)item.Attribute("item_holsters"),
                "The horn must use native holsters with draw actions for animated weapon cycling");
            var weapons = item.Descendants("Weapon").ToArray();
            Assert.AreEqual(2, weapons.Length, "War horn must have two weapon usages");
            Assert.AreEqual("onehanded_block_shield_swing", (string?)weapons[0].Attribute("item_usage"), "Lowered horn usage");
            Assert.AreEqual("dwdn_horn_play", (string?)weapons[1].Attribute("item_usage"), "Raised horn usage");
            Assert.AreEqual("true", (string?)weapons[0].Element("WeaponFlags")?.Attribute("MeleeWeapon"),
                "The lowered horn must be wieldable");
            Assert.AreEqual("true", (string?)weapons[1].Element("WeaponFlags")?.Attribute("MeleeWeapon"),
                "The playing horn must remain wieldable after being holstered");
            var luteItem = weaponsXml.Descendants("Item").Single(e => (string?)e.Attribute("id") == luteId);
            var luteWeapons = luteItem.Descendants("Weapon").ToArray();
            Assert.AreEqual(2, luteWeapons.Length, "Lute must have two weapon usages");
            foreach (var luteWeapon in luteWeapons)
                Assert.AreEqual("true", (string?)luteWeapon.Element("WeaponFlags")?.Attribute("MeleeWeapon"),
                    "Both lute usages must remain wieldable after being holstered");
            Assert.AreEqual("0.07, 0, 0.08", (string?)luteWeapons[0].Attribute("position"), "Combat grip position");
            Assert.AreEqual("0, -90, 0", (string?)luteWeapons[0].Attribute("rotation"), "Combat grip rotation");
            Assert.AreEqual("dwdn_lute_play", (string?)luteWeapons[1].Attribute("item_usage"), "Playing grip usage");
            Assert.AreEqual("drinking_horn", (string?)item.Attribute("mesh"), "War horn mesh");
            Assert.AreEqual("5", (string?)weapons[0].Attribute("swing_damage"), "Lowered horn swing damage");
            Assert.AreEqual("Blunt", (string?)weapons[0].Attribute("swing_damage_type"), "Lowered horn damage type");
            Assert.AreEqual("0", (string?)weapons[1].Attribute("swing_damage"), "Raised horn swing damage");

            var usages = XDocument.Load(Path.Combine(moduleData, "item_usage_sets.xml")).Descendants("item_usage_set");
            var luteUsage = usages.Single(u => (string?)u.Attribute("id") == "dwdn_lute_play");
            Assert.IsTrue(luteUsage.Descendants("idle").Select(idle => (string?)idle.Attribute("action"))
                .SequenceEqual(new[] { "act_idle_unarmed_1", "act_idle_unarmed_1_left_stance" }),
                "Channel 0 must use Native movement-compatible idles");
            var hornUsage = usages.Single(u => (string?)u.Attribute("id") == "dwdn_horn_play");
            Assert.IsTrue(hornUsage.Element("usages") is { HasElements: false }, "War horn must have no attack or parry actions");

            string managerSource = File.ReadAllText(Path.Combine(moduleData, "scripts", "DWDN_Script",
                "Common", "Duchies", "DWDN_DuchyManager.cs"));
            foreach (string classId in new[] { sotnikId, kingId })
            {
                var definition = Regex.Match(managerSource,
                    $@"var\s+(\w+)\s*=\s*new DWDN_ClassDefinition\(\s*""{classId}""");
                Assert.IsTrue(definition.Success, $"Missing class definition for {classId}");
                string variable = definition.Groups[1].Value;
                int start = definition.Index + definition.Length;
                int end = managerSource.IndexOf($"{variable}.DefaultLoadout =", start, StringComparison.Ordinal);
                Assert.IsTrue(end >= start, $"Missing default loadout for {classId}");
                string setup = managerSource.Substring(start, end - start);
                Assert.IsTrue(Regex.IsMatch(setup,
                    $@"\b{variable}\.AllowedWeaponsSlot3\.AddRange\(new\[\]\s*\{{\s*""{hornId}""\s*,\s*""""\s*\}}\);"),
                    $"Slot 3 for {classId} must allow the war horn and the empty slot");
            }
        }

        private static void Test_LuteVisualSwitchesImmediately()
        {
            var state = new DWDN_LuteVisualState();
            Assert.AreEqual(DWDN_LuteVisualPhase.Combat, state.Update(0), "First combat frame");
            Assert.AreEqual(DWDN_LuteVisualPhase.Playing, state.Update(1), "Play immediately in instrument usage");
            Assert.AreEqual(DWDN_LuteVisualPhase.Playing, state.Update(1), "Remain in playing phase across ticks");
            Assert.AreEqual(DWDN_LuteVisualPhase.Combat, state.Update(0), "Leave playing on the first combat tick");
            Assert.AreEqual(DWDN_LuteVisualPhase.Playing, state.Update(1), "Rapid reversal starts playing immediately");
        }

        private static void Test_LuteVisualHolsterAndRemoval()
        {
            var state = new DWDN_LuteVisualState();
            Assert.AreEqual(DWDN_LuteVisualPhase.Playing, state.Update(1), "Play immediately when first seen in instrument usage");
            Assert.AreEqual(DWDN_LuteVisualPhase.Unwielded, state.Update(null), "Holstering leaves playing immediately");
            Assert.AreEqual(DWDN_LuteVisualPhase.Playing, state.Update(1), "Re-wield immediately in play mode");
            Assert.AreEqual(DWDN_LuteVisualPhase.Unwielded, state.Update(null), "Death clears playing immediately");
            Assert.AreEqual(DWDN_LuteVisualPhase.Combat, state.Update(0), "A new lute in combat mode starts in hand");
        }

        private static void Test_LuteVisualDamageInterrupt()
        {
            var state = new DWDN_LuteVisualState();
            state.Update(1);
            state.Interrupt(1);
            state.Interrupt(1);
            Assert.AreEqual(DWDN_LuteVisualPhase.Interrupted, state.Phase, "Repeated damage keeps play interrupted");
            Assert.AreEqual(DWDN_LuteVisualPhase.Interrupted, state.Update(1),
                "A subsequent tick in play usage must not restart the action");
            Assert.AreEqual(DWDN_LuteVisualPhase.Playing, state.Update(1, playbackActive: true),
                "A fresh playback session raises the lute without changing usages");

            state.Interrupt(1);
            Assert.AreEqual(DWDN_LuteVisualPhase.Combat, state.Update(0), "X still releases the interruption");
            state.Interrupt(0);
            Assert.AreEqual(DWDN_LuteVisualPhase.Combat, state.Phase, "Damage in combat keeps the combat phase");
            Assert.AreEqual(DWDN_LuteVisualPhase.Playing, state.Update(1),
                "The next X immediately enables play");
        }

        private static void Test_DamageStopsMusicAndLutePose(string modRootDir)
        {
            string source = File.ReadAllText(Path.Combine(modRootDir, "ModuleData", "scripts", "DWDN_Script",
                "Common", "Behaviors", "DWDN_MinstrelBehavior.cs"));
            Assert.IsTrue(Regex.IsMatch(source, @"if \(damagedHp > 0f\)\s+InterruptPlaybackForDamage\(affectedAgent\);"),
                "Scored damage reaches the shared playback stop");
            Assert.IsTrue(Regex.IsMatch(source, @"if \(newHealth < oldHealth\)\s+InterruptPlaybackForDamage\(agent\);"),
                "A health loss without a scoring attacker also reaches the shared playback stop");
            Assert.IsTrue(source.Contains("broadcastToSyncedPeers: GameNetwork.IsServer, damagedAgent: agent", StringComparison.Ordinal) &&
                source.Contains("SendTrackToPeer(owner, msg);", StringComparison.Ordinal),
                "The authority stops the session and notifies the performer as well as listeners");
            Assert.IsTrue(Regex.IsMatch(source, @"StopClientAgentAudio\(agentIndex\);\s+InterruptClientLute\(agent\);"),
                "The client drops 3D audio and interrupts the lute pose together");
            Assert.IsTrue(source.Contains("InterruptClientPlayback(msg.AgentIndex, FindAgentByIndex(msg.AgentIndex))", StringComparison.Ordinal),
                "A server damage stop also lowers a remote lute when health is not replicated");
        }

        private static void Test_LuteControllerSwapsVisualOnly(string modRootDir)
        {
            string source = File.ReadAllText(Path.Combine(modRootDir, "ModuleData", "scripts", "DWDN_Script",
                "Client", "Behaviors", "DWDN_LuteVisualController.cs"));
            Assert.IsTrue(source.Contains("GetRealBoneIndex(HumanBone.ItemL)", StringComparison.Ordinal) &&
                source.Contains("AddPrefabComponentToBone(OudPrefab, bone)", StringComparison.Ordinal) &&
                source.Contains("RemoveFromSkeleton(_skeleton, _itemBone, _oud)", StringComparison.Ordinal),
                "The substitute follows ItemL and is removed when the pose clears");
            Assert.IsTrue(source.Contains("metaMesh.GetMeshAtIndex(j)", StringComparison.Ordinal) &&
                source.Contains("mesh.SetVisibilityMask((VisibilityMaskFlags)0)", StringComparison.Ordinal) &&
                source.Contains("original.Mesh.SetVisibilityMask(original.Mask)", StringComparison.Ordinal),
                "Suppress and restore the individual render meshes using their original masks");
            Assert.IsFalse(source.Contains("SetVisibilityExcludeParents", StringComparison.Ordinal) ||
                source.Contains("SetWieldedItemIndex", StringComparison.Ordinal),
                "Keep equipment native and change only the render meshes");
            Assert.IsTrue(source.Contains("SetActionChannel(Channel, in OudPlay", StringComparison.Ordinal) &&
                source.Contains("SetActionChannel(Channel, in none", StringComparison.Ordinal),
                "The controller must start and clear the playing channel");
        }

        private static void Test_LuteItemLGripMatchesPlayingPose(string modRootDir)
        {
            var weaponsXml = XDocument.Load(Path.Combine(modRootDir, "ModuleData", "mpitems", "dwdn_weapon.xml"));
            XElement item = weaponsXml.Descendants("Item").Single(e => (string?)e.Attribute("id") == "dwdn_minstrel_lute");
            XElement combat = item.Descendants("Weapon").First();
            XElement playing = item.Descendants("Weapon").ElementAt(1);
            Assert.AreEqual("musical_instrument_oud", (string?)item.Attribute("mesh"), "The held item uses the oud mesh");
            Assert.AreEqual(new Vector3(0.07f, 0f, 0.08f), ReadVector(combat, "position"), "Combat offset");
            Assert.AreEqual(new Vector3(0f, -90f, 0f), ReadVector(combat, "rotation"), "Combat rotation");
            Assert.AreEqual("Mace", (string?)playing.Attribute("weapon_class"), "Usage 1 stays re-equipable");
            Assert.AreEqual("true", (string?)playing.Element("WeaponFlags")?.Attribute("MeleeWeapon"), "Usage 1 keeps the native melee handling");

            string source = File.ReadAllText(Path.Combine(modRootDir, "ModuleData", "scripts", "DWDN_Script",
                "Client", "Behaviors", "DWDN_LuteVisualController.cs"));
            var initializer = Regex.Match(source, @"ItemLGrip = new MatrixFrame\([\s\S]+?;");
            const string number = @"(-?\d+(?:\.\d+)?)f";
            var vectors = Regex.Matches(initializer.Value, $@"new Vec3\({number}, {number}, {number}\)");
            Assert.AreEqual(4, vectors.Count, "Read the ItemL basis and origin from the controller");
            Vector3 GripVector(int index) => new Vector3(
                float.Parse(vectors[index].Groups[1].Value, CultureInfo.InvariantCulture),
                float.Parse(vectors[index].Groups[2].Value, CultureInfo.InvariantCulture),
                float.Parse(vectors[index].Groups[3].Value, CultureInfo.InvariantCulture));
            var side = GripVector(0);
            var forward = GripVector(1);
            var up = GripVector(2);
            var origin = GripVector(3);
            Assert.IsTrue(Vector3.Distance(Vector3.Cross(side, forward), up) < .0001f &&
                Math.Abs(side.LengthSquared() - 1f) < .0001f && Math.Abs(forward.LengthSquared() - 1f) < .0001f,
                "The ItemL grip preserves the handedness and scale of the oud");
            var grip = new Matrix4x4(side.X, side.Y, side.Z, 0, forward.X, forward.Y, forward.Z, 0,
                up.X, up.Y, up.Z, 0, origin.X, origin.Y, origin.Z, 1);

            // Native ItemL and ItemR samples at 25% of act_play_oud_stand.
            var itemL = new Matrix4x4(
                0.5324507f, -0.7075703f, 0.4645865f, 0,
                0.6341833f, 0.6969863f, 0.3346964f, 0,
                -0.5606316f, 0.1164237f, 0.8198401f, 0,
                -0.3651960f, 0.3402181f, 1.2081340f, 1);
            var itemR = new Vector3(0.1067407f, 0.3931103f, 1.1729390f);
            Matrix4x4 actual = grip * itemL;
            var chestForward = new Vector3(0.04175056f, 0.996904f, 0.06662899f);
            var previousOrigin = new Vector3(.08376401f, -.00588890f, -.05786978f);
            var expectedShift = -.02f * Vector3.Normalize(new Vector3(chestForward.X, chestForward.Y, 0f));
            var actualShift = Vector3.TransformNormal(origin - previousOrigin, itemL);
            Assert.IsTrue(Vector3.Distance(expectedShift, actualShift) < .00001f,
                "The oud moves 2 cm toward the chest without changing its height in the sampled pose");
            var chestLeft = new Vector3(-0.9991131f, 0.04202193f, -0.00267601f);
            Assert.IsTrue(Vector3.Dot(Vector3.TransformNormal(-Vector3.UnitX, actual), chestLeft) > 0.98f,
                "The neck points left relative to the chest");
            Assert.IsTrue(Vector3.Dot(Vector3.TransformNormal(Vector3.UnitZ, actual), chestForward) > 0.98f,
                "The soundboard faces forward from the chest");
            Assert.IsTrue(Matrix4x4.Invert(actual, out var agentToMesh), "The oud grip must be invertible");

            Vector3 leftFinger = Vector3.Transform(itemL.Translation, agentToMesh);
            Vector3 rightFinger = Vector3.Transform(itemR, agentToMesh);
            Assert.IsTrue(Vector3.Distance(leftFinger, new Vector3(-.06552f, .00017f, .09584f)) < .002f,
                $"The left hand reaches the mesh neck, at {leftFinger}");
            Assert.IsTrue(Vector3.Distance(rightFinger, new Vector3(.40981f, -.02483f, .10984f)) < .002f,
                $"The right hand reaches the mesh soundboard, at {rightFinger}");
            var spineOrigin = new Vector3(-.02001964f, .06611651f, 1.005872f);
            var rearOfBody = Vector3.Transform(new Vector3(.38f, 0f, -.09f), actual);
            Assert.IsTrue(Vector3.Dot(rearOfBody - spineOrigin, chestForward) > .13f,
                "The back of the oud bowl stays forward of the chest at this pose");
        }

        private static Vector3 ReadVector(XElement element, string attribute)
        {
            float[] parts = ((string)element.Attribute(attribute)!).Split(',')
                .Select(part => float.Parse(part, CultureInfo.InvariantCulture)).ToArray();
            Assert.AreEqual(3, parts.Length, $"Weapon {attribute} must have three components");
            return new Vector3(parts[0], parts[1], parts[2]);
        }

        private static void Test_HornItemLGripMatchesPlayingPose()
        {
            static Vector3 Vec((float X, float Y, float Z) v) => new Vector3(v.X, v.Y, v.Z);

            var origin = Vec(DWDN_HornGrip.Origin);
            var side = Vec(DWDN_HornGrip.Side);
            var forward = Vec(DWDN_HornGrip.Forward);
            var up = Vec(DWDN_HornGrip.Up);
            Vector3 ToItemL(Vector3 p) => origin + p.X * side + p.Y * forward + p.Z * up;

            Assert.IsTrue(Vector3.Distance(Vector3.Cross(side, forward), up) < .0001f &&
                Math.Abs(side.LengthSquared() - 1f) < .0001f && Math.Abs(forward.LengthSquared() - 1f) < .0001f,
                "The horn frame preserves the mesh's orientation and scale");

            // Endpoints and grip cross-section from the Native drinking_horn mesh.
            Vector3 tip = ToItemL(new Vector3(.150838f, -.100456f, .000850f));
            Vector3 bell = ToItemL(new Vector3(-.117f, -.057f, .050f));
            // Project the whole mesh onto a separating plane in ItemL space.
            // Native drinking_horn vertices project to at least -0.051444 m
            // along this mesh-space direction and lie within 0.26 m of the mesh origin.
            var clearanceAxis = new Vector3(-.75090912f, -.35618210f, .55612033f);
            var meshAxis = new Vector3(Vector3.Dot(side, clearanceAxis),
                Vector3.Dot(forward, clearanceAxis), Vector3.Dot(up, clearanceAxis));
            var calibratedMeshAxis = new Vector3(-.09219116f, .35586335f, .9299818f);
            float hornNearEdge = Vector3.Dot(origin, clearanceAxis) - .051444f
                - .26f * Vector3.Distance(meshAxis, calibratedMeshAxis);

            // Native heads, ItemL frames, elbows and wrists at 10%, 50%, and 95% of the clip.
            var samples = new[]
            {
                (Head: Frame(new(.12593f, -.03690f, 1.55944f), new(.06074f, .07328f, .99546f),
                            new(-.07274f, .99498f, -.06880f), new(-.99550f, -.06823f, .06577f)),
                 ItemL: Frame(new(.11980f, .20570f, 1.58023f), new(.44592f, -.16719f, -.87932f),
                            new(.88027f, .25982f, .39701f), new(.16209f, -.95107f, .26303f)),
                 Elbow: new Vector3(-.1094939f, .2218774f, 1.322052f), Wrist: new Vector3(.06321964f, .1949521f, 1.524732f)),
                (Head: Frame(new(.01921f, -.08462f, 1.56084f), new(.19373f, -.03716f, .98035f),
                            new(.41689f, .90769f, -.04797f), new(-.88807f, .41799f, .19134f)),
                 ItemL: Frame(new(.13489f, .12774f, 1.58337f), new(.21019f, -.29635f, -.93166f),
                            new(.93195f, -.22726f, .28254f), new(-.29546f, -.92765f, .22841f)),
                 Elbow: new Vector3(-.06772014f, .263222f, 1.339384f), Wrist: new Vector3(.07467148f, .1497458f, 1.535553f)),
                (Head: Frame(new(.15435f, -.06651f, 1.56373f), new(.19518f, -.09677f, .97598f),
                            new(-.42307f, .88947f, .17280f), new(-.88483f, -.44663f, .13267f)),
                 ItemL: Frame(new(.06749f, .14820f, 1.63801f), new(.32362f, .17427f, -.93000f),
                            new(.78812f, .49425f, .36686f), new(.52359f, -.85167f, .02260f)),
                 Elbow: new Vector3(-.150314f, .1491586f, 1.373372f), Wrist: new Vector3(.009792447f, .1272789f, 1.586729f))
            };

            foreach (var sample in samples)
            {
                Matrix4x4.Invert(sample.Head, out var fromHead);
                var toHead = sample.ItemL * fromHead;
                var mouthpiece = Vector3.Transform(tip, toHead);
                var bellInHead = Vector3.Transform(bell, toHead);
                var bellOffset = bellInHead - mouthpiece;
                Assert.IsTrue(Vector3.Distance(mouthpiece, new Vector3(.055f, .140f, 0f)) < .008f,
                    "The mouthpiece stays at the visor target in Head coordinates");
                float wristForward = Vector3.Transform(sample.Wrist, fromHead).Y;
                Assert.IsTrue(bellOffset.Y > .175f && bellOffset.Z > .165f &&
                    bellInHead.Y > Math.Max(wristForward, toHead.Translation.Y) + .075f,
                    "The bell projects forward and left of the visor, ahead of the wrist and knuckles");

                Matrix4x4.Invert(sample.ItemL, out var fromAgent);
                float elbowEdge = Vector3.Dot(Vector3.Transform(sample.Elbow, fromAgent), clearanceAxis);
                float wristEdge = Vector3.Dot(Vector3.Transform(sample.Wrist, fromAgent), clearanceAxis);
                // ItemL is l_finger0, so its projection is zero.
                float armFarEdge = Math.Max(0f, Math.Max(elbowEdge, wristEdge));
                Assert.IsTrue(hornNearEdge - armFarEdge > .06f,
                    "The horn mesh clears the forearm and wrist-to-knuckle segments by at least 6 cm");
            }

            static Matrix4x4 Frame(Vector3 o, Vector3 s, Vector3 f, Vector3 u) =>
                new Matrix4x4(s.X, s.Y, s.Z, 0f, f.X, f.Y, f.Z, 0f, u.X, u.Y, u.Z, 0f, o.X, o.Y, o.Z, 1f);
        }

        private static void Test_HornItemRMasksAreRestored()
        {
            var original = new uint[] { 0x21, 0x80, 0 };
            var parts = (uint[])original.Clone();
            var masks = new DWDN_HornMeshMasks<int>(i => parts[i], (i, mask) => parts[i] = mask);
            masks.TrackEntity((UIntPtr)100);
            masks.Hide((UIntPtr)1, 0);
            masks.Hide((UIntPtr)2, 1);
            Assert.AreEqual(0u, parts[0], "Suppress the first ItemR mesh");
            Assert.AreEqual(0u, parts[1], "Suppress the second ItemR mesh");

            parts[0] = 0xff;
            masks.TrackEntity((UIntPtr)100);
            masks.Hide((UIntPtr)1, 0);
            Assert.AreEqual(0u, parts[0], "Suppress a mask reapplied by the engine");

            masks.TrackEntity((UIntPtr)200);
            Assert.IsTrue(parts.SequenceEqual(original), "Restore the outgoing entity's original masks");
            masks.Hide((UIntPtr)3, 0);
            masks.Hide((UIntPtr)4, 2);
            Assert.AreEqual(0u, parts[0], "Suppress the replacement entity");
            masks.Restore();
            Assert.IsTrue(parts.SequenceEqual(original), "Restore the replacement entity, including originally hidden meshes");

            parts[0] = 0;
            masks.Hide((UIntPtr)1, 0);
            parts[0] = 0x21;
            masks.Hide((UIntPtr)1, 0);
            masks.Restore();
            Assert.AreEqual(0x21u, parts[0], "Do not retain a transient zero from the wield animation as the restore mask");

            parts[0] = 0x20;
            masks.Hide((UIntPtr)1, 0);
            parts[0] = 0x21;
            masks.Hide((UIntPtr)1, 0);
            Assert.AreEqual(0u, parts[0], "Keep the game-held horn hidden during the render-pass transition");
            parts[0] = 0x20;
            masks.Hide((UIntPtr)1, 0);
            masks.Restore();
            Assert.AreEqual(0x21u, parts[0], "Restore the visible render pass after a shadow-only transition");
        }

        private static void Test_HornWeaponSwitchClearsAttachment(string modRootDir)
        {
            string scriptRoot = Path.Combine(modRootDir, "ModuleData", "scripts", "DWDN_Script");
            string behavior = File.ReadAllText(Path.Combine(scriptRoot, "Common", "Behaviors", "DWDN_MinstrelBehavior.cs"));
            string clientRoot = Path.Combine(scriptRoot, "Client", "Behaviors");
            string horn = File.ReadAllText(Path.Combine(clientRoot, "DWDN_HornVisualController.cs"));
            string cleanup = File.ReadAllText(Path.Combine(clientRoot, "DWDN_InstrumentVisualCleanup.cs"));
            Assert.IsTrue(Regex.IsMatch(behavior, @"if \(!TryGetWieldedProfile\(agent, slot, true, out var profile\) \|\|\s*profile.ItemId != DWDN_HornVisualController.ItemId\)\s*\{\s*RemoveClientHorn\(agent\);"),
                "Horn Usage 1 places a prop, a spear or Horn Usage 0 takes the cleanup branch, and Usage 1 can place it again");
            Assert.IsTrue(Regex.IsMatch(behavior, @"foreach \(Agent agent in _missingClientVisualAgents\)\s*\{\s*RemoveClientHorn\(agent\);"),
                "The cleanup also runs when the mounted rider disappears from the current agent list");
            int suppressProp = horn.IndexOf("ClearRenderMeshes(_horn)", StringComparison.Ordinal);
            int removeProp = horn.IndexOf("RemoveFromSkeleton(_skeleton, _bone, _horn)", StringComparison.Ordinal);
            int removeCurrent = horn.IndexOf("RemoveFromSkeleton(current,", StringComparison.Ordinal);
            int restoreHeld = horn.LastIndexOf("_heldMasks.Restore()", StringComparison.Ordinal);
            Assert.IsTrue(suppressProp >= 0 && suppressProp < removeProp && removeProp < removeCurrent && removeCurrent < restoreHeld,
                "Mask and detach the old prop from both possible skeletons before the game-held horn can reappear");
            Assert.IsTrue(cleanup.Contains("mesh.SetVisibilityMask((VisibilityMaskFlags)0)", StringComparison.Ordinal) &&
                cleanup.Contains("metaMesh.ClearMeshes();", StringComparison.Ordinal),
                "The replacement prop has no drawable meshes even if the native renderer still references that component");
            Assert.IsTrue(horn.Contains("!EnsureRenderMeshes(_horn)", StringComparison.Ordinal) &&
                horn.Contains("mask | VisibilityMaskFlags.DefaultDynamic", StringComparison.Ordinal) &&
                !horn.Contains("!HideEntityMeshes(weapon)", StringComparison.Ordinal),
                "Only a renderable prop replaces the native horn, and temporary native mesh loss does not remove that prop");
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
            => TestRunner.RunTest(suite, testName, testAction);
    }
}
#nullable disable
