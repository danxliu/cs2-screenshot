using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Cs2Shot.Core.Models;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class SmokeVoxelDecoderTests
{
    [Fact]
    public void Decode_EmptyNullOrTruncatedPayloads_ReturnsEmptySafely()
    {
        var det = new Vector3(100f, -200f, 50f);

        Assert.Empty(SmokeVoxelDecoder.Decode(null!, det));
        Assert.Empty(SmokeVoxelDecoder.Decode(Array.Empty<byte>(), det));
        Assert.Empty(SmokeVoxelDecoder.Decode(new byte[] { 0x00, 0x00, 0x10 }, det));

        // Frame header claims 100 bytes, but payload is truncated.
        Assert.Empty(SmokeVoxelDecoder.Decode(new byte[] { 0x00, 0x00, 100, 0x00, 0x00, 0x03, 0x01 }, det));

        // Invalid voxelSize / non-finite detonation position.
        var valid = BuildSyntheticPayload((16, 16, 16, 5));
        Assert.Empty(SmokeVoxelDecoder.Decode(valid, det, voxelSize: 0f));
        Assert.Empty(SmokeVoxelDecoder.Decode(valid, new Vector3(float.NaN, 0f, 0f)));
    }

    [Fact]
    public void Decode_SyntheticValidPayload_ReturnsExpectedCoordinatesAndCenteredWorldPositions()
    {
        var detonation = new Vector3(-100f, 250f, 40f);
        var payload = BuildSyntheticPayload(
            (16, 16, 16, 5),
            (18, 15, 19, 5),
            (14, 16, 16, 0));

        var decoded = SmokeVoxelDecoder.Decode(payload, detonation, voxelSize: 20f);

        Assert.Equal(3, decoded.Count);

        Assert.Equal(16, decoded[0].X);
        Assert.Equal(16, decoded[0].Y);
        Assert.Equal(16, decoded[0].Z);
        Assert.Equal(1f, decoded[0].Density);
        Assert.Equal(detonation, decoded[0].WorldPosition);

        Assert.Equal(18, decoded[1].X);
        Assert.Equal(15, decoded[1].Y);
        Assert.Equal(19, decoded[1].Z);
        Assert.Equal(1f, decoded[1].Density);
        Assert.Equal(detonation + new Vector3(40f, -20f, 60f), decoded[1].WorldPosition);

        Assert.Equal(14, decoded[2].X);
        Assert.Equal(16, decoded[2].Y);
        Assert.Equal(16, decoded[2].Z);
        Assert.Equal(0.4f, decoded[2].Density);
        Assert.Equal(detonation + new Vector3(-40f, 0f, 0f), decoded[2].WorldPosition);
    }

    [Fact]
    public void Decode_Snapshot17700IfPresent_ReturnsNonEmptyInBoundsVoxels()
    {
        var snapshotPath = FindSnapshotPath("tmp", "snapshot17700.json");
        if (snapshotPath is null)
        {
            return;
        }

        var json = File.ReadAllText(snapshotPath);
        using var doc = JsonDocument.Parse(json);
        var smokes = doc.RootElement.GetProperty("Utility").GetProperty("Smokes");
        Assert.True(smokes.GetArrayLength() > 0);

        var smoke = smokes[0];
        var detElem = smoke.GetProperty("DetonationPosition");
        var detonation = new Vector3(
            detElem.GetProperty("X").GetSingle(),
            detElem.GetProperty("Y").GetSingle(),
            detElem.GetProperty("Z").GetSingle());

        var voxelElement = smoke.GetProperty("VoxelData");
        var bytes = new byte[voxelElement.GetArrayLength()];
        var index = 0;
        foreach (var item in voxelElement.EnumerateArray())
        {
            bytes[index++] = item.GetByte();
        }

        var decoded = SmokeVoxelDecoder.Decode(bytes, detonation);
        Assert.NotEmpty(decoded);
        Assert.All(decoded, v =>
        {
            Assert.InRange(v.X, 0, 31);
            Assert.InRange(v.Y, 0, 31);
            Assert.InRange(v.Z, 0, 31);
            Assert.InRange(v.Density, 0.01f, 1f);
        });
    }

    private static byte[] BuildSyntheticPayload(params (byte X, byte Y, byte Z, byte State)[] voxels)
    {
        var frameLength = 3 + (voxels.Length * 8) + 1;
        var buffer = new byte[4 + frameLength];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(0, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(2, 2), (ushort)frameLength);

        buffer[4] = 0x00;
        buffer[5] = 0x03;
        buffer[6] = (byte)voxels.Length;

        for (var i = 0; i < voxels.Length; i++)
        {
            var rec = buffer.AsSpan(7 + (i * 8), 8);
            rec[0] = voxels[i].X;
            rec[1] = voxels[i].Y;
            rec[2] = voxels[i].Z;
            rec[3] = voxels[i].State;
        }

        return buffer;
    }

    private static string? FindSnapshotPath(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
