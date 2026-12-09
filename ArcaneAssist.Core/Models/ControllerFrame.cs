namespace ArcaneAssist.Core.Models;

/// <summary>
/// Immutable snapshot of the virtual controller. Axes use the native DualShock 4 byte range:
/// 0 = minimum, 128 = centre, 255 = maximum.
/// </summary>
public readonly record struct ControllerFrame(
    ControllerButtons Buttons,
    byte LeftX,
    byte LeftY,
    byte RightX,
    byte RightY,
    byte LeftTrigger,
    byte RightTrigger,
    DPadDirection DPad)
{
    public static ControllerFrame Neutral { get; } = new(
        ControllerButtons.None,
        128,
        128,
        128,
        128,
        0,
        0,
        DPadDirection.None);

    public bool Has(ControllerButtons button) => (Buttons & button) == button;

    public double LeftXAxis => (LeftX - 128) / 127.0;
    public double LeftYAxis => (LeftY - 128) / 127.0;
    public double RightXAxis => (RightX - 128) / 127.0;
    public double RightYAxis => (RightY - 128) / 127.0;

    public bool DPadUp => DPad is DPadDirection.North or DPadDirection.NorthEast or DPadDirection.NorthWest;
    public bool DPadDown => DPad is DPadDirection.South or DPadDirection.SouthEast or DPadDirection.SouthWest;
    public bool DPadLeft => DPad is DPadDirection.West or DPadDirection.NorthWest or DPadDirection.SouthWest;
    public bool DPadRight => DPad is DPadDirection.East or DPadDirection.NorthEast or DPadDirection.SouthEast;
}
