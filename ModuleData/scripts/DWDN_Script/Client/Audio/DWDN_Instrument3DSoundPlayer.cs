#if !SERVER
using System;
using System.Collections.Generic;
using DWDN_Script.Common.Minstrel;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace DWDN_Script.Client.Audio
{
    // Use on the mission thread.
    public sealed class DWDN_Instrument3DSoundPlayer
    {
        private readonly struct ScheduledNote
        {
            public readonly double TimeSeconds;
            public readonly int SoundId;
            public readonly byte Note;
            public readonly byte Velocity;
            public bool IsNoteOff => Velocity == 0;

            public ScheduledNote(double timeSeconds, int soundId, byte note, byte velocity)
            {
                TimeSeconds = timeSeconds;
                SoundId = soundId;
                Note = note;
                Velocity = velocity;
            }
        }

        private sealed class Track
        {
            public List<ScheduledNote> Notes;
            public int Next;
            public double Elapsed;
            public bool Paused;
            public bool IsMonophonic;
            public Action<double, byte, byte> NotePlayed;
        }

        private sealed class SoundIds
        {
            private readonly int[] _loud = new int[128];
            private readonly int[] _soft;

            public int ResolvedCount { get; private set; }
            public int FirstResolvedId { get; private set; } = -1;

            public SoundIds(DWDN_InstrumentProfile profile)
            {
                _soft = profile.SupportsVelocityLayers ? new int[128] : _loud;
                for (int note = profile.MinMidiNote; note <= profile.MaxMidiNote; note++)
                {
                    _loud[note] = Resolve(profile, (byte)note, true);
                    if (profile.SupportsVelocityLayers)
                        _soft[note] = Resolve(profile, (byte)note, false);
                }
            }

            public int Get(DWDN_SelectedNote note) => (note.IsLoud ? _loud : _soft)[note.Note];

            private int Resolve(DWDN_InstrumentProfile profile, byte note, bool loud)
            {
                int id = SoundEvent.GetEventIdFromString(
                    DWDN_InstrumentNoteSelector.ResolveSoundEventName(profile, note, loud));
                if (id >= 0)
                {
                    if (ResolvedCount == 0)
                        FirstResolvedId = id;
                    ResolvedCount++;
                }

                return id;
            }
        }

        private const int MaxActiveNotesPerAgent = 24;
        private static bool _loggedSoundResolution;
        private static readonly Vec3 SourceHeight = new Vec3(0f, 0f, 1.3f);
        private readonly Dictionary<DWDN_InstrumentProfile, SoundIds> _sounds =
            new Dictionary<DWDN_InstrumentProfile, SoundIds>();
        private readonly Dictionary<int, Track> _tracks = new Dictionary<int, Track>();
        private readonly Dictionary<int, List<SoundEvent>> _activeNotes =
            new Dictionary<int, List<SoundEvent>>();
        private readonly List<int> _finished = new List<int>();

        public DWDN_Instrument3DSoundPlayer()
        {
            foreach (var profile in DWDN_InstrumentProfiles.All)
                _sounds.Add(profile, new SoundIds(profile));

            if (_loggedSoundResolution)
                return;

            _loggedSoundResolution = true;
            var summaries = new List<string>(_sounds.Count);
            foreach (var pair in _sounds)
            {
                var ids = pair.Value;
                string warning = ids.ResolvedCount == 0 ? " (WARNING: no sound events resolved)" : string.Empty;
                summaries.Add($"{pair.Key.MidiSubfolder} resolved={ids.ResolvedCount}, firstId={ids.FirstResolvedId}{warning}");
            }

            Debug.Print("[DWDN Minstrel] 3D sound bank: " + string.Join("; ", summaries));
        }

        public void StartTrack(int agentIndex, DWDN_InstrumentProfile profile, DWDN_MidiSong parsedTrack,
            double startOffsetSec, Action<double, byte, byte> notePlayed = null)
        {
            Stop(agentIndex);
            if (!_sounds.TryGetValue(profile, out var sounds) || parsedTrack?.Events == null)
                return;

            double offset = Math.Max(0, startOffsetSec);
            bool isMonophonic = profile.MaxPolyphonyPerTick <= 1;
            var events = parsedTrack.Events;
            var schedule = new List<ScheduledNote>();
            var raw = new List<DWDN_MinstrelNoteEvent>();
            var selected = new List<DWDN_SelectedNote>(profile.MaxPolyphonyPerTick);
            int next = 0;
            while (next < events.Length)
            {
                var first = events[next];
                raw.Clear();
                do
                {
                    var item = events[next++];
                    if (first.TimeSeconds < offset)
                        continue;

                    if (item.Kind == DWDN_MidiEventKind.NoteOn)
                        raw.Add(new DWDN_MinstrelNoteEvent(item.Data1, item.Data2, 0));
                    else if (isMonophonic && item.Kind == DWDN_MidiEventKind.NoteOff)
                        schedule.Add(new ScheduledNote(first.TimeSeconds, -1, item.Data1, 0));
                } while (next < events.Length && events[next].AbsoluteTick == first.AbsoluteTick
                         && events[next].TimeSeconds == first.TimeSeconds);

                DWDN_InstrumentNoteSelector.SelectNotesForTick(profile, raw, selected);
                foreach (var note in selected)
                {
                    int id = sounds.Get(note);
                    if (id >= 0 || notePlayed != null)
                        schedule.Add(new ScheduledNote(first.TimeSeconds, id, note.Note, note.Velocity));
                }
            }

            if (schedule.Count > 0)
            {
                _tracks.Add(agentIndex, new Track
                {
                    Notes = schedule,
                    Elapsed = offset,
                    NotePlayed = notePlayed,
                    IsMonophonic = isMonophonic
                });
                // Reserve removal space outside the mission tick.
                if (_finished.Capacity < _tracks.Count)
                    _finished.Capacity = Math.Max(_tracks.Count, _finished.Capacity * 2);
            }
        }

        public void SyncElapsed(int agentIndex, double elapsed)
        {
            if (!_tracks.TryGetValue(agentIndex, out var track))
                return;

            track.Elapsed = elapsed;
            while (track.Next < track.Notes.Count && track.Notes[track.Next].TimeSeconds < elapsed)
                track.Next++;
            if (track.Next == track.Notes.Count)
                _tracks.Remove(agentIndex);
        }

        public void Pause(int agentIndex)
        {
            if (_tracks.TryGetValue(agentIndex, out var track))
                track.Paused = true;
        }

        public void Resume(int agentIndex)
        {
            if (_tracks.TryGetValue(agentIndex, out var track))
                track.Paused = false;
        }

        public void Stop(int agentIndex)
        {
            _tracks.Remove(agentIndex);
            StopActiveSounds(agentIndex);
        }

        private void StopActiveSounds(int agentIndex)
        {
            if (!_activeNotes.TryGetValue(agentIndex, out var notes))
                return;

            foreach (var note in notes)
                StopNote(note);
            _activeNotes.Remove(agentIndex);
        }

        public void StopAll()
        {
            foreach (var notes in _activeNotes.Values)
                foreach (var note in notes)
                    StopNote(note);

            _activeNotes.Clear();
            _tracks.Clear();
        }

        private static void StopNote(SoundEvent note)
        {
            // Stop invalidates the wrapper's native handle in this engine version.
            if (note.IsValid && note.IsPlaying())
                note.Stop();
            else if (note.IsValid)
                note.Release();
        }

        public void PlaySingleNote(int agentIndex, DWDN_InstrumentProfile profile, byte midiNote, byte velocity, Vec3 position)
        {
            var scene = Mission.Current?.Scene;
            if (scene == null || velocity == 0 || !_sounds.TryGetValue(profile, out var sounds))
                return;

            int id = sounds.Get(new DWDN_SelectedNote(profile, new DWDN_MinstrelNoteEvent(midiNote, velocity, 0)));
            if (id >= 0)
                StartNote(agentIndex, id, scene, position, profile.MaxPolyphonyPerTick <= 1);
        }

        private void StartNote(int agentIndex, int soundId, Scene scene, Vec3 position, bool isMonophonic)
        {
            if (isMonophonic)
                StopActiveSounds(agentIndex);

            if (!_activeNotes.TryGetValue(agentIndex, out var notes))
            {
                notes = new List<SoundEvent>(MaxActiveNotesPerAgent);
                _activeNotes.Add(agentIndex, notes);
            }

            if (notes.Count == MaxActiveNotesPerAgent)
            {
                StopNote(notes[0]);
                notes.RemoveAt(0);
            }

            var note = SoundEvent.CreateEvent(soundId, scene);
            if (!note.IsValid)
                return;

            note.SetPosition(position + SourceHeight);
            if (note.Play())
                notes.Add(note);
            else
                note.Release();
        }

        public void Tick(float dt, Func<int, Vec3?> agentPositionResolver)
        {
            var scene = Mission.Current?.Scene;
            if (scene == null)
                return;

            _finished.Clear();
            foreach (var pair in _activeNotes)
            {
                var position = agentPositionResolver(pair.Key);
                var notes = pair.Value;
                for (int i = notes.Count - 1; i >= 0; i--)
                {
                    var note = notes[i];
                    if (position.HasValue && note.IsValid && note.IsPlaying())
                    {
                        note.SetPosition(position.Value + SourceHeight);
                        continue;
                    }

                    StopNote(note);
                    notes.RemoveAt(i);
                }

                if (!position.HasValue || notes.Count == 0)
                    _finished.Add(pair.Key);
            }

            foreach (int agentIndex in _finished)
                _activeNotes.Remove(agentIndex);

            _finished.Clear();
            foreach (var pair in _tracks)
            {
                var track = pair.Value;
                if (track.Paused)
                    continue;

                track.Elapsed += Math.Max(0f, dt);
                if (track.Notes[track.Next].TimeSeconds > track.Elapsed)
                    continue;

                var position = agentPositionResolver(pair.Key);
                while (track.Next < track.Notes.Count && track.Notes[track.Next].TimeSeconds <= track.Elapsed)
                {
                    var note = track.Notes[track.Next++];
                    if (note.IsNoteOff)
                    {
                        StopActiveSounds(pair.Key);
                        continue;
                    }

                    if (position.HasValue && note.SoundId >= 0)
                        StartNote(pair.Key, note.SoundId, scene, position.Value, track.IsMonophonic);
                    track.NotePlayed?.Invoke(note.TimeSeconds, note.Note, note.Velocity);
                }

                if (track.Next == track.Notes.Count)
                    _finished.Add(pair.Key);
            }

            foreach (int agentIndex in _finished)
                _tracks.Remove(agentIndex);
        }
    }
}
#endif
