namespace ArcaneAssist.Core.Models;

public sealed class Profile
{
    public const int CurrentSchemaVersion = 1;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Perfil Padrão";
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public Dictionary<ControllerAction, int?> KeyboardBindings { get; set; } = new();
    public Dictionary<MouseControl, ControllerAction?> MouseBindings { get; set; } = new();
    public MouseSettings Mouse { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();

    public Profile Clone(string? newId = null, string? newName = null) => new()
    {
        Id = newId ?? Guid.NewGuid().ToString("N"),
        Name = newName ?? Name,
        SchemaVersion = SchemaVersion,
        UpdatedAt = DateTimeOffset.Now,
        KeyboardBindings = new Dictionary<ControllerAction, int?>(KeyboardBindings),
        MouseBindings = new Dictionary<MouseControl, ControllerAction?>(MouseBindings),
        Mouse = Mouse.Clone(),
        Hotkeys = Hotkeys.Clone()
    };

    public Profile Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("N");
        Name = string.IsNullOrWhiteSpace(Name) ? "Perfil" : Name.Trim();
        if (Name.Length > 64) Name = Name[..64];
        SchemaVersion = CurrentSchemaVersion;
        Mouse ??= new MouseSettings();
        Mouse.Normalize();
        Hotkeys ??= new HotkeySettings();

        foreach (var action in Enum.GetValues<ControllerAction>())
            KeyboardBindings.TryAdd(action, null);

        foreach (var control in Enum.GetValues<MouseControl>())
            MouseBindings.TryAdd(control, null);

        // Remove entries for actions that no longer exist.
        foreach (var key in KeyboardBindings.Keys.Where(k => !Enum.IsDefined(k)).ToList())
            KeyboardBindings.Remove(key);
        foreach (var key in MouseBindings.Keys.Where(k => !Enum.IsDefined(k)).ToList())
            MouseBindings.Remove(key);

        foreach (var bad in MouseBindings.Where(pair => pair.Value is not null && !Enum.IsDefined(pair.Value.Value)).ToList())
            MouseBindings[bad.Key] = null;

        return this;
    }
}
