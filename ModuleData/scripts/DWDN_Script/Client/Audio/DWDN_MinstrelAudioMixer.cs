#if !SERVER
using System;
using System.Collections.Generic;

namespace DWDN_Script.Client.Audio
{
    public struct DWDN_AudioVec3
    {
        public float X;
        public float Y;
        public float Z;

        public DWDN_AudioVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static float Distance(DWDN_AudioVec3 a, DWDN_AudioVec3 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public static float Dot(DWDN_AudioVec3 a, DWDN_AudioVec3 b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }
    }

    public struct DWDN_SpatialMixParams
    {
        public float Distance;
        public float VolumeNormalized;
        public int MidiVolumeCC7;
        public float PanNormalized;
        public int MidiPanCC10;
        public bool IsAudible;
    }

    public sealed class DWDN_MinstrelAudioSource
    {
        public int SourceId { get; private set; }
        public DWDN_AudioVec3 Position { get; set; }
        public DWDN_MinstrelTrackInfo Track { get; set; }
        public double PlaybackTimeSeconds { get; set; }
        public int NextEventIndex { get; set; }
        public bool IsPlaying { get; set; }
        public bool Loop { get; set; }
        public int AssignedChannel { get; internal set; }
        public int LastSentVolumeCC7 { get; internal set; }
        public int LastSentPanCC10 { get; internal set; }
        public int LastSentProgram { get; internal set; }

        public DWDN_MinstrelAudioSource(int sourceId)
        {
            SourceId = sourceId;
            AssignedChannel = -1;
            LastSentVolumeCC7 = -1;
            LastSentPanCC10 = -1;
            LastSentProgram = -1;
        }
    }

    /// <summary>
    /// 3D spatializer, polyphonic channel allocator, and 4-source proximity limiter for Minstrel audio.
    /// Maps up to MaxSimultaneousSources (4) closest audible bards onto dedicated FluidSynth MIDI channels
    /// (channels 0..3) and drives CC#7 (distance attenuation) and CC#10 (stereo pan) per frame.
    /// </summary>
    public sealed class DWDN_MinstrelAudioMixer : IDisposable
    {
        public const int MaxSimultaneousSources = 4;
        public const float MinAttenuationDistanceMeters = 2.0f;
        public const float MaxAudibleDistanceMeters = 28.0f;

        private static readonly int[] ChannelSlots = new[] { 0, 1, 2, 3 };

        private readonly DWDN_FluidSynthEngine _engine;
        private readonly Dictionary<int, DWDN_MinstrelAudioSource> _sources = new Dictionary<int, DWDN_MinstrelAudioSource>();
        private readonly int[] _slotOwnerSourceId = new[] { -1, -1, -1, -1 };
        private readonly List<SourceCandidate> _candidates = new List<SourceCandidate>(16);
        private bool _disposed;

        private struct SourceCandidate
        {
            public DWDN_MinstrelAudioSource Source;
            public float Distance;
        }

        public DWDN_MinstrelAudioMixer(DWDN_FluidSynthEngine engine)
        {
            _engine = engine;
        }

        public int RegisteredSourceCount
        {
            get { return _sources.Count; }
        }

