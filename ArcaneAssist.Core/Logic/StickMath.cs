using ArcaneAssist.Core.Models;

namespace ArcaneAssist.Core.Logic;

public static class StickMath
{
    /// <summary>Computes a normalised left-stick vector from four digital directions.</summary>
    public static (double X, double Y) FromDigital(bool up, bool down, bool left, bool right)
    {
        double x = (right ? 1 : 0) - (left ? 1 : 0);
        double y = (down ? 1 : 0) - (up ? 1 : 0);

        if (x != 0 && y != 0)
        {
            const double inverseDiagonal = 0.7071067811865476;
            x *= inverseDiagonal;
            y *= inverseDiagonal;
        }

        return (x, y);
    }

    public static byte ToByte(double normalised)
    {
        normalised = Math.Clamp(normalised, -1.0, 1.0);
        return (byte)Math.Clamp((int)Math.Round(128.0 + normalised * 127.0), 0, 255);
    }

    public static DPadDirection ToDPad(bool up, bool down, bool left, bool right)
    {
        if (up && right) return DPadDirection.NorthEast;
        if (up && left) return DPadDirection.NorthWest;
        if (down && right) return DPadDirection.SouthEast;
        if (down && left) return DPadDirection.SouthWest;
        if (up) return DPadDirection.North;
        if (down) return DPadDirection.South;
        if (left) return DPadDirection.West;
        if (right) return DPadDirection.East;
        return DPadDirection.None;
    }
}
