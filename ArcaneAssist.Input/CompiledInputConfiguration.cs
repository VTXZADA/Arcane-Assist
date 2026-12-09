using ArcaneAssist.Core.Models;

namespace ArcaneAssist.Input;

internal sealed class CompiledInputConfiguration
{
    private CompiledInputConfiguration()
    {
    }

    public required Dictionary<ControllerAction, int?> KeyboardBindings { get; init; }
    public required HashSet<int> SuppressedVirtualKeys { get; init; }
    public required Dictionary<ControllerAction, MouseControl[]> MouseControlsByAction { get; init; }
    public required HashSet<MouseControl> MappedMouseControls { get; init; }
    public required MouseSettings Mouse { get; init; }
    public required HotkeyBinding ActivateHotkey { get; init; }
    public required HotkeyBinding DeactivateHotkey { get; init; }

    public static CompiledInputConfiguration Compile(Profile profile)
    {
        profile.Normalize();

        var keyboard = new Dictionary<ControllerAction, int?>(profile.KeyboardBindings);
        var suppressed = new HashSet<int>();
        foreach (var value in keyboard.Values)
        {
            if (value is > 0) suppressed.Add(value.Value);
        }

        var byAction = new Dictionary<ControllerAction, List<MouseControl>>();
        var mappedControls = new HashSet<MouseControl>();
        foreach (var pair in profile.MouseBindings)
        {
            if (pair.Value is null) continue;
            if (pair.Value is ControllerAction.LeftStickUp or ControllerAction.LeftStickDown
                or ControllerAction.LeftStickLeft or ControllerAction.LeftStickRight) continue;

            if (!byAction.TryGetValue(pair.Value.Value, out var list))
            {
                list = new List<MouseControl>(1);
                byAction[pair.Value.Value] = list;
            }
            list.Add(pair.Key);
            mappedControls.Add(pair.Key);
        }

        return new CompiledInputConfiguration
        {
            KeyboardBindings = keyboard,
            SuppressedVirtualKeys = suppressed,
            MouseControlsByAction = byAction.ToDictionary(p => p.Key, p => p.Value.ToArray()),
            MappedMouseControls = mappedControls,
            Mouse = profile.Mouse.Clone(),
            ActivateHotkey = profile.Hotkeys.Activate,
            DeactivateHotkey = profile.Hotkeys.Deactivate
        };
    }
}
