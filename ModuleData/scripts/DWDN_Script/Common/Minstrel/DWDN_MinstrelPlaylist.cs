using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DWDN_Script.Common.Minstrel
{
    public sealed class DWDN_MinstrelTrackInfo
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string FilePath { get; internal set; }
        public string ProfileItemId { get; internal set; }
        public double DurationSeconds => ParsedTrack.DurationSeconds;
        public DWDN_MidiSong ParsedTrack { get; internal set; }
    }

    public sealed class DWDN_MinstrelPlaylist
    {
        private static readonly Dictionary<string, string> LuteTitles =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["gadyavskie_volki"] = "ПрушковецЪ — Гадявские волки",
                ["daevdenskiy_pohodnyy_marsh"] = "ПрушковецЪ — Даэвденский походный марш",
                ["de_born"] = "ПрушковецЪ — Де Борн",
                ["za_vseotca"] = "ПрушковецЪ — За Всеотца",
                ["kodeks_velmozhi"] = "ПрушковецЪ — Кодекс Вельможи",
                ["nashi_idut_na_dvorustu"] = "ПрушковецЪ — Наши идут на Дворусту",
                ["pehota_zapevay"] = "ПрушковецЪ — Пехота, запевай",
                ["pusti_menya_desyatnik"] = "ПрушковецЪ — Пусти меня, десятник! (Обороне Тарвика посвящается)",
                ["slepoe_zlo"] = "ПрушковецЪ — Слепое зло",
                ["noch_iz_ryndy"] = "ПрушковецЪ — Филин Арсатайс — Ночь из Рынды",
                ["greensleeves"] = "Greensleeves",
            };

        private readonly Dictionary<string, IReadOnlyList<DWDN_MinstrelTrackInfo>> _tracks =
            new Dictionary<string, IReadOnlyList<DWDN_MinstrelTrackInfo>>(StringComparer.Ordinal);

        public IReadOnlyList<DWDN_MinstrelTrackInfo> GetTracks(DWDN_InstrumentProfile profile)
        {
            return profile != null && _tracks.TryGetValue(profile.ItemId, out var tracks)
                ? tracks
                : Array.Empty<DWDN_MinstrelTrackInfo>();
        }

        public DWDN_MinstrelTrackInfo FindTrack(DWDN_InstrumentProfile profile, int index, string id)
        {
            var tracks = GetTracks(profile);
            if (string.IsNullOrEmpty(id))
                return index >= 0 && index < tracks.Count ? tracks[index] : null;

            foreach (var track in tracks)
                if (string.Equals(track.Id, id, StringComparison.Ordinal))
                    return track;
            return null;
        }

        public static DWDN_MinstrelPlaylist LoadFromModuleRoot(string moduleRoot)
        {
            var playlist = new DWDN_MinstrelPlaylist();
            foreach (var profile in DWDN_InstrumentProfiles.All)
            {
                string directory = Path.Combine(moduleRoot, "ModuleData", "Audio", "midi", profile.MidiSubfolder);
                if (!Directory.Exists(directory))
                    continue;

                var tracks = new List<DWDN_MinstrelTrackInfo>();
                string[] files = Directory.GetFiles(directory, "*.mid");
                Array.Sort(files, StringComparer.Ordinal);
                foreach (string file in files)
                {
                    var parsed = DWDN_MidiParser.TryParseFile(file);
                    if (!parsed.Success || parsed.Song.DurationSeconds <= 0)
                        continue;

                    string id = Path.GetFileNameWithoutExtension(file);
                    int separator = id.IndexOf('_');
                    string name = separator > 0 && int.TryParse(id.Substring(0, separator), out _)
                        ? id.Substring(separator + 1)
                        : id;
                    tracks.Add(new DWDN_MinstrelTrackInfo
                    {
                        Id = id,
                        Title = profile.MidiSubfolder == "lute" && LuteTitles.TryGetValue(id, out var title)
                            ? title
                            : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Replace('_', ' ')),
                        FilePath = file,
                        ProfileItemId = profile.ItemId,
                        ParsedTrack = parsed.Song
                    });
                }
                playlist._tracks.Add(profile.ItemId, tracks.AsReadOnly());
            }
            return playlist;
        }
    }
}
