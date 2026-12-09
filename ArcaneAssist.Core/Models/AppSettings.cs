namespace ArcaneAssist.Core.Models;

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool RunInBackground { get; set; } = true;
    public bool AutoStartEmulation { get; set; }
    public bool ShowTrayNotifications { get; set; } = true;
    public AppTheme Theme { get; set; } = AppTheme.Arcane;
    public string Language { get; set; } = "pt-BR";
    public string? LastProfileId { get; set; }
    public VirtualControllerType VirtualController { get; set; } = VirtualControllerType.DualShock4;
    public string? UpdateFeedUrl { get; set; }
    public bool FirstRunCompleted { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
