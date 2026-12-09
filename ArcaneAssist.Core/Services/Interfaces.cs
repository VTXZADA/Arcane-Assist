using ArcaneAssist.Core.Models;

namespace ArcaneAssist.Core.Services;

public interface IAppLogger
{
    string LogDirectory { get; }
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
    void Debug(string message);
}

public interface IProfileStore
{
    string ProfilesDirectory { get; }
    IReadOnlyList<Profile> LoadAll();
    Profile? Load(string id);
    void Save(Profile profile);
    void Delete(string id);
    Profile Import(string path);
    void Export(Profile profile, string path);
    string CreateBackup(Profile profile);
}

public interface ISettingsStore
{
    string FilePath { get; }
    AppSettings Load();
    void Save(AppSettings settings);
}

public interface IStartupService
{
    bool IsEnabled { get; }
    bool SetEnabled(bool enabled, out string? error);
}

public sealed record UpdateCheckResult(bool Success, bool UpdateAvailable, Version? LatestVersion, string Message, string? DownloadUrl = null);

public interface IUpdateService
{
    Task<UpdateCheckResult> CheckAsync(string? feedUrl, Version currentVersion, CancellationToken cancellationToken = default);
}
