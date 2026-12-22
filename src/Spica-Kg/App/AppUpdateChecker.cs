using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpicaKg.App;

public enum UpdateCheckState { Idle, Checking, UpToDate, UpdateAvailable, Failed }

internal sealed class AppUpdateChecker : IDisposable
{
    private const string RepoLatestUrl = "https://api.github.com/repos/NLick47/Spica-Kg/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/NLick47/Spica-Kg/releases/latest";
    private const string ProjectPageUrl = "https://github.com/NLick47/Spica-Kg";

    private readonly object _gate = new();
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _feedUrl;
    private readonly Version? _currentVersion;
    private readonly Version? _fallbackVersion;
    private readonly string _displayVersion;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly bool _updatesAllowed;
    private readonly bool _enabled;

    private string? _versionText;
    private string? _releaseUrl;
    private string? _lastError;
    private UpdateCheckState _state = UpdateCheckState.Idle;
    private bool _started;
    private bool _disposed;

    public event Action? Changed;

    public string? Version
    {
        get { lock (_gate) return _versionText; }
    }

    public UpdateCheckState State
    {
        get { lock (_gate) return _state; }
    }

    public string? ErrorMessage
    {
        get { lock (_gate) return _lastError; }
    }

    public string CurrentVersionText => _currentVersion is { } version
        ? FormatVersion(version)
        : _displayVersion;

    public AppUpdateChecker()
        : this(DetectCurrentVersion(), ResolveFeedUrl(), CreateHttpClient(), ownsHttp: true)
    {
    }

