#if !SERVER
using System;
using System.Collections.Generic;

namespace DWDN_Script.Client.Audio
{
    public enum DWDN_MinstrelPianoKey
    {
        // Lower octave (C..B)
        Z = 0,
        S = 1,
        X = 2,
        D = 3,
        C = 4,
        V = 5,
        G = 6,
        B = 7,
        H = 8,
        N = 9,
        J = 10,
        M = 11,

        // Upper octave (C..C+2)
        Q = 12,
        D2 = 13,
        W = 14,
        D3 = 15,
        E = 16,
        R = 17,
        D5 = 18,
        T = 19,
        D6 = 20,
        Y = 21,
        D7 = 22,
        U = 23,
        I = 24
    }

    public readonly struct DWDN_KeyboardNoteBinding
    {
        public DWDN_MinstrelPianoKey Key { get; }
        public int SemitoneOffset { get; }
        public string KeyLabel { get; }
        public bool IsSharp { get; }

        public DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey key, int semitoneOffset, string keyLabel, bool isSharp)
        {
            Key = key;
            SemitoneOffset = semitoneOffset;
            KeyLabel = keyLabel;
            IsSharp = isSharp;
        }
    }

    /// <summary>
    /// LuteMod-style 2-octave keyboard layout (25 chromatic keys: Z..M + Q..I) with octave shift (-2..+2).
    /// Pure C# (no TaleWorlds dependency) so it can be unit-tested in MechanicsTester.
    /// </summary>
    public static class DWDN_MinstrelKeyboardMap
    {
        public const int BaseMidiNote = 48; // C3 at octave shift 0 -> C3..C5
        public const int MinOctaveShift = -2;
        public const int MaxOctaveShift = 2;
        public const byte DefaultVelocity = 96;

        private static readonly string[] NoteNames =
            { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

        private static readonly DWDN_KeyboardNoteBinding[] Bindings = new[]
        {
            // Lower octave: Z S X D C V G B H N J M
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.Z, 0, "Z", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.S, 1, "S", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.X, 2, "X", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.D, 3, "D", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.C, 4, "C", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.V, 5, "V", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.G, 6, "G", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.B, 7, "B", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.H, 8, "H", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.N, 9, "N", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.J, 10, "J", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.M, 11, "M", false),

            // Upper octave: Q 2 W 3 E R 5 T 6 Y 7 U I
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.Q, 12, "Q", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.D2, 13, "2", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.W, 14, "W", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.D3, 15, "3", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.E, 16, "E", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.R, 17, "R", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.D5, 18, "5", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.T, 19, "T", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.D6, 20, "6", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.Y, 21, "Y", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.D7, 22, "7", true),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.U, 23, "U", false),
            new DWDN_KeyboardNoteBinding(DWDN_MinstrelPianoKey.I, 24, "I", false)
        };

        private static readonly Dictionary<DWDN_MinstrelPianoKey, DWDN_KeyboardNoteBinding> Lookup =
            BuildLookup();

        private static Dictionary<DWDN_MinstrelPianoKey, DWDN_KeyboardNoteBinding> BuildLookup()
        {
            var dict = new Dictionary<DWDN_MinstrelPianoKey, DWDN_KeyboardNoteBinding>(Bindings.Length);
            for (int i = 0; i < Bindings.Length; i++)
            {
                dict[Bindings[i].Key] = Bindings[i];
            }
            return dict;
        }

        public static IReadOnlyList<DWDN_KeyboardNoteBinding> AllBindings => Bindings;

        public static int ClampOctaveShift(int octaveShift)
        {
            if (octaveShift < MinOctaveShift) return MinOctaveShift;
            if (octaveShift > MaxOctaveShift) return MaxOctaveShift;
            return octaveShift;
        }

        public static bool TryGetMidiNote(DWDN_MinstrelPianoKey key, int octaveShift, out byte midiNote)
        {
            DWDN_KeyboardNoteBinding binding;
            if (!Lookup.TryGetValue(key, out binding))
            {
                midiNote = 0;
                return false;
            }

            int clampedShift = ClampOctaveShift(octaveShift);
            int rawNote = BaseMidiNote + (clampedShift * 12) + binding.SemitoneOffset;
            if (rawNote < 0) rawNote = 0;
            if (rawNote > 127) rawNote = 127;
            midiNote = (byte)rawNote;
            return true;
        }

        public static string FormatNoteName(byte midiNote)
        {
            int note = midiNote & 0x7F;
            int octave = (note / 12) - 1;
            return NoteNames[note % 12] + octave.ToString();
        }

        public static string FormatOctaveRange(int octaveShift)
        {
            int clampedShift = ClampOctaveShift(octaveShift);
            byte low = (byte)Math.Max(0, Math.Min(127, BaseMidiNote + clampedShift * 12));
            byte high = (byte)Math.Max(0, Math.Min(127, BaseMidiNote + clampedShift * 12 + 24));
            return string.Format("{0} - {1}", FormatNoteName(low), FormatNoteName(high));
        }
    }
}
#endif
