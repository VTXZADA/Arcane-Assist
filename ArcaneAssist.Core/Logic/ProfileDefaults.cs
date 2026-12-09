using ArcaneAssist.Core.Models;

namespace ArcaneAssist.Core.Logic;

public static class ProfileDefaults
{
    public const int VkBack = 0x08;
    public const int VkTab = 0x09;
    public const int VkReturn = 0x0D;
    public const int VkEscape = 0x1B;
    public const int VkSpace = 0x20;
    public const int VkPageUp = 0x21;
    public const int VkPageDown = 0x22;
    public const int VkLeft = 0x25;
    public const int VkUp = 0x26;
    public const int VkRight = 0x27;
    public const int VkDown = 0x28;
    public const int VkHome = 0x24;
    public const int VkCapsLock = 0x14;

    public static Profile Create(string name = "Perfil Padrão")
    {
        var profile = new Profile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            KeyboardBindings = CreateKeyboardBindings(),
            MouseBindings = CreateMouseBindings(),
            Mouse = new MouseSettings(),
            Hotkeys = new HotkeySettings()
        };
        return profile.Normalize();
    }

    public static Dictionary<ControllerAction, int?> CreateKeyboardBindings() => new()
    {
        [ControllerAction.LeftStickUp] = 0x57,    // W
        [ControllerAction.LeftStickDown] = 0x53,  // S
        [ControllerAction.LeftStickLeft] = 0x41,  // A
        [ControllerAction.LeftStickRight] = 0x44, // D

        [ControllerAction.Cross] = VkSpace,
        [ControllerAction.Square] = 0x46,         // F
        [ControllerAction.Triangle] = 0x45,       // E
        [ControllerAction.Circle] = 0x51,         // Q

        [ControllerAction.DPadUp] = VkUp,
        [ControllerAction.DPadDown] = VkDown,
        [ControllerAction.DPadLeft] = VkLeft,
        [ControllerAction.DPadRight] = VkRight,

        [ControllerAction.R1] = 0x52,             // R
        [ControllerAction.R2] = 0x54,             // T
        [ControllerAction.L1] = 0x47,             // G
        [ControllerAction.L2] = VkCapsLock,

        [ControllerAction.L3] = 0x5A,             // Z
        [ControllerAction.R3] = 0x58,             // X

        [ControllerAction.Options] = VkReturn,
        [ControllerAction.Share] = VkBack,
        [ControllerAction.PS] = VkHome,
        [ControllerAction.Touchpad] = VkTab
    };

    public static Dictionary<MouseControl, ControllerAction?> CreateMouseBindings() => new()
    {
        [MouseControl.LeftButton] = ControllerAction.R2,
        [MouseControl.RightButton] = ControllerAction.L2,
        [MouseControl.XButton1] = ControllerAction.R1,
        [MouseControl.XButton2] = ControllerAction.L1,
        [MouseControl.MiddleButton] = ControllerAction.R3,
        [MouseControl.WheelUp] = ControllerAction.DPadUp,
        [MouseControl.WheelDown] = ControllerAction.DPadDown
    };

    public static void RestoreKeyboard(Profile profile)
    {
        profile.KeyboardBindings = CreateKeyboardBindings();
    }

    public static void RestoreMouseBindings(Profile profile)
    {
        profile.MouseBindings = CreateMouseBindings();
    }

    public static void RestoreMouseSettings(Profile profile)
    {
        profile.Mouse = new MouseSettings();
    }
}
