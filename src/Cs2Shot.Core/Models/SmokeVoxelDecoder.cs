using System.Buffers.Binary;
using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>A single decoded smoke voxel in 32x32x32 grid coordinates and world space.</summary>
public readonly record struct DecodedSmokeVoxel(int X, int Y, int Z, float Density, Vector3 WorldPosition);

/// <summary>
/// Decodes CS2 <c>m_VoxelFrameData</c> byte streams into 3D voxel coordinates and world positions.
/// </summary>
public static class SmokeVoxelDecoder
{
    private const int GridSize = 32;
    private const float GridCenter = 16f;
    private const int FrameHeaderSize = 4;
    private const int VoxelRecordSize = 8;
    private const byte InitialVoxelsFlag = 0x01;

    /// <summary>
    /// Decodes <paramref name="voxelData"/> into world-space voxels relative to <paramref name="detonationPosition"/>.
    /// Returns an empty list for null, empty, truncated, or unrecognized payloads.
    /// </summary>
    public static IReadOnlyList<DecodedSmokeVoxel> Decode(
        IReadOnlyList<byte> voxelData,
        Vector3 detonationPosition,
        float voxelSize = 20f)
    {
        if (voxelData is null || voxelData.Count < FrameHeaderSize + 3)
        {
            return Array.Empty<DecodedSmokeVoxel>();
        }

        if (!float.IsFinite(voxelSize) || voxelSize <= 0f || !IsFinite(detonationPosition))
        {
            return Array.Empty<DecodedSmokeVoxel>();
        }

        var bytes = voxelData as byte[] ?? ToByteArray(voxelData);
        var span = bytes.AsSpan();
        var results = new List<DecodedSmokeVoxel>();

        var offset = 0;
        while (offset + FrameHeaderSize <= span.Length)
        {
            var frameLength = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(offset + 2, 2));
            offset += FrameHeaderSize;

            if (frameLength == 0 || offset + frameLength > span.Length)
            {
                break;
            }

            var frame = span.Slice(offset, frameLength);
            offset += frameLength;

            if (frame.Length >= 3 && (frame[1] & InitialVoxelsFlag) != 0)
            {
                int count = frame[2];
                if (3 + (count * VoxelRecordSize) > frame.Length)
                {
                    break;
                }

                for (var i = 0; i < count; i++)
                {
                    var record = frame.Slice(3 + (i * VoxelRecordSize), VoxelRecordSize);
                    int x = record[0];
                    int y = record[1];
                    int z = record[2];
                    if (x >= GridSize || y >= GridSize || z >= GridSize)
                    {
                        continue;
                    }

                    var state = record[3];
                    var density = state > 0 ? System.Math.Clamp(state / 5f, 0.25f, 1f) : 0.4f;
                    var worldPosition = detonationPosition + new Vector3(
                        (x - GridCenter) * voxelSize,
                        (y - GridCenter) * voxelSize,
                        (z - GridCenter) * voxelSize);

                    results.Add(new DecodedSmokeVoxel(x, y, z, density, worldPosition));
                }
            }
        }

        return results;
    }

    private static byte[] ToByteArray(IReadOnlyList<byte> source)
    {
        var copy = new byte[source.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = source[i];
        }

        return copy;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
