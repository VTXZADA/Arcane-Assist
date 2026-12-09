using System.Text.Json;
using ArcaneAssist.Core.Models;
using ArcaneAssist.Core.Serialization;
using ArcaneAssist.Core.Services;

namespace ArcaneAssist.Configuration;

public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;
    private readonly object _gate = new();

    public JsonSettingsStore(AppPaths paths, IAppLogger logger)
    {
        _paths = paths;
        _logger = logger;
        _paths.EnsureCreated();
    }

    public string FilePath => _paths.SettingsFile;

    public AppSettings Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath)) return new AppSettings();

            try
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonDefaults.Options);
                return settings ?? new AppSettings();
            }
            catch (Exception ex)
            {
                _logger.Error("Falha ao carregar settings.json. As configurações padrão serão usadas.", ex);
                try
                {
                    var backup = FilePath + $".corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
                    File.Copy(FilePath, backup, true);
                    _logger.Warn($"Backup das configurações corrompidas criado em '{backup}'.");
                }
                catch (Exception backupEx)
                {
                    _logger.Warn($"Não foi possível criar backup das configurações: {backupEx.Message}");
                }
                return new AppSettings();
            }
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(_paths.RoamingRoot);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonDefaults.Options));
            File.Move(temp, FilePath, true);
        }
    }
}
