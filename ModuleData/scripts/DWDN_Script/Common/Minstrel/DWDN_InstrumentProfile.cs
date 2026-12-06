using System;
using System.Collections.Generic;

namespace DWDN_Script.Common.Minstrel
{
    public sealed class DWDN_InstrumentProfile
    {
        public string ItemId { get; }
        public string DisplayName { get; }
        public string SoundPrefix { get; }
        public byte MinMidiNote { get; }
        public byte MaxMidiNote { get; }
        public int MaxPolyphonyPerTick { get; }
        public bool IsMonophonic { get; }
        public string SoundCategory { get; }
        public float HearRadiusMeters { get; }
        public float ExitRadiusMeters { get; }
        public float KingHearRadiusMeters { get; }
        public float KingExitRadiusMeters { get; }
        public string MidiSubfolder { get; }
        public bool SupportsVelocityLayers { get; }
        public byte VelocityLoudThreshold { get; }
        public bool UsesCompactHornMenu { get; }

        internal DWDN_InstrumentProfile(
            string itemId,
            string displayName,
            string soundPrefix,
            byte minMidiNote,
            byte maxMidiNote,
            int maxPolyphonyPerTick,
            bool isMonophonic,
            string soundCategory,
            float hearRadiusMeters,
            float exitRadiusMeters,
            float kingHearRadiusMeters,
            float kingExitRadiusMeters,
            string midiSubfolder,
            bool supportsVelocityLayers,
            byte velocityLoudThreshold,
            bool usesCompactHornMenu)
        {
            ItemId = itemId;
            DisplayName = displayName;
            SoundPrefix = soundPrefix;
            MinMidiNote = minMidiNote;
            MaxMidiNote = maxMidiNote;
            MaxPolyphonyPerTick = maxPolyphonyPerTick;
            IsMonophonic = isMonophonic;
            SoundCategory = soundCategory;
            HearRadiusMeters = hearRadiusMeters;
            ExitRadiusMeters = exitRadiusMeters;
            KingHearRadiusMeters = kingHearRadiusMeters;
            KingExitRadiusMeters = kingExitRadiusMeters;
            MidiSubfolder = midiSubfolder;
            SupportsVelocityLayers = supportsVelocityLayers;
            VelocityLoudThreshold = velocityLoudThreshold;
            UsesCompactHornMenu = usesCompactHornMenu;
        }

        public (float HearRadiusMeters, float ExitRadiusMeters) GetEffectiveHearRadius(string classId)
        {
            return classId != null && classId.IndexOf("ALberic_Devald", StringComparison.Ordinal) >= 0
                ? (KingHearRadiusMeters, KingExitRadiusMeters)
                : (HearRadiusMeters, ExitRadiusMeters);
        }

        public byte FoldNoteToRange(byte midiNote)
        {
            int note = midiNote;
            while (note < MinMidiNote)
                note += 12;
            while (note > MaxMidiNote)
                note -= 12;
            return (byte)note;
        }
    }

    public static class DWDN_InstrumentProfiles
    {
        private static readonly DWDN_InstrumentProfile Lute = new DWDN_InstrumentProfile(
            itemId: "dwdn_minstrel_lute",
            displayName: "Lute",
            soundPrefix: "dwdn/lute",
            minMidiNote: 48,
            maxMidiNote: 84,
            maxPolyphonyPerTick: 8,
            isMonophonic: false,
            soundCategory: "mission_foley",
            hearRadiusMeters: 35f,
            exitRadiusMeters: 42f,
            kingHearRadiusMeters: 35f,
            kingExitRadiusMeters: 42f,
            midiSubfolder: "lute",
            supportsVelocityLayers: true,
            velocityLoudThreshold: 75,
            usesCompactHornMenu: false);

        private static readonly DWDN_InstrumentProfile WarHorn = new DWDN_InstrumentProfile(
            itemId: "dwdn_war_horn",
            displayName: "War Horn",
            soundPrefix: "dwdn/horn",
            minMidiNote: 43,
            maxMidiNote: 67,
            maxPolyphonyPerTick: 1,
            isMonophonic: true,
            soundCategory: "mission_combat",
            hearRadiusMeters: 70f,
            exitRadiusMeters: 80f,
            kingHearRadiusMeters: 95f,
            kingExitRadiusMeters: 105f,
            midiSubfolder: "horn",
            supportsVelocityLayers: false,
            velocityLoudThreshold: 0,
            usesCompactHornMenu: true);

        private static readonly Dictionary<string, DWDN_InstrumentProfile> ByItemId =
            new Dictionary<string, DWDN_InstrumentProfile>(StringComparer.Ordinal)
            {
                { Lute.ItemId, Lute },
                { WarHorn.ItemId, WarHorn }
            };

        internal static IEnumerable<DWDN_InstrumentProfile> All => ByItemId.Values;

        public static bool TryGetByItemId(string itemId, out DWDN_InstrumentProfile profile)
        {
            if (itemId != null && ByItemId.TryGetValue(itemId, out var found))
            {
                profile = found;
                return true;
            }

            profile = null;
            return false;
        }

        public static bool IsSupportedInstrument(string itemId) => TryGetByItemId(itemId, out _);
    }
}
