using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Cs2Shot.Core.Models;

namespace Cs2Shot.Core.Math;

public static partial class Source2CameraMath
{
    public const float StandingEyeHeight = 64.0f;
    public const float CrouchingEyeHeight = 46.0f;
    public const float DefaultHorizontalFovAt4By3 = 90.0f;

    public static float EyeHeightOffset(PlayerStance stance, float duckAmount = 0.0f)
    {
        if (duckAmount > 0.0f)
        {
            var clamped = System.Math.Clamp(duckAmount, 0.0f, 1.0f);
            return StandingEyeHeight - (StandingEyeHeight - CrouchingEyeHeight) * clamped;
        }

        return stance == PlayerStance.Crouching ? CrouchingEyeHeight : StandingEyeHeight;
    }

    public static Vector3 ComputeEyePosition(CameraSpec camera)
    {
        if (camera.Origin == PositionOrigin.Eye)
        {
            return camera.Position;
        }

        return camera.Position + new Vector3(0.0f, 0.0f, EyeHeightOffset(camera.Stance, camera.DuckAmount));
    }

    /// <summary>
    /// Converts CS2's 4:3 reference horizontal FOV (default 90 deg) to vertical FOV in degrees.
    /// Result is constant across aspect ratios: ~73.7398 deg vertical (~106.26 deg horizontal at 16:9).
    /// </summary>
    public static float HorizontalFovAt4By3ToVertical(float horizontalFovDeg = DefaultHorizontalFovAt4By3)
    {
        var halfRad = horizontalFovDeg * 0.5f * (MathF.PI / 180.0f);
        return 2.0f * MathF.Atan(MathF.Tan(halfRad) * (3.0f / 4.0f)) * (180.0f / MathF.PI);
    }

    public static float VerticalToHorizontalFov(float verticalFovDeg, float aspectRatio)
    {
        var halfRad = verticalFovDeg * 0.5f * (MathF.PI / 180.0f);
        return 2.0f * MathF.Atan(MathF.Tan(halfRad) * aspectRatio) * (180.0f / MathF.PI);
    }

    public static float EffectiveVerticalFov(CameraSpec camera, ViewmodelSpec viewmodel)
    {
        if (camera.VerticalFov.HasValue)
        {
            return camera.VerticalFov.Value;
        }

        if (viewmodel.IsScopedRifle && viewmodel.ZoomLevel > 0)
        {
            var scopedHoriz43 = viewmodel.ZoomLevel switch
            {
                1 => viewmodel.Item.Equals("weapon_awp", StringComparison.OrdinalIgnoreCase) ? 40.0f : 40.0f,
                2 => viewmodel.Item.Equals("weapon_awp", StringComparison.OrdinalIgnoreCase) ? 10.0f : 15.0f,
                _ => DefaultHorizontalFovAt4By3
            };
            return HorizontalFovAt4By3ToVertical(scopedHoriz43);
        }

        return HorizontalFovAt4By3ToVertical(DefaultHorizontalFovAt4By3);
    }

    /// <summary>
    /// Computes Source 2 right-handed Z-up basis vectors from CS2 Euler angles (degrees).
    /// Pitch: +down / -up. Yaw: counter-clockwise around +Z (0 = +X, 90 = +Y). Roll: CW around forward.
    /// </summary>
    public static (Vector3 Forward, Vector3 Right, Vector3 Up) AngleVectors(float pitchDeg, float yawDeg, float rollDeg = 0.0f)
    {
        var p = pitchDeg * (MathF.PI / 180.0f);
        var y = yawDeg * (MathF.PI / 180.0f);
        var r = rollDeg * (MathF.PI / 180.0f);

        var sp = MathF.Sin(p);
        var cp = MathF.Cos(p);
        var sy = MathF.Sin(y);
        var cy = MathF.Cos(y);
        var sr = MathF.Sin(r);
        var cr = MathF.Cos(r);

        var forward = new Vector3(cp * cy, cp * sy, -sp);
        var right = new Vector3(
            -sr * sp * cy + cr * sy,
            -sr * sp * sy - cr * cy,
            -sr * cp);
        var up = new Vector3(
            cr * sp * cy + sr * sy,
            cr * sp * sy - sr * cy,
            cr * cp);

        return (Vector3.Normalize(forward), Vector3.Normalize(right), Vector3.Normalize(up));
    }

    /// <summary>
    /// Parses a CS2 console string such as:
    /// "setpos_exact -1168.0 -904.0 -104.0; setang_exact -18.4 42.1 0.0"
    /// or "setpos 1 2 3;setang 4 5 6".
    /// </summary>
    public static bool TryParseSetPosCommand(string input, out Vector3 position, out float pitch, out float yaw, out float roll, out bool isExact)
    {
        position = Vector3.Zero;
        pitch = yaw = roll = 0.0f;
        isExact = false;

        var posMatch = SetPosRegex().Match(input);
        if (!posMatch.Success)
        {
            return false;
        }

        isExact = posMatch.Groups["exact"].Success;
        if (!TryParseFloat(posMatch.Groups["x"].Value, out var x)
            || !TryParseFloat(posMatch.Groups["y"].Value, out var y)
            || !TryParseFloat(posMatch.Groups["z"].Value, out var z))
        {
            return false;
        }

        position = new Vector3(x, y, z);

        var angMatch = SetAngRegex().Match(input);
        if (angMatch.Success)
        {
            TryParseFloat(angMatch.Groups["p"].Value, out pitch);
            TryParseFloat(angMatch.Groups["y"].Value, out yaw);
            TryParseFloat(angMatch.Groups["r"].Value, out roll);
        }

        return true;
    }

    public static bool TryParseVector3(string input, out Vector3 value)
    {
        value = Vector3.Zero;
        var parts = input.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 3)
        {
            return false;
        }

        if (!TryParseFloat(parts[0], out var x)
            || !TryParseFloat(parts[1], out var y)
            || !TryParseFloat(parts[2], out var z))
        {
            return false;
        }

        value = new Vector3(x, y, z);
        return true;
    }

    private static bool TryParseFloat(string s, out float value) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    [GeneratedRegex(@"setpos(?<exact>_exact)?\s+(?<x>-?\d+(?:\.\d+)?)\s+(?<y>-?\d+(?:\.\d+)?)\s+(?<z>-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex SetPosRegex();

    [GeneratedRegex(@"setang(?:_exact)?\s+(?<p>-?\d+(?:\.\d+)?)\s+(?<y>-?\d+(?:\.\d+)?)(?:\s+(?<r>-?\d+(?:\.\d+)?))?", RegexOptions.IgnoreCase)]
    private static partial Regex SetAngRegex();
}
