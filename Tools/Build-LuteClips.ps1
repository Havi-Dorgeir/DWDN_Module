param(
    [Parameter(Mandatory = $true)][string]$NativeClips,
    [Parameter(Mandatory = $true)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'

# Keep the optimized tracks local to the installed game. Only the clip names,
# behavior flags and automatic next action are changed.
if (-not ('DwdnLuteClipPackage' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public static class DwdnLuteClipPackage
{
    private static readonly Guid ClipType = new Guid("506509c8-e563-4ca4-b166-a53b92e913a7");
    private static readonly Dictionary<string, Guid> ClipIds = new Dictionary<string, Guid>
    {
        { "musician_equip_stand", new Guid("25353f38-5d31-498d-ac93-2668e14d839c") },
        { "musician_oud_stand_loop", new Guid("465e97c7-79d7-4a40-8e1c-6ae894708341") },
        { "anim_musician_end_stand", new Guid("5a58fc0e-e22d-45a1-950e-92806656072f") }
    };

    private static readonly HashSet<string> ExcludedFlags = new HashSet<string>
    {
        "cyclic", "ignore_all_collisions", "ignore_static_body_collisions",
        "lock_movement", "enforce_all", "enforce_lowerbody", "displace_position"
    };

    private sealed class Segment
    {
        public long Offset;
        public long StoredLength;
        public long OffsetField;
    }

    private static string ReadString(BinaryReader input)
    {
        return Encoding.UTF8.GetString(input.ReadBytes(input.ReadInt32()));
    }

    private static void WriteString(BinaryWriter output, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        output.Write(bytes.Length);
        output.Write(bytes);
    }

    private static byte[] AdaptMetadata(byte[] source)
    {
        using (var input = new BinaryReader(new MemoryStream(source)))
        using (var memory = new MemoryStream())
        using (var output = new BinaryWriter(memory))
        {
            uint version = input.ReadUInt32();
            if (version != 5 && version != 6)
                throw new InvalidDataException("Unsupported Bannerlord animation clip version: " + version);

            input.BaseStream.Position = 0;
            output.Write(input.ReadBytes(64)); // Version, frame range, priority, source GUID and step points.
            for (int i = 0; i < 4; i++)
                WriteString(output, ReadString(input));
            ReadString(input); // The Native return clip continues into another full-body action.
            WriteString(output, "");

            int handPoseOffset = (int)input.BaseStream.Position;
            input.BaseStream.Position += 8;
            ReadString(input); // Combat parameters.
            input.BaseStream.Position += 13; // Blend periods, interpolation and reserved field.
            for (int i = 0; i < 3; i++)
                ReadString(input); // Named animation sources.
            input.BaseStream.Position += 7; // Generated index, source selector and reserved field.
            output.Write(source, handPoseOffset, (int)input.BaseStream.Position - handPoseOffset);

            int flagCount = input.ReadInt32();
            var allowedFlags = new List<string>(flagCount);
            for (int i = 0; i < flagCount; i++)
            {
                string flag = ReadString(input);
                if (!ExcludedFlags.Contains(flag))
                    allowedFlags.Add(flag);
            }

            output.Write(allowedFlags.Count);
            foreach (string flag in allowedFlags)
                WriteString(output, flag);
            output.Write(input.ReadBytes((int)(input.BaseStream.Length - input.BaseStream.Position)));
            return memory.ToArray();
        }
    }

    public static void Build(string nativeClips, string destination)
    {
        using (var input = new BinaryReader(File.OpenRead(nativeClips)))
        using (var memory = new MemoryStream())
        using (var output = new BinaryWriter(memory))
        {
            const uint tpacMagic = 0x43415054;
            if (input.ReadUInt32() != tpacMagic)
                throw new InvalidDataException("The Native animation clips file is not a TPAC package.");

            uint version = input.ReadUInt32();
            if (version != 1 && version != 2)
                throw new InvalidDataException("Unsupported TPAC version: " + version);

            input.BaseStream.Position += 16;
            int resourceCount = input.ReadInt32();
            input.BaseStream.Position += 8;

            output.Write(tpacMagic);
            output.Write(version);
            output.Write(new Guid("96ca8c5c-c7e6-4c40-a038-fe8dd1dacbc5").ToByteArray());
            output.Write(ClipIds.Count);
            long tableSizeField = memory.Position;
            output.Write(0);
            output.Write(0);
            long tableStart = memory.Position;

            var copied = new HashSet<string>();
            var segments = new List<Segment>();
            for (int index = 0; index < resourceCount; index++)
            {
                var type = new Guid(input.ReadBytes(16));
                var originalId = new Guid(input.ReadBytes(16));
                uint assetVersion = version == 2 ? input.ReadUInt32() : 0;
                string name = ReadString(input);
                long metadataSize = input.ReadInt64();
                Guid outputId;
                if (type != ClipType || !ClipIds.TryGetValue(name, out outputId))
                {
                    input.BaseStream.Position += metadataSize + 8;
                    int skippedSegments = input.ReadInt32();
                    input.BaseStream.Position += 69L * skippedSegments;
                    int skippedDependencies = input.ReadInt32();
                    input.BaseStream.Position += 48L * skippedDependencies;
                    continue;
                }

                if (!copied.Add(name))
                    throw new InvalidDataException("Duplicate Native animation clip: " + name);

                byte[] metadata = AdaptMetadata(input.ReadBytes(checked((int)metadataSize)));
                input.BaseStream.Position += 8; // Checksum of the original metadata.
                int segmentCount = input.ReadInt32();
                if (segmentCount == 0)
                    throw new InvalidDataException("Native animation clip has no optimized tracks: " + name);

                output.Write(ClipType.ToByteArray());
                output.Write(outputId.ToByteArray());
                if (version == 2)
                    output.Write(assetVersion);
                WriteString(output, "dwdn_lute_" + name);
                output.Write((long)metadata.Length);
                output.Write(metadata);
                output.Write(0L);
                output.Write(segmentCount);

                for (int i = 0; i < segmentCount; i++)
                {
                    long sourceOffset = input.ReadInt64();
                    byte[] descriptor = input.ReadBytes(61);
                    var owner = new byte[16];
                    Buffer.BlockCopy(descriptor, 16, owner, 0, owner.Length);
                    if (new Guid(owner) == originalId)
                        Buffer.BlockCopy(outputId.ToByteArray(), 0, descriptor, 16, owner.Length);
                    segments.Add(new Segment
                    {
                        Offset = sourceOffset,
                        StoredLength = BitConverter.ToInt64(descriptor, 8),
                        OffsetField = memory.Position
                    });

                    output.Write(0L);
                    output.Write(descriptor);
                }

                int dependencyCount = input.ReadInt32();
                output.Write(dependencyCount);
                output.Write(input.ReadBytes(checked(48 * dependencyCount)));
            }

            if (copied.Count != ClipIds.Count)
                throw new InvalidDataException("Native must supply all three DWDN lute source clips.");

            long payloadOffset = memory.Position;
            memory.Position = tableSizeField;
            output.Write(checked((int)(payloadOffset - tableStart)));
            memory.Position = payloadOffset;
            foreach (Segment segment in segments)
            {
                long outputOffset = memory.Position;
                memory.Position = segment.OffsetField;
                output.Write(outputOffset);
                memory.Position = outputOffset;
                input.BaseStream.Position = segment.Offset;
                byte[] payload = input.ReadBytes(checked((int)segment.StoredLength));
                if (payload.LongLength != segment.StoredLength)
                    throw new EndOfStreamException("Truncated Native animation clip track.");
                output.Write(payload);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, memory.ToArray());
                if (File.Exists(destination))
                    File.Replace(temporary, destination, null);
                else
                    File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
'@
}

[DwdnLuteClipPackage]::Build(
    (Resolve-Path -LiteralPath $NativeClips).Path,
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath))