    internal AppUpdateChecker(string? currentVersionText, string feedUrl,
        HttpClient? http = null, bool ownsHttp = false)
    {
        _feedUrl = feedUrl;
        _http = http ?? CreateHttpClient();
        _ownsHttp = http is null || ownsHttp;
        if (currentVersionText is not null && TryParseVersion(currentVersionText, out var parsed))
            _currentVersion = parsed;
        _displayVersion = DetectDisplayVersion();
        if (TryParseVersion(_displayVersion, out var fallback))
            _fallbackVersion = fallback;
        _updatesAllowed = Environment.GetEnvironmentVariable("SPICA_KG_UPDATE") != "0";
        _enabled = _updatesAllowed && _currentVersion is not null;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;
            if (!_enabled) return;
            _state = UpdateCheckState.Checking;
            _lastError = null;
        }
        _ = Task.Run(() => CheckAsync(manual: false, _currentVersion));
        NotifyChanged();
    }

    public bool CheckNow()
    {
        Version? currentVersion = _currentVersion ?? _fallbackVersion;
        bool supported;
        lock (_gate)
        {
            if (_disposed || _state == UpdateCheckState.Checking) return false;
            if (!_updatesAllowed || currentVersion is null)
            {
                _state = UpdateCheckState.Failed;
                _lastError = "当前版本不支持检查更新";
                supported = false;
            }
            else
            {
                _state = UpdateCheckState.Checking;
                _lastError = null;
                supported = true;
            }
        }
        if (!supported)
        {
            NotifyChanged();
            return false;
        }
        _ = Task.Run(() => CheckAsync(manual: true, currentVersion));
        NotifyChanged();
        return true;
    }

    private void NotifyChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { Console.Error.WriteLine("[updater] changed handler failed: " + ex.Message); }
    }

    public string? OpenReleasePage()
    {
        string? url;
        lock (_gate) url = _releaseUrl;
        if (string.IsNullOrEmpty(url)) return "更新信息尚未就绪";
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return "无法打开更新页面：" + ex.Message;
        }
    }

    public string? OpenProjectPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = ProjectPageUrl, UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return "无法打开项目主页：" + ex.Message;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _lifetime.Cancel();
        _lifetime.Dispose();
        if (_ownsHttp) _http.Dispose();
    }

    private async Task CheckAsync(bool manual, Version? currentVersion)
    {
        UpdateCheckState result = UpdateCheckState.Failed;
        string versionText = "";
        string releaseUrl = "";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _feedUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}");

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("无效的更新信息");

            string tag = doc.RootElement.TryGetProperty("tag_name", out var tagElement)
                && tagElement.ValueKind == JsonValueKind.String
                ? tagElement.GetString() ?? ""
                : "";
            if (!TryParseVersion(tag, out var latest)) throw new InvalidDataException("无效的版本号");
            if (currentVersion is null) throw new InvalidOperationException("当前版本未知");
            if (latest <= currentVersion)
            {
                result = UpdateCheckState.UpToDate;
            }
            else
            {
                string url = doc.RootElement.TryGetProperty("html_url", out var htmlElement)
                    && htmlElement.ValueKind == JsonValueKind.String
                    ? htmlElement.GetString() ?? ""
                    : "";
                if (string.IsNullOrEmpty(url)) url = ReleasesPageUrl;
                versionText = FormatVersion(latest);
                releaseUrl = url;
                result = UpdateCheckState.UpdateAvailable;
            }
        }
        catch
        {
            result = UpdateCheckState.Failed;
        }

        lock (_gate)
        {
            if (_disposed) return;
            if (result == UpdateCheckState.UpdateAvailable)
            {
                _versionText = versionText;
                _releaseUrl = releaseUrl;
                _lastError = null;
            }
            else if (result == UpdateCheckState.UpToDate)
            {
                _versionText = null;
                _releaseUrl = null;
                _lastError = null;
            }
            else if (manual)
            {
                _lastError = "检查更新失败，请稍后重试";
            }
            else
            {
                result = UpdateCheckState.Idle;
            }
            _state = result;
        }
        NotifyChanged();
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Spica-Kg-Updater/1.0");
        return client;
    }

    internal static string FormatVersion(Version version)
        => $"{version.Major}.{version.Minor}.{version.Build}";

    internal static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        string value = text.Trim();
        if (value.Length > 0 && (value[0] == 'v' || value[0] == 'V')) value = value[1..];
        string[] parts = value.Split('.');
        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
            return false;
        version = new Version(major, minor, patch);
        return true;
    }

    private static string? DetectCurrentVersion()
    {
        string? overrideVersion = Environment.GetEnvironmentVariable("SPICA_KG_UPDATE_CURRENT");
        if (!string.IsNullOrWhiteSpace(overrideVersion))
            return TryParseVersion(overrideVersion, out var parsedOverride) ? FormatVersion(parsedOverride) : null;

        string? info = typeof(AppUpdateChecker).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrEmpty(info))
        {
            if (info.IndexOf('+') >= 0) return null;
            if (TryParseVersion(info, out _)) return info;
        }
        var assemblyVersion = typeof(AppUpdateChecker).Assembly.GetName().Version;
        return assemblyVersion is null
            ? null
            : FormatVersion(new Version(assemblyVersion.Major, assemblyVersion.Minor, Math.Max(0, assemblyVersion.Build)));
    }

    private static string DetectDisplayVersion()
    {
        string? info = typeof(AppUpdateChecker).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrEmpty(info))
        {
            int plus = info.IndexOf('+');
            string clean = plus >= 0 ? info[..plus] : info;
            if (TryParseVersion(clean, out var parsed)) return FormatVersion(parsed);
        }
        var assemblyVersion = typeof(AppUpdateChecker).Assembly.GetName().Version;
        return assemblyVersion is null
            ? ""
            : FormatVersion(new Version(assemblyVersion.Major, assemblyVersion.Minor, Math.Max(0, assemblyVersion.Build)));
    }

    private static string ResolveFeedUrl()
    {
        string? overrideUrl = Environment.GetEnvironmentVariable("SPICA_KG_UPDATE_FEED");
        return string.IsNullOrWhiteSpace(overrideUrl) ? RepoLatestUrl : overrideUrl.Trim();
    }
}
