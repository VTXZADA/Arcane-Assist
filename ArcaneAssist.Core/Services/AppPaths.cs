namespace ArcaneAssist.Core.Services;

public sealed class AppPaths
{
    public AppPaths(string roamingRoot, string localRoot)
    {
        RoamingRoot = roamingRoot;
        LocalRoot = localRoot;
    }

    public string RoamingRoot { get; }
    public string LocalRoot { get; }
    public string ProfilesDirectory => Path.Combine(RoamingRoot, "profiles");
    public string SettingsFile => Path.Combine(RoamingRoot, "settings.json");
    public string BackupDirectory => Path.Combine(RoamingRoot, "backups");
    public string LogDirectory => Path.Combine(LocalRoot, "logs");

    public static AppPaths CreateDefault(string appFolderName = "ArcaneAssist")
    {
        var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), appFolderName);
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appFolderName);
        return new AppPaths(roaming, local);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RoamingRoot);
        Directory.CreateDirectory(ProfilesDirectory);
        Directory.CreateDirectory(BackupDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
