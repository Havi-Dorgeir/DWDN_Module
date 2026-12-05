using System;
using System.Collections.Generic;

namespace DWDN_Script.Common.Minstrel
{
    public enum DWDN_MinstrelPlayMode : byte
    {
        Stopped = 0,
        BuiltinTrack = 1,
        CustomMidi = 2,
        Keyboard = 3
    }

    public struct DWDN_MinstrelNoteEvent
    {
        public byte Note;
        public byte Velocity;
        public ushort DeltaMs;

        public DWDN_MinstrelNoteEvent(byte note, byte velocity, ushort deltaMs)
        {
            Note = note;
            Velocity = velocity;
            DeltaMs = deltaMs;
        }
    }

    public static class DWDN_MinstrelConstants
    {
        public const string LuteItemId = "dwdn_minstrel_lute";
        public const int DefaultLuteProgram = 24;
        public const int MaxNotesPerBatch = 16;
        public const int PreferredBatchFlushCount = 12;
        public const int MaxDeltaMs = 4095;
        public const int MaxTrackIndex = 63;
        public const int MaxElapsedMs = 3600000;

        public const float BatchFlushIntervalSeconds = 0.075f;
        public const float HearableRadiusMeters = 35.0f;
        public const float HearableRadiusSq = HearableRadiusMeters * HearableRadiusMeters;
        public const float HysteresisExitRadiusSq = 42.0f * 42.0f;

        public const int MaxServerNoteOnsPerSecond = 24;
        public const int MaxServerPacketsPerSecond = 25;
        public const double MaxServerPacketBurst = 12.0;
    }

    public static class DWDN_MinstrelLogic
    {
        public static double ComputeElapsedSeconds(double accumulatedSeconds, double lastResumeTime, double nowTime, bool isPaused)
        {
            return Math.Max(0, accumulatedSeconds) + (isPaused ? 0 : Math.Max(0, nowTime - lastResumeTime));
        }

        public static bool ShouldAutoStopOnServer(double elapsedSeconds, double trackDurationSeconds, double graceSeconds = 1.5)
        {
            return trackDurationSeconds > 0 && elapsedSeconds >= trackDurationSeconds + graceSeconds;
        }

        public static bool ShouldSyncToLateJoiner(double elapsedSeconds, double trackDurationSeconds, double minRemainingSeconds = 1.0)
        {
            return trackDurationSeconds > 0 && trackDurationSeconds - elapsedSeconds >= minRemainingSeconds;
        }
    }

    public static class DWDN_MinstrelStateValidator
    {
        public static bool IsSupportedInstrument(string itemId) => DWDN_InstrumentProfiles.IsSupportedInstrument(itemId);

        public static bool IsHoldingLute(string primaryItemId, string offhandItemId)
        {
            return string.Equals(primaryItemId, DWDN_MinstrelConstants.LuteItemId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(offhandItemId, DWDN_MinstrelConstants.LuteItemId, StringComparison.OrdinalIgnoreCase);
        }

        public static bool CanPlayLute(
            bool isAlive,
            bool isHuman,
            string primaryItemId,
            string offhandItemId,
            bool isUsingOtherObject)
        {
            if (!isAlive || !isHuman || isUsingOtherObject)
            {
                return false;
            }

            return IsHoldingLute(primaryItemId, offhandItemId);
        }
    }

    /// <summary>
    /// Server-side token-bucket rate limiter per minstrel agent.
    /// Caps NoteOn throughput (~24 notes/sec) and packet rate while prioritizing NoteOff events
    /// so listeners do not suffer stuck sustained notes when spam is clipped.
    /// Pure C# so it can be unit-tested headlessly in MechanicsTester.
    /// </summary>
    public sealed class DWDN_MinstrelRateLimiter
    {
        private readonly double _noteOnsPerSecond;
        private readonly double _maxNoteOnBurst;
        private readonly double _packetsPerSecond;
        private readonly double _maxPacketBurst;
        private readonly double _noteOffsPerSecond;
        private readonly double _maxNoteOffBurst;

        private double _noteOnTokens;
        private double _noteOffTokens;
        private double _packetTokens;
        private double _lastUpdateTime = -1.0;
        private bool _initialized;

