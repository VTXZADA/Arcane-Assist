using System.Net.Http;
using System.Text.Json;
using ArcaneAssist.Core.Services;

namespace ArcaneAssist.SystemIntegration;

public sealed class UpdateService : IUpdateService
{
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"ArcaneAssist/{Core.AppInfo.VersionText}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<UpdateCheckResult> CheckAsync(string? feedUrl, Version currentVersion, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(feedUrl))
            return new UpdateCheckResult(false, false, null, "Canal de atualizações não configurado nesta compilação.");

        try
        {
            using var response = await Client.GetAsync(feedUrl.Trim(), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(false, false, null, $"O servidor de atualizações respondeu {(int)response.StatusCode}.");

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            var versionText = GetString(root, "version")
                              ?? GetString(root, "latestVersion")
                              ?? GetString(root, "tag_name");
            var downloadUrl = GetString(root, "downloadUrl")
                              ?? GetString(root, "html_url")
                              ?? GetAssetUrl(root);

            if (!TryParseVersion(versionText, out var latest))
                return new UpdateCheckResult(false, false, null, "O manifesto de atualização não contém uma versão válida.");

            var available = latest > currentVersion;
            var message = available
                ? $"Nova versão disponível: {latest}."
                : $"Você está na versão mais recente ({currentVersion}).";

            return new UpdateCheckResult(true, available, latest, message, downloadUrl);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(false, false, null, "Verificação cancelada.");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, null, $"Não foi possível verificar atualizações: {ex.Message}");
        }
    }

    private static string? GetString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string? GetAssetUrl(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var asset in assets.EnumerateArray())
        {
            var name = GetString(asset, "name") ?? string.Empty;
            if (name.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            {
                return GetString(asset, "browser_download_url");
            }
        }

        return null;
    }

    private static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Trim().TrimStart('v', 'V');
        var dash = cleaned.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) cleaned = cleaned[..dash];
        return Version.TryParse(cleaned, out version!);
    }
}
