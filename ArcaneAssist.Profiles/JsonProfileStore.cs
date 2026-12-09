using System.Text.Json;
using ArcaneAssist.Core.Logic;
using ArcaneAssist.Core.Models;
using ArcaneAssist.Core.Serialization;
using ArcaneAssist.Core.Services;

namespace ArcaneAssist.Profiles;

public sealed class JsonProfileStore : IProfileStore
{
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;
    private readonly object _gate = new();

    public JsonProfileStore(AppPaths paths, IAppLogger logger)
    {
        _paths = paths;
        _logger = logger;
        _paths.EnsureCreated();
    }

    public string ProfilesDirectory => _paths.ProfilesDirectory;

    public IReadOnlyList<Profile> LoadAll()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(_paths.ProfilesDirectory);
            var profiles = new List<Profile>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in Directory.EnumerateFiles(_paths.ProfilesDirectory, "*.json"))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var profile = JsonSerializer.Deserialize<Profile>(json, JsonDefaults.Options);
                    if (profile is null) throw new InvalidDataException("Perfil vazio.");
                    profile.Normalize();

                    if (!ids.Add(profile.Id))
                    {
                        profile.Id = Guid.NewGuid().ToString("N");
                        ids.Add(profile.Id);
                    }

                    profiles.Add(profile);
                }
                catch (Exception ex)
                {
                    _logger.Error($"Falha ao carregar o perfil '{Path.GetFileName(file)}'. O arquivo será preservado.", ex);
                    TryBackupCorrupt(file);
                }
            }

            if (profiles.Count == 0)
            {
                var profile = ProfileDefaults.Create();
                Save(profile);
                profiles.Add(profile);
                _logger.Info("Nenhum perfil encontrado. Perfil Padrão criado.");
            }

            return profiles
                .OrderByDescending(p => p.UpdatedAt)
                .ToList();
        }
    }

    public Profile? Load(string id)
    {
        lock (_gate)
        {
            var path = GetProfilePath(id);
            if (!File.Exists(path)) return null;

            try
            {
                var profile = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), JsonDefaults.Options);
                return profile?.Normalize();
            }
            catch (Exception ex)
            {
                _logger.Error($"Falha ao carregar o perfil '{id}'.", ex);
                return null;
            }
        }
    }

    public void Save(Profile profile)
    {
        lock (_gate)
        {
            profile.Normalize();
            profile.UpdatedAt = DateTimeOffset.Now;
            Directory.CreateDirectory(_paths.ProfilesDirectory);

            var path = GetProfilePath(profile.Id);
            var temp = path + ".tmp";
            var json = JsonSerializer.Serialize(profile, JsonDefaults.Options);
            File.WriteAllText(temp, json);
            File.Move(temp, path, true);
            _logger.Debug($"Perfil salvo: {profile.Name} ({profile.Id}).");
        }
    }

    public void Delete(string id)
    {
        lock (_gate)
        {
            var path = GetProfilePath(id);
            if (File.Exists(path))
            {
                CreateBackupFile(path, id);
                File.Delete(path);
                _logger.Info($"Perfil removido: {id}.");
            }
        }
    }

    public Profile Import(string path)
    {
        lock (_gate)
        {
            var json = File.ReadAllText(path);
            var profile = JsonSerializer.Deserialize<Profile>(json, JsonDefaults.Options)
                          ?? throw new InvalidDataException("O arquivo não contém um perfil válido.");

            profile.Normalize();
            profile.Id = Guid.NewGuid().ToString("N");
            profile.Name = profile.Name + " (importado)";
            profile.UpdatedAt = DateTimeOffset.Now;
            Save(profile);
            _logger.Info($"Perfil importado de '{path}' como '{profile.Name}'.");
            return profile;
        }
    }

    public void Export(Profile profile, string path)
    {
        lock (_gate)
        {
            profile.Normalize();
            var json = JsonSerializer.Serialize(profile, JsonDefaults.Options);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, json);
            _logger.Info($"Perfil exportado: '{profile.Name}' para '{path}'.");
        }
    }

    public string CreateBackup(Profile profile)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(_paths.BackupDirectory);
            var fileName = $"perfil-{SafeFileName(profile.Name)}-{DateTime.Now:yyyyMMdd-HHmmss}.json";
            var path = Path.Combine(_paths.BackupDirectory, fileName);
            File.WriteAllText(path, JsonSerializer.Serialize(profile, JsonDefaults.Options));
            return path;
        }
    }

    private string GetProfilePath(string id)
    {
        var safeId = SafeId(id);
        return Path.Combine(_paths.ProfilesDirectory, $"profile-{safeId}.json");
    }

    private static string SafeId(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Guid.NewGuid().ToString("N");
        var buffer = new char[id.Length];
        var count = 0;
        foreach (var c in id)
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_') buffer[count++] = c;
        }
        return count == 0 ? Guid.NewGuid().ToString("N") : new string(buffer, 0, Math.Min(count, 64));
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "perfil" : cleaned[..Math.Min(cleaned.Length, 48)];
    }

    private void TryBackupCorrupt(string file)
    {
        try
        {
            Directory.CreateDirectory(_paths.BackupDirectory);
            var target = Path.Combine(_paths.BackupDirectory,
                $"corrompido-{Path.GetFileNameWithoutExtension(file)}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(file, target, true);
            _logger.Warn($"Backup do perfil corrompido criado em '{target}'.");
        }
        catch (Exception ex)
        {
            _logger.Warn($"Não foi possível criar backup do perfil corrompido: {ex.Message}");
        }
    }

    private void CreateBackupFile(string path, string id)
    {
        try
        {
            Directory.CreateDirectory(_paths.BackupDirectory);
            var target = Path.Combine(_paths.BackupDirectory, $"removido-{SafeId(id)}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(path, target, true);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Não foi possível criar backup antes de excluir o perfil: {ex.Message}");
        }
    }
}
