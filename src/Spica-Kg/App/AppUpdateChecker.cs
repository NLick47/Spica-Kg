using System;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpicaKg.App;

// 启动时检查 GitHub Releases：有新版本时只记录版本与发布页地址，
// 主界面图标点击后在系统浏览器打开下载页，不下载、不缓存、不自动安装。
internal sealed class AppUpdateChecker : IDisposable
{
    private const string RepoLatestUrl = "https://api.github.com/repos/NLick47/Spica-Kg/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/NLick47/Spica-Kg/releases/latest";

    private readonly object _gate = new();
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _feedUrl;
    private readonly Version? _currentVersion;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly bool _enabled;

    private string? _versionText;
    private string? _releaseUrl;
    private bool _started;
    private bool _disposed;

    public string? Version
    {
        get { lock (_gate) return _versionText; }
    }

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
        _enabled = Environment.GetEnvironmentVariable("SPICA_KG_UPDATE") != "0"
            && _currentVersion is not null;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;
            if (!_enabled) return;
        }
        _ = Task.Run(CheckAsync);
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

    private async Task CheckAsync()
    {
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
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            string tag = doc.RootElement.TryGetProperty("tag_name", out var tagElement)
                && tagElement.ValueKind == JsonValueKind.String
                ? tagElement.GetString() ?? ""
                : "";
            if (!TryParseVersion(tag, out var latest)) return;
            if (_currentVersion is null || latest <= _currentVersion) return;

            string releaseUrl = doc.RootElement.TryGetProperty("html_url", out var htmlElement)
                && htmlElement.ValueKind == JsonValueKind.String
                ? htmlElement.GetString() ?? ""
                : "";
            if (string.IsNullOrEmpty(releaseUrl)) releaseUrl = ReleasesPageUrl;

            lock (_gate)
            {
                if (_disposed) return;
                _versionText = FormatVersion(latest);
                _releaseUrl = releaseUrl;
            }
        }
        catch
        {
            // 检查失败保持静默，不打扰使用，下次启动再试。
        }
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
            // 本地或 Debug 构建带源码版本后缀（+hash），不参与自动更新检查
            if (info.IndexOf('+') >= 0) return null;
            if (TryParseVersion(info, out _)) return info;
        }
        var assemblyVersion = typeof(AppUpdateChecker).Assembly.GetName().Version;
        return assemblyVersion is null
            ? null
            : FormatVersion(new Version(assemblyVersion.Major, assemblyVersion.Minor, Math.Max(0, assemblyVersion.Build)));
    }

    private static string ResolveFeedUrl()
    {
        string? overrideUrl = Environment.GetEnvironmentVariable("SPICA_KG_UPDATE_FEED");
        return string.IsNullOrWhiteSpace(overrideUrl) ? RepoLatestUrl : overrideUrl.Trim();
    }
}
