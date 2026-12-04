#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Xml.Linq;
using DWDN_Script.Common.Minstrel;
using DwdnTools.Common;

namespace DWDN_MechanicsTester.Suites
{
    public static class MinstrelAudioTestSuite
    {
        public static TestSuiteResult Run(string modRootDir)
        {
            var suite = new TestSuiteResult
            {
                SuiteName = "Minstrel MIDI, Sound Bank & Lute Clips",
                Description = "Validates bundled lute/horn MIDI parsing, ASCII track filenames, corrupted MTrkMTrk rejection, native 3D OGG sound bank, and lute animation clips."
            };
            var sw = Stopwatch.StartNew();

            RunTest(suite, "Test_Lute_And_Horn_Playlists_Parse_Cleanly", () =>
            {
                Assert.IsTrue(Directory.Exists(modRootDir), $"Module root not found: {modRootDir}");

                var playlist = DWDN_MinstrelPlaylist.LoadFromModuleRoot(modRootDir);
                Assert.IsTrue(DWDN_InstrumentProfiles.TryGetByItemId("dwdn_minstrel_lute", out var lute), "Lute profile missing");
                Assert.IsTrue(DWDN_InstrumentProfiles.TryGetByItemId("dwdn_war_horn", out var horn), "Horn profile missing");

                var luteTracks = playlist.GetTracks(lute);
                string luteFolder = Path.Combine(modRootDir, "ModuleData", "Audio", "midi", "lute");
                string[] luteFiles = Directory.GetFiles(luteFolder, "*.mid");
                Assert.AreEqual(luteFiles.Length, luteTracks.Count, "Every bundled lute MIDI must load");
                Assert.IsTrue(luteTracks.Count > 0, "Bundled lute playlist must not be empty");

                foreach (string file in luteFiles)
                {
                    string fileName = Path.GetFileName(file);
                    foreach (char c in fileName)
                    {
                        Assert.IsTrue(c < 128, $"MIDI filename must be ASCII-safe for cross-platform zip packaging: '{fileName}'");
                    }
                }

                foreach (var track in luteTracks)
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

                var hornTracks = playlist.GetTracks(horn);
                string hornFolder = Path.Combine(modRootDir, "ModuleData", "Audio", "midi", "horn");
                Assert.AreEqual(Directory.GetFiles(hornFolder, "*.mid").Length, hornTracks.Count, "Every bundled horn MIDI must load");
                Assert.IsTrue(hornTracks.Count > 0, "Bundled horn playlist must not be empty");
            });

            RunTest(suite, "Test_Native_SoundBank_And_LuteClips_Present", () =>
            {
                string moduleSoundsPath = Path.Combine(modRootDir, "ModuleData", "module_sounds.xml");
                Assert.IsTrue(File.Exists(moduleSoundsPath), $"Missing module_sounds.xml: {moduleSoundsPath}");

                var doc = XDocument.Load(moduleSoundsPath);
                int verifiedSamples = 0;
                foreach (var sound in doc.Descendants("module_sound"))
                {
                    string? pathAttr = sound.Attribute("path")?.Value;
                    if (string.IsNullOrWhiteSpace(pathAttr)) continue;

                    string fullSamplePath = Path.Combine(modRootDir, "ModuleSounds", pathAttr.Replace('/', Path.DirectorySeparatorChar));
                    Assert.IsTrue(File.Exists(fullSamplePath), $"Missing sound bank file referenced by module_sounds.xml: {pathAttr}");
                    verifiedSamples++;
                }
                Assert.IsTrue(verifiedSamples >= 90, $"Expected full lute+horn sound bank (>= 90 samples), found {verifiedSamples}");

                string luteClipsPath = Path.Combine(modRootDir, "AssetPackages", "dwdn_lute_clips.tpac");
                Assert.IsTrue(File.Exists(luteClipsPath), $"Missing lute animation package: {luteClipsPath}");
                Assert.IsTrue(new FileInfo(luteClipsPath).Length > 1024, "dwdn_lute_clips.tpac appears unexpectedly small");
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

                // 2. Invalid MThd magic, Format 2, and truncated VLQ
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

            sw.Stop();
            suite.DurationMs = sw.Elapsed.TotalMilliseconds;
            return suite;
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
            => TestRunner.RunTest(suite, testName, testAction);
    }
}
#nullable disable
