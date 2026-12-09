namespace ArcaneAssist.Core.Models;

public sealed record HotkeyBinding(HotkeyModifiers Modifiers, int VirtualKey)
{
    public static HotkeyBinding PageDown { get; } = new(HotkeyModifiers.None, 0x22);
    public static HotkeyBinding PageUp { get; } = new(HotkeyModifiers.None, 0x21);
}

public sealed class HotkeySettings
{
    public HotkeyBinding Activate { get; set; } = HotkeyBinding.PageDown;
    public HotkeyBinding Deactivate { get; set; } = HotkeyBinding.PageUp;

    public HotkeySettings Clone() => new()
    {
        Activate = Activate with { },
        Deactivate = Deactivate with { }
    };

    public bool ConflictsWith(HotkeyBinding binding) =>
        binding.VirtualKey != 0 &&
        (binding.VirtualKey == Activate.VirtualKey || binding.VirtualKey == Deactivate.VirtualKey);
}