        public DWDN_MinstrelRateLimiter(
            double noteOnsPerSecond = DWDN_MinstrelConstants.MaxServerNoteOnsPerSecond,
            double maxNoteOnBurst = DWDN_MinstrelConstants.MaxServerNoteOnsPerSecond,
            double packetsPerSecond = DWDN_MinstrelConstants.MaxServerPacketsPerSecond,
            double maxPacketBurst = DWDN_MinstrelConstants.MaxServerPacketBurst)
        {
            _noteOnsPerSecond = noteOnsPerSecond > 0.0 ? noteOnsPerSecond : DWDN_MinstrelConstants.MaxServerNoteOnsPerSecond;
            _maxNoteOnBurst = maxNoteOnBurst >= 1.0 ? maxNoteOnBurst : _noteOnsPerSecond;
            _packetsPerSecond = packetsPerSecond > 0.0 ? packetsPerSecond : DWDN_MinstrelConstants.MaxServerPacketsPerSecond;
            _maxPacketBurst = maxPacketBurst >= 1.0 ? maxPacketBurst : DWDN_MinstrelConstants.MaxServerPacketBurst;

            // Allow NoteOff headroom so release events accompanying valid notes are not dropped.
            _noteOffsPerSecond = _noteOnsPerSecond * 2.0;
            _maxNoteOffBurst = _maxNoteOnBurst * 2.0;

            Reset();
        }

        public void Reset()
        {
            _noteOnTokens = _maxNoteOnBurst;
            _noteOffTokens = _maxNoteOffBurst;
            _packetTokens = _maxPacketBurst;
            _lastUpdateTime = -1.0;
            _initialized = false;
        }

        public bool TryFilterBatch(
            double nowSeconds,
            IReadOnlyList<DWDN_MinstrelNoteEvent> inputNotes,
            List<DWDN_MinstrelNoteEvent> acceptedNotes,
            out int droppedCount)
        {
            if (acceptedNotes == null) throw new ArgumentNullException(nameof(acceptedNotes));
            acceptedNotes.Clear();
            droppedCount = 0;

            if (inputNotes == null || inputNotes.Count == 0)
            {
                return false;
            }

            Refill(nowSeconds);

            if (_packetTokens < 1.0)
            {
                droppedCount = inputNotes.Count;
                return false;
            }
            _packetTokens -= 1.0;

            int totalToInspect = Math.Min(inputNotes.Count, DWDN_MinstrelConstants.MaxNotesPerBatch);
            droppedCount = inputNotes.Count - totalToInspect;

            for (int i = 0; i < totalToInspect; i++)
            {
                DWDN_MinstrelNoteEvent ev = inputNotes[i];
                byte clampedNote = Clamp7Bit(ev.Note);
                byte clampedVel = Clamp7Bit(ev.Velocity);
                ushort clampedDelta = ev.DeltaMs > DWDN_MinstrelConstants.MaxDeltaMs
                    ? (ushort)DWDN_MinstrelConstants.MaxDeltaMs
                    : ev.DeltaMs;

                if (clampedVel == 0)
                {
                    if (_noteOffTokens >= 1.0)
                    {
                        _noteOffTokens -= 1.0;
                        acceptedNotes.Add(new DWDN_MinstrelNoteEvent(clampedNote, 0, clampedDelta));
                    }
                    else
                    {
                        droppedCount++;
                    }
                }
                else
                {
                    if (_noteOnTokens >= 1.0)
                    {
                        _noteOnTokens -= 1.0;
                        acceptedNotes.Add(new DWDN_MinstrelNoteEvent(clampedNote, clampedVel, clampedDelta));
                    }
                    else
                    {
                        droppedCount++;
                    }
                }
            }

            return acceptedNotes.Count > 0;
        }

        private void Refill(double nowSeconds)
        {
            if (!_initialized)
            {
                _initialized = true;
                _lastUpdateTime = nowSeconds;
                return;
            }

            double dt = nowSeconds - _lastUpdateTime;
            _lastUpdateTime = nowSeconds;
            if (dt <= 0.0) return;
            if (dt > 5.0) dt = 5.0;

            _noteOnTokens = Math.Min(_maxNoteOnBurst, _noteOnTokens + dt * _noteOnsPerSecond);
            _noteOffTokens = Math.Min(_maxNoteOffBurst, _noteOffTokens + dt * _noteOffsPerSecond);
            _packetTokens = Math.Min(_maxPacketBurst, _packetTokens + dt * _packetsPerSecond);
        }

