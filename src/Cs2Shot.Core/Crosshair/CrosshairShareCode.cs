using System.Numerics;
using System.Text.RegularExpressions;

namespace Cs2Shot.Core.Crosshair;

/// <summary>
/// Encodes and decodes CS:GO / CS2 crosshair share codes ("CSGO-xxxxx-xxxxx-xxxxx-xxxxx-xxxxx"),
/// supporting legacy-v1 (CS:GO + classic CS2), legacy-v3, and legacy-v4 (pixel-based CS2 Sept 2026+).
/// Base-57 digits are encoded least-significant character first.
/// </summary>
public static partial class CrosshairShareCode
{
    private const string Dictionary = "ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789";
    private const int PayloadByteLength = 18;

    public static CrosshairConfig Decode(string shareCode)
    {
        var trimmed = shareCode.Trim();
        if (!LegacyPattern().IsMatch(trimmed))
        {
            throw new FormatException(
                $"Unsupported or invalid crosshair share code '{shareCode}'. Expected 'CSGO-xxxxx-xxxxx-xxxxx-xxxxx-xxxxx'.");
        }

        var code = trimmed[5..].Replace("-", string.Empty, StringComparison.Ordinal);
        var bytes = DecodeBase57LeastSignificantFirst(code, PayloadByteLength);

        var expectedChecksum = bytes[0];
        var computedChecksum = ComputeChecksum(bytes);
        if (expectedChecksum != computedChecksum)
        {
            throw new FormatException(
                $"Crosshair share code checksum mismatch (expected 0x{expectedChecksum:X2}, got 0x{computedChecksum:X2}).");
        }

        return bytes[1] switch
        {
            1 => DecodeLegacyV1(bytes),
            3 => DecodePixelCrosshair(bytes, isV4: false),
            4 => DecodePixelCrosshair(bytes, isV4: true),
            _ => throw new FormatException($"Unsupported crosshair share code version byte: {bytes[1]}.")
        };
    }

    public static string Encode(CrosshairConfig config)
    {
        var bytes = new byte[PayloadByteLength];
        bytes[1] = 0x01;
        bytes[2] = unchecked((byte)(sbyte)System.Math.Clamp(MathF.Round(config.Gap * 10.0f), -128, 127));
        bytes[3] = (byte)System.Math.Clamp(MathF.Round(config.OutlineThickness * 2.0f), 0, 255);
        bytes[4] = config.ColorR;
        bytes[5] = config.ColorG;
        bytes[6] = config.ColorB;
        bytes[7] = config.Alpha;
        bytes[8] = (byte)(config.FollowRecoil ? 0x80 : 0x00);
        bytes[9] = unchecked((byte)(sbyte)System.Math.Clamp(MathF.Round(config.FixedCrosshairGap * 10.0f), -128, 127));
        bytes[10] = (byte)((config.ColorIndex & 0b0000_0111) | (config.DrawOutline ? 0b0000_1000 : 0));
        bytes[12] = (byte)System.Math.Clamp(MathF.Round(config.Thickness * 10.0f), 0, 255);

        byte flags = (byte)(((int)config.Style & 0b0000_0111) << 1);
        if (config.Dot) flags |= 0b0001_0000;
        if (config.UseWeaponValue) flags |= 0b0010_0000;
        if (config.UseAlpha) flags |= 0b0100_0000;
        if (config.TStyle) flags |= 0b1000_0000;
        bytes[13] = flags;
        bytes[14] = (byte)System.Math.Clamp(MathF.Round(config.Size * 10.0f), 0, 255);

        bytes[0] = ComputeChecksum(bytes);

        var encoded = EncodeBase57LeastSignificantFirst(bytes, 25);
        return $"CSGO-{encoded[0..5]}-{encoded[5..10]}-{encoded[10..15]}-{encoded[15..20]}-{encoded[20..25]}";
    }

