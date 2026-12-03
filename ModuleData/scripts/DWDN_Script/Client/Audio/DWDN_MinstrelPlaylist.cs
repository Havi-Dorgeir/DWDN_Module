#if !SERVER
using System;
using DWDN_Script.Common.Minstrel;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;

namespace DWDN_Script.Client.Audio
{
    public sealed class DWDN_MinstrelTrackInfo
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string RelativeFile { get; internal set; }
        public string FullPath { get; internal set; }
        public int Program { get; internal set; }
        public bool OverrideProgram { get; internal set; }
        public float Volume { get; internal set; }
        public bool Loop { get; internal set; }
        public DWDN_MidiSong Song { get; internal set; }
    }

    /// <summary>
    /// Loads ModuleData/minstrel_playlist.xml, resolves the bundled or external SoundFont,
    /// and parses all starter MIDI tracks via DWDN_MidiParser.
    /// </summary>
    public sealed class DWDN_MinstrelPlaylist
    {
        public const int DefaultLuteProgram = 24; // GM Acoustic Guitar (Nylon) — closest warm lute timbre

        private readonly List<DWDN_MinstrelTrackInfo> _tracks = new List<DWDN_MinstrelTrackInfo>();
        private readonly Dictionary<string, DWDN_MinstrelTrackInfo> _tracksById =
            new Dictionary<string, DWDN_MinstrelTrackInfo>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<DWDN_MinstrelTrackInfo> Tracks
        {
            get { return _tracks; }
        }

        public int DefaultProgram { get; private set; }
        public string ResolvedSoundFontPath { get; private set; }
        public string LoadError { get; private set; }

        public DWDN_MinstrelPlaylist()
        {
            DefaultProgram = DefaultLuteProgram;
            ResolvedSoundFontPath = string.Empty;
            LoadError = string.Empty;
        }

        public DWDN_MinstrelTrackInfo GetTrackOrDefault(string trackId)
        {
            if (!string.IsNullOrEmpty(trackId) && _tracksById.TryGetValue(trackId, out DWDN_MinstrelTrackInfo track))
            {
                return track;
            }
            return _tracks.Count > 0 ? _tracks[0] : null;
        }

        public static DWDN_MinstrelPlaylist LoadFromModuleRoot(string moduleRoot)
        {
            var playlist = new DWDN_MinstrelPlaylist();
            if (string.IsNullOrEmpty(moduleRoot))
            {
                playlist.LoadError = "Module root path is empty.";
                return playlist;
            }

            string moduleDataDir = Path.Combine(moduleRoot, "ModuleData");
            string manifestPath = Path.Combine(moduleDataDir, "minstrel_playlist.xml");
            if (!File.Exists(manifestPath))
            {
                playlist.LoadError = string.Format("Playlist manifest not found: '{0}'.", manifestPath);
                return playlist;
            }

            try
            {
                var doc = new XmlDocument();
                doc.Load(manifestPath);

                XmlElement root = doc.DocumentElement;
                if (root == null || !string.Equals(root.Name, "MinstrelPlaylist", StringComparison.OrdinalIgnoreCase))
                {
                    playlist.LoadError = "Invalid minstrel_playlist.xml root element.";
                    return playlist;
                }

                playlist.DefaultProgram = ParseIntAttr(root, "default_program", DefaultLuteProgram, 0, 127);

                string overrideSfRel = root.GetAttribute("override_soundfont");
                string primarySfRel = root.GetAttribute("soundfont");
                playlist.ResolvedSoundFontPath = ResolveSoundFontPath(moduleDataDir, overrideSfRel, primarySfRel);

                string audioBaseDir = Path.Combine(moduleDataDir, "Audio");
                XmlNodeList trackNodes = root.SelectNodes("Tracks/Track");
                if (trackNodes != null)
                {
                    for (int i = 0; i < trackNodes.Count; i++)
                    {
                        var el = trackNodes[i] as XmlElement;
                        if (el == null) continue;

                        string id = (el.GetAttribute("id") ?? string.Empty).Trim();
                        string fileRel = (el.GetAttribute("file") ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(fileRel))
                        {
                            continue;
                        }

                        string title = el.GetAttribute("title");
                        if (string.IsNullOrEmpty(title)) title = id;

                        string normalizedRel = fileRel.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                        string fullMidiPath = Path.Combine(audioBaseDir, normalizedRel);

                        DWDN_MidiParseResult parsed = DWDN_MidiParser.TryParseFile(fullMidiPath);
                        if (!parsed.Success)
                        {
                            playlist.LoadError = string.Format(
                                "Failed to parse track '{0}' ('{1}'): {2}",
                                id, fullMidiPath, parsed.ErrorMessage);
                            continue;
                        }

                        var info = new DWDN_MinstrelTrackInfo
                        {
                            Id = id,
                            Title = title,
                            RelativeFile = fileRel,
                            FullPath = fullMidiPath,
                            Program = ParseIntAttr(el, "program", playlist.DefaultProgram, 0, 127),
                            OverrideProgram = ParseBoolAttr(el, "override_program", true),
                            Volume = ParseFloatAttr(el, "volume", 1.0f, 0.05f, 1.5f),
                            Loop = ParseBoolAttr(el, "loop", true),
                            Song = parsed.Song
                        };

                        playlist._tracks.Add(info);
                        playlist._tracksById[id] = info;
                    }
                }
            }
            catch (Exception ex)
            {
                playlist.LoadError = string.Format("Failed to load '{0}': {1}", manifestPath, ex.Message);
            }

            return playlist;
        }

        private static string ResolveSoundFontPath(string moduleDataDir, string overrideRel, string primaryRel)
        {
            string[] candidates = new[]
            {
                NormalizeModuleDataRelative(moduleDataDir, overrideRel),
                Path.Combine(moduleDataDir, "Audio", "SoundFonts", "FluidR3_GM.sf2"),
                NormalizeModuleDataRelative(moduleDataDir, primaryRel),
                Path.Combine(moduleDataDir, "Audio", "SoundFonts", "DWDN_Minstrel.sf2")
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                string candidate = candidates[i];
                if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return NormalizeModuleDataRelative(moduleDataDir, primaryRel);
        }

        private static string NormalizeModuleDataRelative(string moduleDataDir, string rel)
        {
            if (string.IsNullOrEmpty(rel)) return string.Empty;
            string cleaned = rel.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            return Path.Combine(moduleDataDir, cleaned);
        }

        private static int ParseIntAttr(XmlElement el, string name, int fallback, int min, int max)
        {
            string raw = el.GetAttribute(name);
            int val;
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                return fallback;
            }
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        private static float ParseFloatAttr(XmlElement el, string name, float fallback, float min, float max)
        {
            string raw = el.GetAttribute(name);
            float val;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out val))
            {
                return fallback;
            }
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        private static bool ParseBoolAttr(XmlElement el, string name, bool fallback)
        {
            string raw = el.GetAttribute(name);
            bool val;
            if (!bool.TryParse(raw, out val))
            {
                return fallback;
            }
            return val;
        }
    }
}
#endif
