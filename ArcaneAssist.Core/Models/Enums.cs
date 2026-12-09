namespace ArcaneAssist.Core.Models;

/// <summary>Every logical control that can be produced by keyboard or mouse input.</summary>
public enum ControllerAction
{
    LeftStickUp = 0,
    LeftStickDown = 1,
    LeftStickLeft = 2,
    LeftStickRight = 3,

    Cross = 10,
    Circle = 11,
    Square = 12,
    Triangle = 13,

    L1 = 20,
    R1 = 21,
    L2 = 22,
    R2 = 23,
    L3 = 24,
    R3 = 25,

    DPadUp = 30,
    DPadDown = 31,
    DPadLeft = 32,
    DPadRight = 33,

    Options = 40,
    Share = 41,
    PS = 42,
    Touchpad = 43
}

[Flags]
public enum ControllerButtons : ushort
{
    None = 0,
    Cross = 1 << 0,
    Circle = 1 << 1,
    Square = 1 << 2,
    Triangle = 1 << 3,
    L1 = 1 << 4,
    R1 = 1 << 5,
    L3 = 1 << 6,
    R3 = 1 << 7,
    Options = 1 << 8,
    Share = 1 << 9,
    PS = 1 << 10,
    Touchpad = 1 << 11
}

public enum DPadDirection
{
    None = 0,
    North = 1,
    NorthEast = 2,
    East = 3,
    SouthEast = 4,
    South = 5,
    SouthWest = 6,
    West = 7,
    NorthWest = 8
}

/// <summary>Physical mouse input that can be remapped.</summary>
public enum MouseControl
{
    LeftButton = 0,
    RightButton = 1,
    MiddleButton = 2,
    XButton1 = 3,
    XButton2 = 4,
    WheelUp = 5,
    WheelDown = 6
}

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

public enum HotkeyAction
{
    Activate = 0,
    Deactivate = 1
}

public enum VirtualControllerType
{
    DualShock4 = 0,
    Xbox360 = 1
}

public enum EmulationState
{
    Inactive = 0,
    Starting = 1,
    Active = 2,
    Stopping = 3,
    Recovering = 4,
    Error = 5
}

public enum AppTheme
{
    Arcane = 0,
    Amoled = 1
}