    private static CrosshairConfig DecodeLegacyV1(byte[] bytes)
    {
        var flags = bytes[13];
        return new CrosshairConfig
        {
            Gap = unchecked((sbyte)bytes[2]) / 10.0f,
            OutlineThickness = bytes[3] / 2.0f,
            ColorR = bytes[4],
            ColorG = bytes[5],
            ColorB = bytes[6],
            Alpha = bytes[7],
            FollowRecoil = ((bytes[8] >> 4) & 8) == 8,
            FixedCrosshairGap = unchecked((sbyte)bytes[9]) / 10.0f,
            ColorIndex = bytes[10] & 0b0000_0111,
            DrawOutline = (bytes[10] & 0b0000_1000) != 0,
            Thickness = bytes[12] / 10.0f,
            Dot = ((flags >> 4) & 1) == 1,
            UseWeaponValue = ((flags >> 4) & 2) == 2,
            UseAlpha = ((flags >> 4) & 4) == 4,
            TStyle = ((flags >> 4) & 8) == 8,
            Style = (CrosshairStyle)((flags & 0x0F) >> 1),
            Size = bytes[14] / 10.0f
        };
    }

    private static CrosshairConfig DecodePixelCrosshair(byte[] bytes, bool isV4)
    {
        var bits = bytes[10] | (bytes[11] << 8) | (bytes[12] << 16) | (bytes[13] << 24);
        var drawOutline = isV4 ? ((bytes[13] >> 4) & 3) != 0 : (bytes[2] & 0x20) == 0x20;
        var screenHeight = bytes[14] | (bytes[15] << 8);

        return new CrosshairConfig
        {
            Style = (CrosshairStyle)(bytes[2] & 0x0F),
            FollowRecoil = (bytes[2] & 0x10) == 0x10,
            DrawOutline = drawOutline,
            OutlineThickness = drawOutline ? 1.0f : 0.0f,
            Dot = (bytes[2] & 0x40) == 0x40,
            TStyle = (bytes[2] & 0x80) == 0x80,
            ColorIndex = 5, // explicit RGB
            ColorR = bytes[3],
            ColorG = bytes[4],
            ColorB = bytes[5],
            Alpha = bytes[6],
            UseAlpha = true,
            Gap = bytes[7],
            Size = bytes[8] * 0.5f,
            Thickness = (bits >> 23) & 0x1F,
            ReferenceScreenHeight = screenHeight > 0 ? screenHeight : 1080
        };
    }

    private static byte ComputeChecksum(byte[] bytes)
    {
        var sum = 0;
        for (var i = 1; i < bytes.Length; i++)
        {
            sum += bytes[i];
        }
        return (byte)(sum & 0xFF);
    }

    private static byte[] DecodeBase57LeastSignificantFirst(string code, int byteLength)
    {
        var big = BigInteger.Zero;
        for (var i = code.Length - 1; i >= 0; i--)
        {
            var idx = Dictionary.IndexOf(code[i]);
            if (idx < 0)
            {
                throw new FormatException($"Invalid base-57 character '{code[i]}' in crosshair share code.");
            }
            big = big * Dictionary.Length + idx;
        }

        var raw = big.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (raw.Length == byteLength)
        {
            return raw;
        }

        var result = new byte[byteLength];
        if (raw.Length < byteLength)
        {
            Array.Copy(raw, 0, result, byteLength - raw.Length, raw.Length);
        }
        else
        {
            Array.Copy(raw, raw.Length - byteLength, result, 0, byteLength);
        }
        return result;
    }

    private static string EncodeBase57LeastSignificantFirst(byte[] bytes, int charCount)
    {
        var big = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
        var chars = new char[charCount];
        for (var i = 0; i < charCount; i++)
        {
            big = BigInteger.DivRem(big, Dictionary.Length, out var rem);
            chars[i] = Dictionary[(int)rem];
        }
        return new string(chars);
    }

    [GeneratedRegex(@"^CSGO(-[A-Za-z2-9]{5}){5}$")]
    private static partial Regex LegacyPattern();
}
