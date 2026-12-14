using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Silencer.Services;

public enum UpdateCheckStatus
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Failed
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string? LatestVersion,
    string ReleaseUrl);

public interface IUpdateCheckService
{
    Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default);
}

public sealed class UpdateCheckService : IUpdateCheckService
{
    public const string ReleasesApiUrl = "https://api.github.com/repos/k25jura/silencer/releases/latest";
    public const string ReleasesPageUrl = "https://github.com/k25jura/silencer/releases";

    private static readonly HttpClient SharedClient = CreateDefaultClient();

    private readonly string _currentVersion;
    private readonly HttpClient _httpClient;

    public UpdateCheckService(string? currentVersion = null, HttpClient? httpClient = null)
    {
        if (!string.IsNullOrWhiteSpace(currentVersion))
        {
            _currentVersion = currentVersion;
        }
        else
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            _currentVersion = v is null ? "1.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }

        _httpClient = httpClient ?? SharedClient;
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApiUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.UserAgent.ParseAdd($"Silencer/{_currentVersion}");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ReleasesPageUrl);
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);

            string? tagName = doc.RootElement.TryGetProperty("tag_name", out var tagProp)
                ? tagProp.GetString()
                : null;
            string? htmlUrl = doc.RootElement.TryGetProperty("html_url", out var urlProp)
                ? urlProp.GetString()
                : null;

            string safeUrl = !string.IsNullOrWhiteSpace(htmlUrl) &&
                             htmlUrl.StartsWith(ReleasesPageUrl, StringComparison.OrdinalIgnoreCase)
                ? htmlUrl
                : ReleasesPageUrl;

            if (string.IsNullOrWhiteSpace(tagName))
            {
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ReleasesPageUrl);
            }

            bool hasUpdate = IsNewerVersion(_currentVersion, tagName);
            return hasUpdate
                ? new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, tagName, safeUrl)
                : new UpdateCheckResult(UpdateCheckStatus.UpToDate, tagName, safeUrl);
        }
        catch
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ReleasesPageUrl);
        }
    }

    public static bool IsNewerVersion(string currentVersion, string latestTag)
    {
        if (!TryParseSemver(currentVersion, out var current) ||
            !TryParseSemver(latestTag, out var latest))
        {
            return false;
        }

        return latest > current;
    }

    private static bool TryParseSemver(string raw, out Version parsed)
    {
        parsed = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var cleaned = raw.Trim().TrimStart('v', 'V');
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            cleaned = cleaned[..dashIdx];
        }

        int plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        if (!Version.TryParse(cleaned, out var v))
        {
            return false;
        }

        parsed = new Version(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));
        return true;
    }

    private static HttpClient CreateDefaultClient()
    {
        return new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(6)
        };
    }
}
