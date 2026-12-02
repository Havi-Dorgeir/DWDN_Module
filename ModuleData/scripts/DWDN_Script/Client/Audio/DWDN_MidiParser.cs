#if !SERVER
using System;
using System.Collections.Generic;
using System.IO;

namespace DWDN_Script.Client.Audio
{
    public enum DWDN_MidiEventKind
    {
        NoteOff = 0,
        NoteOn = 1,
        ProgramChange = 2,
        ControlChange = 3,
        PitchBend = 4
    }

    public struct DWDN_MidiEvent
    {
        public double TimeSeconds;
        public int AbsoluteTick;
        public DWDN_MidiEventKind Kind;
        public byte Channel;
        public byte Data1;
        public byte Data2;
        public ushort PitchBend14;
    }

    public sealed class DWDN_MidiSong
    {
        public int Format { get; internal set; }
        public int TrackCount { get; internal set; }
        public int DivisionTicksPerQuarter { get; internal set; }
        public double DurationSeconds { get; internal set; }
        public DWDN_MidiEvent[] Events { get; internal set; }
    }

    public sealed class DWDN_MidiParseResult
    {
        public bool Success { get; private set; }
        public string ErrorMessage { get; private set; }
        public DWDN_MidiSong Song { get; private set; }

        public static DWDN_MidiParseResult Ok(DWDN_MidiSong song)
        {
            return new DWDN_MidiParseResult
            {
                Success = true,
                ErrorMessage = string.Empty,
                Song = song
            };
        }

        public static DWDN_MidiParseResult Fail(string error)
        {
            return new DWDN_MidiParseResult
            {
                Success = false,
                ErrorMessage = error ?? "Unknown MIDI parse error.",
                Song = null
            };
        }
    }

    /// <summary>
    /// Autonomous, allocation-bounded Standard MIDI File (SMF) parser (Type 0 and Type 1).
    /// Performs strict chunk and bounds validation (including corrupted/duplicated MTrkMTrk headers)
    /// and never throws exceptions from TryParse/TryParseFile.
    /// </summary>
    public static class DWDN_MidiParser
    {
        public const int MaxFileSizeBytes = 1024 * 1024; // 1 MB safety cap
        public const int MaxTracks = 64;
        public const int MaxTotalEvents = 200000;
        private const int DefaultTempoMicros = 500000; // 120 BPM
        private const uint MTrkMagic = 0x4D54726Bu;     // "MTrk"

        private struct RawTimelineItem
        {
            public long AbsoluteTick;
            public int SequenceOrder;
            public bool IsTempo;
            public int TempoMicros;
            public DWDN_MidiEventKind Kind;
            public byte Channel;
            public byte Data1;
            public byte Data2;
            public ushort PitchBend14;
        }

        public static DWDN_MidiParseResult TryParseFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return DWDN_MidiParseResult.Fail("MIDI file path is null or empty.");
            }