        public static byte Clamp7Bit(int value)
        {
            return (byte)(value < 0 ? 0 : (value > 127 ? 127 : value));
        }
    }

    /// <summary>
    /// Client-side outgoing note batcher (50-100 ms interval or 12-16 note cap).
    /// Converts absolute timestamps into compact deltaMs offsets within each batch.
    /// </summary>
    public sealed class DWDN_MinstrelNoteBatcher
    {
        private struct PendingNote
        {
            public double TimeSeconds;
            public int Program;
            public byte Note;
            public byte Velocity;
        }

        private readonly List<PendingNote> _pending = new List<PendingNote>(32);
        private readonly double _flushIntervalSeconds;
        private readonly int _flushCountThreshold;
        private double _batchStartTime = -1.0;

        public DWDN_MinstrelNoteBatcher(
            double flushIntervalSeconds = DWDN_MinstrelConstants.BatchFlushIntervalSeconds,
            int flushCountThreshold = DWDN_MinstrelConstants.PreferredBatchFlushCount)
        {
            _flushIntervalSeconds = flushIntervalSeconds > 0.01 ? flushIntervalSeconds : 0.075;
            _flushCountThreshold = Math.Max(1, Math.Min(DWDN_MinstrelConstants.MaxNotesPerBatch, flushCountThreshold));
        }

        public int PendingCount => _pending.Count;

        public void Clear()
        {
            _pending.Clear();
            _batchStartTime = -1.0;
        }

        public void EnqueueNote(double nowSeconds, int program, byte note, byte velocity)
        {
            if (_pending.Count == 0)
            {
                _batchStartTime = nowSeconds;
            }

            // Cap unbounded queue growth if a user plays an extremely dense custom MIDI file
            if (_pending.Count >= 128)
            {
                _pending.RemoveAt(0);
            }

            int clampedProgram = program < 0 ? 0 : (program > 127 ? 127 : program);
            _pending.Add(new PendingNote
            {
                TimeSeconds = nowSeconds,
                Program = clampedProgram,
                Note = DWDN_MinstrelRateLimiter.Clamp7Bit(note),
                Velocity = DWDN_MinstrelRateLimiter.Clamp7Bit(velocity)
            });
        }

        public bool FlushIfReady(
            double nowSeconds,
            bool force,
            List<DWDN_MinstrelNoteEvent> outBatch,
            out int outProgram)
        {
            if (outBatch == null) throw new ArgumentNullException(nameof(outBatch));
            outBatch.Clear();
            outProgram = DWDN_MinstrelConstants.DefaultLuteProgram;

            if (_pending.Count == 0)
            {
                return false;
            }

            bool timeReady = _batchStartTime >= 0.0 && (nowSeconds - _batchStartTime) >= (_flushIntervalSeconds - 1e-6);
            bool countReady = _pending.Count >= _flushCountThreshold;

            if (!force && !timeReady && !countReady)
            {
                return false;
            }

            outProgram = _pending[0].Program;
            int take = 0;
            double prevTime = _pending[0].TimeSeconds;

            while (take < _pending.Count && take < DWDN_MinstrelConstants.MaxNotesPerBatch)
            {
                PendingNote item = _pending[take];
                if (take > 0 && item.Program != outProgram)
                {
                    break;
                }

                double deltaSec = take == 0 ? 0.0 : Math.Max(0.0, item.TimeSeconds - prevTime);
                int deltaMsInt = (int)Math.Round(deltaSec * 1000.0);
                if (deltaMsInt < 0) deltaMsInt = 0;
                if (deltaMsInt > DWDN_MinstrelConstants.MaxDeltaMs) deltaMsInt = DWDN_MinstrelConstants.MaxDeltaMs;

                outBatch.Add(new DWDN_MinstrelNoteEvent(item.Note, item.Velocity, (ushort)deltaMsInt));
                prevTime = item.TimeSeconds;
                take++;
            }

            _pending.RemoveRange(0, take);
            _batchStartTime = _pending.Count > 0 ? _pending[0].TimeSeconds : -1.0;
            return outBatch.Count > 0;
        }
    }
}
