using System.Buffers.Binary;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Cs2Shot.Core.Crosshair;

/// <summary>
/// Encodes and decodes the current CS2 crosshair share-code format:
/// "CS" followed by 44 least-significant-digit-first base-57 characters.
/// </summary>
public static partial class CrosshairShareCode
{
    private const string Dictionary = "ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789";
    private const int PayloadByteLength = 32;
    private const int EncodedBodyLength = 44;

    public static CrosshairConfig Decode(string shareCode)
    {
        ArgumentNullException.ThrowIfNull(shareCode);

        var trimmed = shareCode.Trim();
        if (!CurrentPattern().IsMatch(trimmed))
        {
            throw new FormatException(
                $"Unsupported or invalid crosshair share code '{shareCode}'. Expected 'CS' followed by {EncodedBodyLength} base-57 characters.");
        }

        var bytes = DecodeBase57LeastSignificantFirst(trimmed[2..], PayloadByteLength);
        if (bytes[1] != 1)
        {
            throw new FormatException($"Unsupported crosshair share code version byte: {bytes[1]}.");
        }

        var expectedChecksum = bytes[0];
        var computedChecksum = ComputeChecksum(bytes);
        if (expectedChecksum != computedChecksum)
        {
            throw new FormatException(
                $"Crosshair share code checksum mismatch (expected 0x{expectedChecksum:X2}, got 0x{computedChecksum:X2}).");
        }

        // Match CS2's normalization of decoded payloads.
        var screenHeight = System.Math.Max(BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2, 2)), (ushort)240);
        bytes[2] = (byte)screenHeight;
        bytes[3] = (byte)(screenHeight >> 8);
        bytes[4] = (byte)((bytes[4] & 0xE0) | System.Math.Min(bytes[4] & 0x1F, 9));
        bytes[13] = (byte)(System.Math.Min(bytes[13] & 0x3F, 32) | (System.Math.Min(bytes[13] >> 6, 2) << 6));

        var gap = System.Math.Clamp(
            BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(14, 2)),
            (short)-3840,
            (short)3840);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(14, 2), gap);

        var dynamicOptions = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(18, 4));
        dynamicOptions = (dynamicOptions & 0xF0000000)
            | ClampPackedField(dynamicOptions, 0, 0x7F)
            | (ClampPackedField(dynamicOptions, 7, 100) << 7)
            | (ClampPackedField(dynamicOptions, 14, 70) << 14)
            | (ClampPackedField(dynamicOptions, 21, 100) << 21);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(18, 4), dynamicOptions);
        bytes[22] = System.Math.Min(bytes[22], (byte)190);

        var outlineMode = bytes[13] >> 6;
        return new CrosshairConfig
        {
            ReferenceScreenHeight = screenHeight,
            Style = (CrosshairStyle)(bytes[4] & 0x1F),
            FollowRecoil = (bytes[4] & 0x20) != 0,
            Dot = (bytes[4] & 0x40) != 0,
            TStyle = (bytes[4] & 0x80) != 0,
            DrawOutline = outlineMode != 0,
            OutlineThickness = outlineMode switch
            {
                0 => 0.0f,
                1 => 1.0f,
                _ => 0.5f
            },
            ColorIndex = 5,
            ColorR = bytes[5],
            ColorG = bytes[6],
            ColorB = bytes[7],
            Alpha = bytes[8],
            SniperWidth = System.Math.Max(1, (int)MathF.Round(0.1f + bytes[22] * 0.01f)),
            UseAlpha = true,
            Thickness = bytes[13] & 0x3F,
            Gap = gap,
            Size = bytes[16] * 0.5f
        };
    }

    public static string Encode(CrosshairConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var bytes = new byte[PayloadByteLength];
        bytes[1] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(
            bytes.AsSpan(2, 2),
            (ushort)System.Math.Clamp(config.ReferenceScreenHeight, 240, ushort.MaxValue));

        var style = System.Math.Clamp((int)config.Style, 0, 9);
        bytes[4] = (byte)style;
        if (config.FollowRecoil) bytes[4] |= 0x20;
        if (config.Dot) bytes[4] |= 0x40;
        if (config.TStyle) bytes[4] |= 0x80;

        // CS2 stores both the crosshair and outline RGBA values in the payload.
        var (red, green, blue) = config.EffectiveRgb();
        bytes[5] = red;
        bytes[6] = green;
        bytes[7] = blue;
        bytes[8] = config.UseAlpha ? config.Alpha : (byte)255;
        bytes[9] = 0;
        bytes[10] = 0;
        bytes[11] = 0;
        bytes[12] = 255;

        var outlineMode = !config.DrawOutline ? 0 : config.OutlineThickness < 0.75f ? 2 : 1;
        var thickness = ToClampedByte(config.Thickness, 0, 32);
        bytes[13] = (byte)(thickness | (outlineMode << 6));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(14, 2), (short)ToClampedInt(config.Gap, -3840, 3840));
        bytes[16] = ToClampedByte(config.Size * 2.0f, 0, 255);
        bytes[22] = ToClampedByte((config.SniperWidth - 0.1f) * 100.0f, 0, 190);

        // The remaining newer CS2-only dynamic settings are not represented in CrosshairConfig.
        // Their zero values are valid and are normalized by the game decoder.
        bytes[0] = ComputeChecksum(bytes);
        var encoded = EncodeBase57LeastSignificantFirst(bytes, EncodedBodyLength);
        return $"CS{encoded}";
    }

    private static uint ClampPackedField(uint value, int shift, uint maximum)
    {
        var field = (value >> shift) & 0x7F;
        return System.Math.Min(field, maximum);
    }

    private static int ToClampedInt(float value, int minimum, int maximum)
    {
        if (!float.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Crosshair values must be finite.");
        }

        return (int)System.Math.Clamp(MathF.Round(value), minimum, maximum);
    }

    private static byte ToClampedByte(float value, int minimum, int maximum) =>
        (byte)ToClampedInt(value, minimum, maximum);

    private static byte ComputeChecksum(byte[] bytes)
    {
        var sum = 0;
        for (var i = 1; i < bytes.Length; i++)
        {
            sum += bytes[i];
        }

        return (byte)sum;
    }

    private static byte[] DecodeBase57LeastSignificantFirst(string code, int byteLength)
    {
        var value = BigInteger.Zero;
        foreach (var character in code.Reverse())
        {
            var digit = Dictionary.IndexOf(character);
            if (digit < 0)
            {
                throw new FormatException($"Invalid base-57 character '{character}' in crosshair share code.");
            }

            value = (value * Dictionary.Length) + digit;
        }

        var raw = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (raw.Length > byteLength)
        {
            throw new FormatException("Crosshair share code value exceeds its 32-byte payload.");
        }

        var result = new byte[byteLength];
        raw.CopyTo(result, byteLength - raw.Length);
        return result;
    }

    private static string EncodeBase57LeastSignificantFirst(byte[] bytes, int charCount)
    {
        var value = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
        var characters = new char[charCount];
        for (var i = 0; i < charCount; i++)
        {
            value = BigInteger.DivRem(value, Dictionary.Length, out var remainder);
            characters[i] = Dictionary[(int)remainder];
        }

        if (!value.IsZero)
        {
            throw new InvalidOperationException("Crosshair payload does not fit in the CS2 share-code format.");
        }

        return new string(characters);
    }

    [GeneratedRegex(@"^CS[ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789]{44}$")]
    private static partial Regex CurrentPattern();
}