            try
            {
                var info = new FileInfo(filePath);
                if (!info.Exists)
                {
                    return DWDN_MidiParseResult.Fail(string.Format("MIDI file not found: '{0}'.", filePath));
                }

                if (info.Length <= 0)
                {
                    return DWDN_MidiParseResult.Fail(string.Format("MIDI file is empty: '{0}'.", filePath));
                }

                if (info.Length > MaxFileSizeBytes)
                {
                    return DWDN_MidiParseResult.Fail(string.Format(
                        "MIDI file '{0}' exceeds size limit ({1} > {2} bytes).",
                        filePath, info.Length, MaxFileSizeBytes));
                }

                byte[] bytes = File.ReadAllBytes(filePath);
                return TryParse(bytes);
            }
            catch (Exception ex)
            {
                return DWDN_MidiParseResult.Fail(string.Format("Failed to read MIDI file '{0}': {1}", filePath, ex.Message));
            }
        }

        public static DWDN_MidiParseResult TryParse(byte[] data)
        {
            if (data == null || data.Length < 14)
            {
                return DWDN_MidiParseResult.Fail("MIDI data is null or shorter than 14-byte MThd header.");
            }

            if (data.Length > MaxFileSizeBytes)
            {
                return DWDN_MidiParseResult.Fail(string.Format(
                    "MIDI payload exceeds max size limit ({0} > {1} bytes).",
                    data.Length, MaxFileSizeBytes));
            }

            // 1. Validate MThd header
            if (data[0] != (byte)'M' || data[1] != (byte)'T' || data[2] != (byte)'h' || data[3] != (byte)'d')
            {
                return DWDN_MidiParseResult.Fail("Invalid MIDI header: missing 'MThd' magic.");
            }

            uint headerLen = ReadUInt32BE(data, 4);
            if (headerLen != 6)
            {
                return DWDN_MidiParseResult.Fail(string.Format("Invalid MThd header length {0} (expected 6).", headerLen));
            }

            int format = ReadUInt16BE(data, 8);
            if (format != 0 && format != 1)
            {
                return DWDN_MidiParseResult.Fail(string.Format("Unsupported SMF format {0} (only Type 0 and Type 1 are supported).", format));
            }

            int trackCount = ReadUInt16BE(data, 10);
            if (trackCount <= 0 || trackCount > MaxTracks)
            {
                return DWDN_MidiParseResult.Fail(string.Format("Invalid SMF track count {0} (allowed 1..{1}).", trackCount, MaxTracks));
            }

            if (format == 0 && trackCount != 1)
            {
                return DWDN_MidiParseResult.Fail(string.Format("SMF Type 0 must have exactly 1 track, found {0}.", trackCount));
            }

            int divisionRaw = ReadUInt16BE(data, 12);
            if (divisionRaw == 0 || (divisionRaw & 0x8000) != 0)
            {
                return DWDN_MidiParseResult.Fail("Unsupported SMF division (SMPTE timecode or zero PPQN).");
            }

            int pos = 14;
            var rawItems = new List<RawTimelineItem>(512);
            int seqOrder = 0;

            // 2. Parse each MTrk chunk strictly
            for (int t = 0; t < trackCount; t++)
            {
                if (pos + 8 > data.Length)
                {
                    return DWDN_MidiParseResult.Fail(string.Format(
                        "Unexpected EOF before track {0} MTrk header at offset {1}.", t, pos));
                }

                if (data[pos] != (byte)'M' || data[pos + 1] != (byte)'T' || data[pos + 2] != (byte)'r' || data[pos + 3] != (byte)'k')
                {
                    return DWDN_MidiParseResult.Fail(string.Format(
                        "Invalid track {0} chunk magic at offset {1} (expected 'MTrk').", t, pos));
                }

                uint chunkLen = ReadUInt32BE(data, pos + 4);
                pos += 8;

                if (chunkLen == MTrkMagic)
                {
                    return DWDN_MidiParseResult.Fail(string.Format(
                        "Corrupted duplicated 'MTrkMTrk' chunk header on track {0} at offset {1}.", t, pos - 8));
                }

                uint remaining = (uint)(data.Length - pos);
                if (chunkLen > remaining || chunkLen > MaxFileSizeBytes)
                {
                    return DWDN_MidiParseResult.Fail(string.Format(
                        "Track {0} chunk length {1} exceeds remaining file bytes ({2}) at offset {3}.",
                        t, chunkLen, remaining, pos));
                }

                int trackEnd = pos + (int)chunkLen;
                string trackError;
                if (!ParseTrackChunk(data, pos, trackEnd, t, rawItems, ref seqOrder, out trackError))
                {
                    return DWDN_MidiParseResult.Fail(trackError);
                }

                pos = trackEnd;
            }

            // 3. Stable sort by (AbsoluteTick, TempoFirst, SequenceOrder)
            rawItems.Sort((a, b) =>
            {
                int tickCmp = a.AbsoluteTick.CompareTo(b.AbsoluteTick);
                if (tickCmp != 0) return tickCmp;
                if (a.IsTempo != b.IsTempo) return a.IsTempo ? -1 : 1;
                return a.SequenceOrder.CompareTo(b.SequenceOrder);
            });

            // 4. Convert ticks to seconds using tempo map
            var events = new List<DWDN_MidiEvent>(rawItems.Count);
            long prevTick = 0;
            double currentSeconds = 0.0;
            int currentTempoMicros = DefaultTempoMicros;

            for (int i = 0; i < rawItems.Count; i++)
            {
                RawTimelineItem item = rawItems[i];
                long deltaTicks = item.AbsoluteTick - prevTick;
                if (deltaTicks > 0)
                {
                    currentSeconds += (deltaTicks / (double)divisionRaw) * (currentTempoMicros / 1000000.0);
                    prevTick = item.AbsoluteTick;
                }

                if (item.IsTempo)
                {
                    currentTempoMicros = item.TempoMicros;
                    continue;
                }

                events.Add(new DWDN_MidiEvent
                {
                    TimeSeconds = currentSeconds,
                    AbsoluteTick = (int)Math.Min(item.AbsoluteTick, int.MaxValue),
                    Kind = item.Kind,
                    Channel = item.Channel,
                    Data1 = item.Data1,
                    Data2 = item.Data2,
                    PitchBend14 = item.PitchBend14
                });
            }

            var song = new DWDN_MidiSong
            {
                Format = format,
                TrackCount = trackCount,
                DivisionTicksPerQuarter = divisionRaw,
                DurationSeconds = currentSeconds,
                Events = events.ToArray()
            };

            return DWDN_MidiParseResult.Ok(song);
        }

        private static bool ParseTrackChunk(
            byte[] data,
            int pos,
            int trackEnd,
            int trackIndex,
            List<RawTimelineItem> rawItems,
            ref int seqOrder,
            out string error)
        {
            error = string.Empty;
            long absTick = 0;
            byte runningStatus = 0;

            while (pos < trackEnd)
            {
                int deltaTicks;
                if (!ReadVlq(data, ref pos, trackEnd, out deltaTicks))
                {
                    error = string.Format("Malformed delta-time VLQ in track {0} at offset {1}.", trackIndex, pos);
                    return false;
                }

                absTick += deltaTicks;
                if (pos >= trackEnd)
                {
                    error = string.Format("Unexpected end of track {0} after delta-time at offset {1}.", trackIndex, pos);
                    return false;
                }

                byte statusOrData = data[pos];
                byte status;

                if ((statusOrData & 0x80) != 0)
                {
                    status = statusOrData;
                    pos++;
                    if (status < 0xF0)
                    {
                        runningStatus = status;
                    }
                    else if (status == 0xF0 || status == 0xF7 || status == 0xFF)
                    {
                        runningStatus = 0;
                    }
                }
                else
                {
                    if (runningStatus == 0)
                    {
                        error = string.Format("Data byte 0x{0:X2} without running status in track {1} at offset {2}.", statusOrData, trackIndex, pos);
                        return false;
                    }
                    status = runningStatus;
                }

                if (status == 0xFF)
                {
                    // Meta event: 0xFF <type> <len VLQ> <data>
                    if (pos >= trackEnd)
                    {
                        error = string.Format("Truncated meta event type in track {0} at offset {1}.", trackIndex, pos);
                        return false;
                    }

                    byte metaType = data[pos++];
                    int metaLen;
                    if (!ReadVlq(data, ref pos, trackEnd, out metaLen))
                    {
                        error = string.Format("Malformed meta length VLQ in track {0} at offset {1}.", trackIndex, pos);
                        return false;
                    }

                    if (metaLen < 0 || pos + metaLen > trackEnd)
                    {
                        error = string.Format("Meta event length {0} overflows track {1} bounds at offset {2}.", metaLen, trackIndex, pos);
                        return false;
                    }

                    if (metaType == 0x51 && metaLen == 3)
                    {
                        int micros = (data[pos] << 16) | (data[pos + 1] << 8) | data[pos + 2];
                        if (micros < 20000) micros = 20000;
                        if (micros > 5000000) micros = 5000000;

                        if (rawItems.Count >= MaxTotalEvents)
                        {
                            error = string.Format("MIDI event count exceeds limit ({0}).", MaxTotalEvents);
                            return false;
                        }

                        rawItems.Add(new RawTimelineItem
                        {
                            AbsoluteTick = absTick,
                            SequenceOrder = seqOrder++,
                            IsTempo = true,
                            TempoMicros = micros
                        });
                    }
                    else if (metaType == 0x2F)
                    {
                        // End of track
                        return true;
                    }

                    pos += metaLen;
                }
                else if (status == 0xF0 || status == 0xF7)
                {
                    // SysEx event
                    int sysexLen;
                    if (!ReadVlq(data, ref pos, trackEnd, out sysexLen))
                    {
                        error = string.Format("Malformed SysEx length VLQ in track {0} at offset {1}.", trackIndex, pos);
                        return false;
                    }

                    if (sysexLen < 0 || pos + sysexLen > trackEnd)
                    {
                        error = string.Format("SysEx length {0} overflows track {1} bounds at offset {2}.", sysexLen, trackIndex, pos);
                        return false;
                    }

                    pos += sysexLen;
                }
                else if (status >= 0xF1)
                {
                    error = string.Format("Unexpected system status 0x{0:X2} in SMF track {1} at offset {2}.", status, trackIndex, pos - 1);
                    return false;
                }
                else
                {
                    int msgType = status & 0xF0;
                    byte channel = (byte)(status & 0x0F);
                    int dataCount = (msgType == 0xC0 || msgType == 0xD0) ? 1 : 2;

                    if (pos + dataCount > trackEnd)
                    {
                        error = string.Format("Truncated MIDI channel message 0x{0:X2} in track {1} at offset {2}.", status, trackIndex, pos);
                        return false;
                    }

                    byte d1 = data[pos++];
                    byte d2 = dataCount == 2 ? data[pos++] : (byte)0;

                    if ((d1 & 0x80) != 0 || (dataCount == 2 && (d2 & 0x80) != 0))
                    {
                        error = string.Format("Invalid MIDI data byte (>= 0x80) in track {0} at offset {1}.", trackIndex, pos - dataCount);
                        return false;
                    }

                    if (rawItems.Count >= MaxTotalEvents)
                    {
                        error = string.Format("MIDI event count exceeds limit ({0}).", MaxTotalEvents);
                        return false;
                    }

                    switch (msgType)
                    {
                        case 0x80:
                            rawItems.Add(new RawTimelineItem
                            {
                                AbsoluteTick = absTick,
                                SequenceOrder = seqOrder++,
                                Kind = DWDN_MidiEventKind.NoteOff,
                                Channel = channel,
                                Data1 = d1,
                                Data2 = d2
                            });
                            break;

                        case 0x90:
                            rawItems.Add(new RawTimelineItem
                            {
                                AbsoluteTick = absTick,
                                SequenceOrder = seqOrder++,
                                Kind = d2 == 0 ? DWDN_MidiEventKind.NoteOff : DWDN_MidiEventKind.NoteOn,
                                Channel = channel,
                                Data1 = d1,
                                Data2 = d2
                            });
                            break;

                        case 0xB0:
                            rawItems.Add(new RawTimelineItem
                            {
                                AbsoluteTick = absTick,
                                SequenceOrder = seqOrder++,
                                Kind = DWDN_MidiEventKind.ControlChange,
                                Channel = channel,
                                Data1 = d1,
                                Data2 = d2
                            });
                            break;

                        case 0xC0:
                            rawItems.Add(new RawTimelineItem
                            {
                                AbsoluteTick = absTick,
                                SequenceOrder = seqOrder++,
                                Kind = DWDN_MidiEventKind.ProgramChange,
                                Channel = channel,
                                Data1 = d1
                            });
                            break;

                        case 0xE0:
                            rawItems.Add(new RawTimelineItem
                            {
                                AbsoluteTick = absTick,
                                SequenceOrder = seqOrder++,
                                Kind = DWDN_MidiEventKind.PitchBend,
                                Channel = channel,
                                PitchBend14 = (ushort)((d2 << 7) | d1)
                            });
                            break;

                        // 0xA0 PolyAftertouch, 0xD0 ChannelPressure: safely ignored
                    }
                }
            }

            return true;
        }

        private static bool ReadVlq(byte[] data, ref int pos, int limit, out int value)
        {
            value = 0;
            for (int i = 0; i < 4; i++)
            {
                if (pos >= limit)
                {
                    return false;
                }

                byte b = data[pos++];
                value = (value << 7) | (b & 0x7F);
                if ((b & 0x80) == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static int ReadUInt16BE(byte[] data, int offset)
        {
            return (data[offset] << 8) | data[offset + 1];
        }

        private static uint ReadUInt32BE(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24)
                 | ((uint)data[offset + 1] << 16)
                 | ((uint)data[offset + 2] << 8)
                 | data[offset + 3];
        }
    }
}
#endif