        public int ActiveVoiceSlotCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _slotOwnerSourceId.Length; i++)
                {
                    if (_slotOwnerSourceId[i] >= 0) count++;
                }
                return count;
            }
        }

        /// <summary>
        /// Pure spatial math: computes distance attenuation (2m..28m perceptual rolloff) and
        /// stereo pan relative to listener right vector. Safe to unit-test without native audio.
        /// </summary>
        public static DWDN_SpatialMixParams ComputeSpatialParams(
            DWDN_AudioVec3 sourcePos,
            DWDN_AudioVec3 listenerPos,
            DWDN_AudioVec3 listenerRight,
            float trackVolume = 1.0f,
            float maxDistance = MaxAudibleDistanceMeters)
        {
            float dx = sourcePos.X - listenerPos.X;
            float dy = sourcePos.Y - listenerPos.Y;
            float dz = sourcePos.Z - listenerPos.Z;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);

            if (dist >= maxDistance || maxDistance <= MinAttenuationDistanceMeters)
            {
                return new DWDN_SpatialMixParams
                {
                    Distance = dist,
                    VolumeNormalized = 0f,
                    MidiVolumeCC7 = 0,
                    PanNormalized = 0f,
                    MidiPanCC10 = 64,
                    IsAudible = false
                };
            }

            float atten;
            if (dist <= MinAttenuationDistanceMeters)
            {
                atten = 1.0f;
            }
            else
            {
                float t = (dist - MinAttenuationDistanceMeters) / (maxDistance - MinAttenuationDistanceMeters);
                if (t < 0f) t = 0f;
                if (t > 1f) t = 1f;
                float inv = 1.0f - t;
                atten = inv * inv;
            }

            float vol = atten * ClampFloat(trackVolume, 0.05f, 1.5f);
            if (vol > 1.0f) vol = 1.0f;
            int cc7 = ClampInt((int)Math.Round(vol * 127.0f), 0, 127);

            float pan = 0f;
            if (dist > 0.05f)
            {
                float rightLen = (float)Math.Sqrt(
                    listenerRight.X * listenerRight.X +
                    listenerRight.Y * listenerRight.Y +
                    listenerRight.Z * listenerRight.Z);

                if (rightLen > 0.001f)
                {
                    float invDist = 1.0f / dist;
                    float invRight = 1.0f / rightLen;
                    float dot = (dx * invDist) * (listenerRight.X * invRight)
                              + (dy * invDist) * (listenerRight.Y * invRight)
                              + (dz * invDist) * (listenerRight.Z * invRight);
                    pan = ClampFloat(dot, -1.0f, 1.0f);
                }
            }

            int cc10 = ClampInt((int)Math.Round(64.0f + pan * 63.0f), 0, 127);

            return new DWDN_SpatialMixParams
            {
                Distance = dist,
                VolumeNormalized = vol,
                MidiVolumeCC7 = cc7,
                PanNormalized = pan,
                MidiPanCC10 = cc10,
                IsAudible = cc7 > 0
            };
        }

        /// <summary>
        /// Selects up to MaxSimultaneousSources (4) closest playing sources within MaxAudibleDistanceMeters.
        /// Pure selector exposed for deterministic testing.
        /// </summary>
        public static List<int> SelectClosestAudibleSourceIds(
            IEnumerable<DWDN_MinstrelAudioSource> sources,
            DWDN_AudioVec3 listenerPos,
            int maxSources = MaxSimultaneousSources,
            float maxDistance = MaxAudibleDistanceMeters)
        {
            var list = new List<SourceCandidate>();
            if (sources != null)
            {
                foreach (var src in sources)
                {
                    if (src == null || !src.IsPlaying || src.Track == null || src.Track.Song == null)
                    {
                        continue;
                    }

                    float dist = DWDN_AudioVec3.Distance(src.Position, listenerPos);
                    if (dist < maxDistance)
                    {
                        list.Add(new SourceCandidate { Source = src, Distance = dist });
                    }
                }
            }

            list.Sort((a, b) =>
            {
                int cmp = a.Distance.CompareTo(b.Distance);
                return cmp != 0 ? cmp : a.Source.SourceId.CompareTo(b.Source.SourceId);
            });

            int take = Math.Min(maxSources, list.Count);
            var ids = new List<int>(take);
            for (int i = 0; i < take; i++)
            {
                ids.Add(list[i].Source.SourceId);
            }
            return ids;
        }

        public DWDN_MinstrelAudioSource StartOrUpdateSource(
            int sourceId,
            DWDN_AudioVec3 position,
            DWDN_MinstrelTrackInfo track,
            double startOffsetSeconds = 0.0)
        {
            if (_disposed || track == null || track.Song == null) return null;

            DWDN_MinstrelAudioSource src;
            if (!_sources.TryGetValue(sourceId, out src))
            {
                src = new DWDN_MinstrelAudioSource(sourceId);
                _sources[sourceId] = src;
            }

            bool trackChanged = src.Track != track;
            src.Position = position;
            src.Track = track;
            src.Loop = track.Loop;
            src.IsPlaying = true;

            if (trackChanged)
            {
                if (src.AssignedChannel >= 0)
                {
                    _engine?.AllNotesOff(src.AssignedChannel);
                }
                src.LastSentProgram = -1;
                SeekSource(src, startOffsetSeconds);
            }

            return src;
        }

        public void UpdateSourcePosition(int sourceId, DWDN_AudioVec3 position)
        {
            DWDN_MinstrelAudioSource src;
            if (_sources.TryGetValue(sourceId, out src))
            {
                src.Position = position;
            }
        }

        public void StopSource(int sourceId)
        {
            DWDN_MinstrelAudioSource src;
            if (_sources.TryGetValue(sourceId, out src))
            {
                ReleaseSlotIfOwned(src);
                src.IsPlaying = false;
                _sources.Remove(sourceId);
            }
        }

        public void StopAll()
        {
            foreach (var src in _sources.Values)
            {
                src.IsPlaying = false;
                src.AssignedChannel = -1;
            }
            _sources.Clear();
            for (int i = 0; i < _slotOwnerSourceId.Length; i++)
            {
                _slotOwnerSourceId[i] = -1;
            }
            _engine?.AllNotesOff(-1);
        }

        /// <summary>
        /// Advances active playback timelines, enforces the 4-closest-sources limit,
        /// updates 3D CC#7/CC#10, and dispatches MIDI events into FluidSynth.
        /// </summary>
        public void Update(float dt, DWDN_AudioVec3 listenerPos, DWDN_AudioVec3 listenerRight)
        {
            if (_disposed || dt < 0f) return;
            if (dt > 0.25f) dt = 0.25f;

            // 1. Collect audible playing candidates sorted by distance
            _candidates.Clear();
            foreach (var src in _sources.Values)
            {
                if (!src.IsPlaying || src.Track == null || src.Track.Song == null)
                {
                    continue;
                }

                float dist = DWDN_AudioVec3.Distance(src.Position, listenerPos);
                if (dist < MaxAudibleDistanceMeters)
                {
                    _candidates.Add(new SourceCandidate { Source = src, Distance = dist });
                }
            }

            _candidates.Sort((a, b) =>
            {
                int cmp = a.Distance.CompareTo(b.Distance);
                return cmp != 0 ? cmp : a.Source.SourceId.CompareTo(b.Source.SourceId);
            });

            int activeLimit = Math.Min(MaxSimultaneousSources, _candidates.Count);
            var activeSet = new HashSet<int>();
            for (int i = 0; i < activeLimit; i++)
            {
                activeSet.Add(_candidates[i].Source.SourceId);
            }

            // 2. Evict sources that moved out of range, stopped, or fell outside top 4
            for (int slot = 0; slot < _slotOwnerSourceId.Length; slot++)
            {
                int ownerId = _slotOwnerSourceId[slot];
                if (ownerId < 0) continue;

                if (!activeSet.Contains(ownerId))
                {
                    _engine?.AllNotesOff(ChannelSlots[slot]);
                    DWDN_MinstrelAudioSource evicted;
                    if (_sources.TryGetValue(ownerId, out evicted))
                    {
                        evicted.AssignedChannel = -1;
                        evicted.LastSentVolumeCC7 = -1;
                        evicted.LastSentPanCC10 = -1;
                        evicted.LastSentProgram = -1;
                    }
                    _slotOwnerSourceId[slot] = -1;
                }
            }

            // 3. Assign channels to newly promoted top-4 sources
            for (int i = 0; i < activeLimit; i++)
            {
                DWDN_MinstrelAudioSource src = _candidates[i].Source;
                if (src.AssignedChannel < 0)
                {
                    int freeSlot = FindFreeSlot();
                    if (freeSlot >= 0)
                    {
                        _slotOwnerSourceId[freeSlot] = src.SourceId;
                        src.AssignedChannel = ChannelSlots[freeSlot];
                        src.LastSentVolumeCC7 = -1;
                        src.LastSentPanCC10 = -1;
                        src.LastSentProgram = -1;
                    }
                }
            }

            // 4. Advance all playing timelines and dispatch MIDI + 3D CC for active slots
            foreach (var src in _sources.Values)
            {
                if (!src.IsPlaying || src.Track == null || src.Track.Song == null)
                {
                    continue;
                }

                DWDN_MidiSong song = src.Track.Song;
                bool isSlotted = src.AssignedChannel >= 0 && _engine != null && _engine.IsInitialized;

                if (isSlotted)
                {
                    if (src.LastSentProgram != src.Track.Program)
                    {
                        _engine.ProgramChange(src.AssignedChannel, src.Track.Program);
                        src.LastSentProgram = src.Track.Program;
                    }

                    DWDN_SpatialMixParams spatial = ComputeSpatialParams(
                        src.Position,
                        listenerPos,
                        listenerRight,
                        src.Track.Volume,
                        MaxAudibleDistanceMeters);

                    if (src.LastSentVolumeCC7 != spatial.MidiVolumeCC7)
                    {
                        _engine.SetControlChange(src.AssignedChannel, 7, spatial.MidiVolumeCC7);
                        src.LastSentVolumeCC7 = spatial.MidiVolumeCC7;
                    }

                    if (src.LastSentPanCC10 != spatial.MidiPanCC10)
                    {
                        _engine.SetControlChange(src.AssignedChannel, 10, spatial.MidiPanCC10);
                        src.LastSentPanCC10 = spatial.MidiPanCC10;
                    }
                }

                double targetTime = src.PlaybackTimeSeconds + dt;
                DWDN_MidiEvent[] events = song.Events;

                while (src.NextEventIndex < events.Length && events[src.NextEventIndex].TimeSeconds <= targetTime)
                {
                    if (isSlotted)
                    {
                        DispatchEvent(src, events[src.NextEventIndex]);
                    }
                    src.NextEventIndex++;
                }

                src.PlaybackTimeSeconds = targetTime;

                if (src.NextEventIndex >= events.Length && src.PlaybackTimeSeconds >= song.DurationSeconds)
                {
                    if (isSlotted)
                    {
                        _engine.AllNotesOff(src.AssignedChannel);
                    }

                    if (src.Loop)
                    {
                        src.PlaybackTimeSeconds = 0.0;
                        src.NextEventIndex = 0;
                    }
                    else
                    {
                        src.IsPlaying = false;
                        ReleaseSlotIfOwned(src);
                    }
                }
            }
        }

        private void DispatchEvent(DWDN_MinstrelAudioSource src, DWDN_MidiEvent ev)
        {
            // Ignore GM percussion channel 9 when mapping onto melodic lute channels
            if (ev.Channel == 9) return;

            int ch = src.AssignedChannel;
            switch (ev.Kind)
            {
                case DWDN_MidiEventKind.NoteOn:
                    _engine.NoteOn(ch, ev.Data1, ev.Data2);
                    break;
                case DWDN_MidiEventKind.NoteOff:
                    _engine.NoteOff(ch, ev.Data1);
                    break;
                case DWDN_MidiEventKind.ProgramChange:
                    if (!src.Track.OverrideProgram)
                    {
                        _engine.ProgramChange(ch, ev.Data1);
                    }
                    break;
                case DWDN_MidiEventKind.PitchBend:
                    _engine.PitchBend(ch, ev.PitchBend14);
                    break;
            }
        }

        private void SeekSource(DWDN_MinstrelAudioSource src, double timeSeconds)
        {
            DWDN_MidiSong song = src.Track.Song;
            double clamped = timeSeconds < 0.0 ? 0.0 : timeSeconds;
            if (song.DurationSeconds > 0.0 && src.Loop)
            {
                clamped = clamped % song.DurationSeconds;
            }

            src.PlaybackTimeSeconds = clamped;
            int idx = 0;
            DWDN_MidiEvent[] events = song.Events;
            while (idx < events.Length && events[idx].TimeSeconds < clamped)
            {
                idx++;
            }
            src.NextEventIndex = idx;
        }

        private int FindFreeSlot()
        {
            for (int i = 0; i < _slotOwnerSourceId.Length; i++)
            {
                if (_slotOwnerSourceId[i] < 0) return i;
            }
            return -1;
        }

        private void ReleaseSlotIfOwned(DWDN_MinstrelAudioSource src)
        {
            if (src.AssignedChannel < 0) return;

            _engine?.AllNotesOff(src.AssignedChannel);
            for (int i = 0; i < _slotOwnerSourceId.Length; i++)
            {
                if (_slotOwnerSourceId[i] == src.SourceId)
                {
                    _slotOwnerSourceId[i] = -1;
                }
            }
            src.AssignedChannel = -1;
            src.LastSentVolumeCC7 = -1;
            src.LastSentPanCC10 = -1;
            src.LastSentProgram = -1;
        }

        private static float ClampFloat(float v, float min, float max)
        {
            return v < min ? min : (v > max ? max : v);
        }

        private static int ClampInt(int v, int min, int max)
        {
            return v < min ? min : (v > max ? max : v);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopAll();
        }
    }
}
#endif
