using System.Net;
using System.Text.Json;

namespace AtlasKitWin.Updates;

/// <summary>
/// Semantic version comparator matching AtlasKit's AppVersion.
/// </summary>
public readonly struct AppVersion : IComparable<AppVersion>, IEquatable<AppVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }

    public AppVersion(int major, int minor, int patch)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
    }

    public static string StripLeadingV(string raw)
    {
        var s = raw.Trim();
        return s.StartsWith('v') || s.StartsWith('V') ? s[1..] : s;
    }

    public static bool TryParse(string? raw, out AppVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = StripLeadingV(raw);
        var dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        var parts = s.Split('.');
        if (parts.Length is < 2 or > 3) return false;
        if (!int.TryParse(parts[0], out var major) || major < 0) return false;
        if (!int.TryParse(parts[1], out var minor) || minor < 0) return false;
        var patch = 0;
        if (parts.Length == 3 && (!int.TryParse(parts[2], out patch) || patch < 0)) return false;
        version = new AppVersion(major, minor, patch);
        return true;
    }

    public int CompareTo(AppVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        return c != 0 ? c : Patch.CompareTo(other.Patch);
    }

    public bool Equals(AppVersion other) => Major == other.Major && Minor == other.Minor && Patch == other.Patch;
    public override bool Equals(object? obj) => obj is AppVersion o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch);
    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    public static bool operator >(AppVersion a, AppVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(AppVersion a, AppVersion b) => a.CompareTo(b) < 0;
    public static bool operator ==(AppVersion a, AppVersion b) => a.Equals(b);
    public static bool operator !=(AppVersion a, AppVersion b) => !a.Equals(b);
}

public sealed record UpdateInfo(string Version, string? Released, Uri DownloadUrl, Uri? ZipUrl);

public static class UpdateManifest
{
    public static readonly Uri DefaultUrl = new("https://raw.githubusercontent.com/dogbewX/AtlasSuite/main/versions.json");
    public const string AllowedPathPrefix = "/dogbewX/AtlasSuite/";
    public const int MaxBodyBytes = 65_536;
    public const int SupportedSchema = 1;

    /// <summary>
    /// Reads an entry for <paramref name="slug"/> from AtlasSuite versions.json.
    /// Accepts Windows download fields (installer, exe, msi, zip) or Mac dmg fallback.
    /// </summary>
    public static UpdateInfo? Parse(byte[] data, string slug)
    {
        if (data.Length > MaxBodyBytes) return null;
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (!root.TryGetProperty("schema", out var schemaEl) || schemaEl.GetInt32() > SupportedSchema)
                return null;
            if (!root.TryGetProperty("apps", out var appsEl) || !appsEl.TryGetProperty(slug, out var entry))
                return null;

            var version = entry.TryGetProperty("version", out var v) ? v.GetString() : null;
            var released = entry.TryGetProperty("released", out var r) ? r.GetString() : null;

            string? primary =
                TryGetString(entry, "installer")
                ?? TryGetString(entry, "exe")
                ?? TryGetString(entry, "msi")
                ?? TryGetString(entry, "zip")
                ?? TryGetString(entry, "dmg");
            string? zip = TryGetString(entry, "zip");

            if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(primary))
                return null;
            if (!Uri.TryCreate(primary, UriKind.Absolute, out var primaryUri))
                return null;

            Uri? zipUri = null;
            if (!string.IsNullOrWhiteSpace(zip))
                Uri.TryCreate(zip, UriKind.Absolute, out zipUri);

            return new UpdateInfo(version, released, primaryUri, zipUri);
        }
        catch
        {
            return null;
        }
    }

    public static bool IsAllowedDownloadUrl(Uri url)
    {
        if (!url.IsAbsoluteUri) return false;
        if (!string.Equals(url.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (!url.IsDefaultPort) return false;
        if (!string.IsNullOrEmpty(url.UserInfo)) return false;
        var path = url.AbsolutePath;
        if (!path.StartsWith(AllowedPathPrefix, StringComparison.Ordinal)) return false;
        return !path.Split('/').Contains("..");
    }

    private static string? TryGetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString() : null;
}

public interface IUpdateFetcher
{
    Task<(byte[] Data, int StatusCode)> FetchAsync(Uri url, CancellationToken ct = default);
}

public sealed class HttpUpdateFetcher : IUpdateFetcher
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseCookies = false,
        AllowAutoRedirect = true
    })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public async Task<(byte[] Data, int StatusCode)> FetchAsync(Uri url, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.Content.Headers.ContentLength > UpdateManifest.MaxBodyBytes)
            throw new InvalidOperationException("Update manifest exceeded maximum allowed size.");
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length > UpdateManifest.MaxBodyBytes)
            throw new InvalidOperationException("Update manifest exceeded maximum allowed size.");
        return (bytes, (int)resp.StatusCode);
    }
}

