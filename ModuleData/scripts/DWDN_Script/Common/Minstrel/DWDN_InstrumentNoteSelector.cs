using System.Collections.Generic;
using System.Globalization;

namespace DWDN_Script.Common.Minstrel
{
    public readonly struct DWDN_SelectedNote
    {
        public byte Note { get; }
        public byte Velocity { get; }
        public bool IsLoud { get; }

        internal DWDN_SelectedNote(DWDN_InstrumentProfile profile, DWDN_MinstrelNoteEvent note)
        {
            Note = profile.FoldNoteToRange(note.Note);
            Velocity = note.Velocity;
            IsLoud = !profile.SupportsVelocityLayers || Velocity >= profile.VelocityLoudThreshold;
        }
    }

    public static class DWDN_InstrumentNoteSelector
    {
        public static void SelectNotesForTick(
            DWDN_InstrumentProfile profile,
            IReadOnlyList<DWDN_MinstrelNoteEvent> rawNoteOns,
            List<DWDN_SelectedNote> output)
        {
            output.Clear();
            int limit = profile.IsMonophonic ? 1 : profile.MaxPolyphonyPerTick;
            if (limit <= 0)
                return;

            int lowest = -1;
            int highest = -1;
            int count = 0;
            DWDN_SelectedNote bass = default;
            DWDN_SelectedNote melody = default;
            for (int i = 0; i < rawNoteOns.Count; i++)
            {
                var raw = rawNoteOns[i];
                if (raw.Velocity == 0)
                    continue;

                var note = new DWDN_SelectedNote(profile, raw);
                if (count++ < limit)
                    output.Add(note);

                if (lowest < 0 || note.Note < bass.Note ||
                    (note.Note == bass.Note && note.Velocity > bass.Velocity))
                {
                    lowest = i;
                    bass = note;
                }

                if (highest < 0 || note.Note > melody.Note ||
                    (note.Note == melody.Note && note.Velocity > melody.Velocity))
                {
                    highest = i;
                    melody = note;
                }
            }

            if (count <= limit)
                return;

            output.Clear();
            if (limit == 1)
            {
                output.Add(melody);
                return;
            }

            output.Add(bass);
            if (highest != lowest)
                output.Add(melody);

            int reserved = output.Count;
            for (int i = 0; i < rawNoteOns.Count; i++)
            {
                var raw = rawNoteOns[i];
                if (raw.Velocity == 0 || i == lowest || i == highest)
                    continue;

                int insertAt = reserved;
                while (insertAt < output.Count && output[insertAt].Velocity >= raw.Velocity)
                    insertAt++;

                if (insertAt == limit)
                    continue;

                if (output.Count == limit)
                    output.RemoveAt(limit - 1);
                output.Insert(insertAt, new DWDN_SelectedNote(profile, raw));
            }
        }

        public static string ResolveSoundEventName(DWDN_InstrumentProfile profile, byte foldedNote, bool isLoud)
        {
            string suffix = profile.SupportsVelocityLayers ? (isLoud ? "_loud" : "_soft") : "";
            return profile.SoundPrefix + "/note_" + foldedNote.ToString(CultureInfo.InvariantCulture) + suffix;
        }
    }
}