public enum UpdateCheckTrigger { Launch, Scheduled, Manual }
public enum UpdateCheckStatus { UpdateAvailable, UpToDate, Failed, NotChecked }
public sealed record UpdateCheckOutcome(UpdateCheckStatus Status, UpdateInfo? Info = null);
public enum UpdatePresentationKind { Nothing, Dialog, BannerOnly, Message }
public sealed record UpdatePresentation(UpdatePresentationKind Kind, UpdateInfo? Info = null, string? Message = null);

public sealed class UpdateChecker
{
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

    private readonly string _appName;
    private readonly string _slug;
    private readonly string _currentVersion;
    private readonly IUpdateFetcher _fetcher;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Uri _manifestUrl;
    private int _inFlight;

    public UpdateChecker(
        string appName,
        string slug,
        string currentVersion,
        IUpdateFetcher? fetcher = null,
        Func<DateTimeOffset>? clock = null,
        Uri? manifestUrl = null)
    {
        _appName = appName;
        _slug = slug;
        _currentVersion = currentVersion;
        _fetcher = fetcher ?? new HttpUpdateFetcher();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _manifestUrl = manifestUrl ?? UpdateManifest.DefaultUrl;
    }

    public async Task<(UpdateCheckOutcome Outcome, DateTimeOffset? CheckedAt)> CheckAsync(CancellationToken ct = default)
    {
        if (!AppVersion.TryParse(_currentVersion, out var current))
            return (new UpdateCheckOutcome(UpdateCheckStatus.NotChecked), null);

        if (Interlocked.Exchange(ref _inFlight, 1) == 1)
            return (new UpdateCheckOutcome(UpdateCheckStatus.NotChecked), null);

        try
        {
            var now = _clock();
            (byte[] data, int statusCode) result;
            try
            {
                result = await _fetcher.FetchAsync(_manifestUrl, ct);
            }
            catch
            {
                return (new UpdateCheckOutcome(UpdateCheckStatus.Failed), null);
            }

            if (result.statusCode == (int)HttpStatusCode.NotFound)
                return (new UpdateCheckOutcome(UpdateCheckStatus.UpToDate), now);

            if (result.statusCode != (int)HttpStatusCode.OK)
                return (new UpdateCheckOutcome(UpdateCheckStatus.Failed), null);

            var info = UpdateManifest.Parse(result.data, _slug);
            if (info is null || !UpdateManifest.IsAllowedDownloadUrl(info.DownloadUrl) || !AppVersion.TryParse(info.Version, out var remote))
                return (new UpdateCheckOutcome(UpdateCheckStatus.UpToDate), now);

            return remote > current
                ? (new UpdateCheckOutcome(UpdateCheckStatus.UpdateAvailable, info), now)
                : (new UpdateCheckOutcome(UpdateCheckStatus.UpToDate), now);
        }
        finally
        {
            Interlocked.Exchange(ref _inFlight, 0);
        }
    }

    public static bool IsSkipped(string version, string? skippedVersion) =>
        !string.IsNullOrWhiteSpace(skippedVersion) &&
        string.Equals(AppVersion.StripLeadingV(version), AppVersion.StripLeadingV(skippedVersion), StringComparison.OrdinalIgnoreCase);

    public UpdatePresentation ResolvePresentation(UpdateCheckTrigger trigger, UpdateCheckOutcome outcome, string? skippedVersion)
    {
        return (trigger, outcome.Status) switch
        {
            (UpdateCheckTrigger.Launch, UpdateCheckStatus.UpdateAvailable) when outcome.Info is not null =>
                IsSkipped(outcome.Info.Version, skippedVersion)
                    ? new UpdatePresentation(UpdatePresentationKind.Nothing)
                    : new UpdatePresentation(UpdatePresentationKind.Dialog, outcome.Info),
            (UpdateCheckTrigger.Scheduled, UpdateCheckStatus.UpdateAvailable) when outcome.Info is not null =>
                IsSkipped(outcome.Info.Version, skippedVersion)
                    ? new UpdatePresentation(UpdatePresentationKind.Nothing)
                    : new UpdatePresentation(UpdatePresentationKind.BannerOnly, outcome.Info),
            (UpdateCheckTrigger.Manual, UpdateCheckStatus.UpdateAvailable) when outcome.Info is not null =>
                new UpdatePresentation(UpdatePresentationKind.Dialog, outcome.Info),
            (UpdateCheckTrigger.Manual, UpdateCheckStatus.UpToDate) =>
                new UpdatePresentation(UpdatePresentationKind.Message, Message: $"{_appName} {_currentVersion} is up to date."),
            (UpdateCheckTrigger.Manual, UpdateCheckStatus.Failed or UpdateCheckStatus.NotChecked) =>
                new UpdatePresentation(UpdatePresentationKind.Message, Message: "Could not check for updates. Check your internet connection and try again."),
            _ => new UpdatePresentation(UpdatePresentationKind.Nothing)
        };
    }

    public static bool ShouldCheckOnTimer(DateTimeOffset now, DateTimeOffset? lastCheck, bool automaticEnabled, bool isDebugBuild)
    {
        if (!automaticEnabled || isDebugBuild) return false;
        if (lastCheck is null) return true;
        return now - lastCheck.Value >= CheckInterval;
    }
}
