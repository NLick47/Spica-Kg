using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Spica.Abstractions;
using Spica.Hosting;
using Spica.Render;
using Spica.Runtime;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.Backend.Kugou;
using SpicaKg.Backend.Fixture;
using SpicaKg.Playback;
using SpicaKg.UI;

namespace SpicaKg;



internal sealed partial class SpicaKgApp : IHostedApp
{
    private const int WindowWidth = 1180;
    private const int WindowHeight = 760;

    private readonly bool _fixture = Environment.GetEnvironmentVariable("SPICA_KG_BACKEND") is "fixture" or "mock";
    private readonly bool _headless = Environment.GetEnvironmentVariable("SPICA_HEADLESS") is not null;
    private readonly bool _trace = Environment.GetEnvironmentVariable("SPICA_KG_TRACE") is not null;
    private readonly ColorScheme? _forcedScheme = ParseEnum<ColorScheme>("SPICA_KG_SCHEME");
    private readonly string? _forcedTheme = Environment.GetEnvironmentVariable("SPICA_KG_THEME") is { Length: > 0 } themeId
        ? themeId
        : null;
    private readonly Page? _startupPage = ParseEnum<Page>("SPICA_KG_PAGE");
    private readonly string? _startupSearch;
    private readonly bool _startupLogin;
    private readonly bool _startupLyrics;
    private readonly int _startupPlaylist;
    private readonly float _autoplaySeek;
    private readonly string _uiText;
    private readonly bool _forceEmptyState = Environment.GetEnvironmentVariable("SPICA_KG_EMPTY_STATE") is not null;
    private readonly bool _updaterAllowed;
    private readonly ThemeCatalog _themes;
    private SnapshotData? _snapshot;

    private HostServices? _services;
    private AppStore _store = null!;
    private SpicaKgView _view = null!;
    private ViewAssets _assets = null!;
    private DesktopLyrics? _lyrics;
    private AppUpdateChecker? _updater;
    private IAudioPlayer? _audio;
    private IMusicBackend? _musicBackend;
    private RiftThemeTransition? _pendingTransition;
    private bool _startupApplied;
    private bool _updateErrorLogged;
    private bool _updaterStarted;

    public SpicaKgApp()
    {
        
        _uiText = SpicaGlyphs.All;
        _updaterAllowed = !_headless && (!_fixture
            || Environment.GetEnvironmentVariable("SPICA_KG_UPDATE_FEED") is not null
            || Environment.GetEnvironmentVariable("SPICA_KG_UPDATE_CURRENT") is not null);

        _themes = SpicaKgTheme.CreateCatalog();

        
        
        
        _autoplaySeek = float.TryParse(Environment.GetEnvironmentVariable("SPICA_KG_AUTOPLAY"),
            NumberStyles.Float, CultureInfo.InvariantCulture, out float seek) ? Math.Max(0f, seek) : -1f;
        _startupSearch = Environment.GetEnvironmentVariable("SPICA_KG_SEARCH");
        _startupPlaylist = int.TryParse(Environment.GetEnvironmentVariable("SPICA_KG_PLAYLIST"),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int playlistIndex) ? playlistIndex : -1;
        _startupLogin = Environment.GetEnvironmentVariable("SPICA_KG_LOGIN") is not null;
        _startupLyrics = Environment.GetEnvironmentVariable("SPICA_KG_LYRIC") is not null;
    }

    public string Title => "Spica-Kg";

    public int Width => WindowWidth;

    public int Height => WindowHeight;

    public string GlyphText => _uiText;

    public string GlyphCore => SpicaGlyphs.Core;

    public IThemeCatalog Themes => _themes;

    public ThemeSelection ThemeSelection
    {
        get
        {
            if (_store is { ThemeId: { Length: > 0 } id }) return ThemeSelection.Of(id);
            if (_forcedTheme is not null) return ThemeSelection.Of(_forcedTheme);
            if (_forcedScheme is { } forced)
                return ThemeSelection.Of(forced == ColorScheme.Light
                    ? AppThemes.Light
                    : AppThemes.Dark);
            return ThemeSelection.System;
        }
    }

    public int FrameRateLimit => _store.FrameRateLimit;

    
    public bool AnimationsEnabled => !_headless || Environment.GetEnvironmentVariable("SPICA_KG_ANIM") is not null;

    public bool ContentReady => _store.Content is LoadState.Ready or LoadState.Failed;

    
    public bool ShotReady
    {
        get
        {
            bool ready = ContentReady && !_store.HasPendingRequests;
            var player = _store.Player;
            if (ready )
            {
                ready = !player.SearchLoading && !player.PlaylistLoading;
                if (ready && _autoplaySeek >= 0f)
                    ready = !player.Loading && player.Playing >= 0 && player.HasLyrics(player.Playing);
                if (ready && _startupLogin)
                    ready = _store.Qr is not null || _store.QrError is not null;
            }
            return ready;
        }
    }

    public void Setup(HostServices services)
    {
        _services = services;
        services.Context.ToastInset = SpicaKgView.BarH + SpicaKgView.BarMargin + 14f;
        string rendererName = services.Renderer.Backend.Name;
        if (rendererName.Equals("software", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine(
                $"[render] 当前使用软件渲染（{rendererName}），界面会明显卡顿；请检查显卡驱动或 SDL_RENDER_DRIVER 设置");
        }
        else if (_trace)
        {
            Console.Error.WriteLine($"[render] renderer={rendererName} dpi={services.Window.DpiScale:F2}");
        }
        if (!services.Headless) AppIcon.Apply(services);

        
        _assets = ViewAssets.Load(services.ImageStore);
        IMusicBackend musicBackend = CreateBackend();
        _musicBackend = musicBackend;
        
        ISessionStore sessions = _headless || _fixture
            ? new MemorySessionStore(_fixture && Environment.GetEnvironmentVariable("SPICA_KG_SIGNED_IN") is not null
                ? new AuthSession("fixture", "", "", DateTimeOffset.MaxValue,
                    new UserProfile("fixture", "已登录", "已"), BackendState: "fixture")
                : null)
            : new FileSessionStore();
        ILocalStateStore local = _headless || _fixture
            ? new MemoryLocalStateStore()
            : new FileLocalStateStore(forceEmpty: _forceEmptyState);

        
        
        _audio = AudioPlayerFactory.Create(_headless, _fixture,
            _headless ? () => services.Window.Now : null);

        _store = new AppStore(musicBackend, sessions, local, _audio);
        _store.CoverReady += _assets.Register;
        _store.Wake += services.RequestFrame;
        _store.Start();
        _updater = new AppUpdateChecker();
        _updater.Changed += services.RequestFrame;
        _view = new SpicaKgView(_store, _assets, _themes, _headless, RequestThemeRift, _updater,
            () => PostTray(EnterMiniMode));
        EnsureUpdateCheck();

        
        _lyrics = new DesktopLyrics(_store);
        SetupTray(services);
        SetupMediaSession(services);
    }

    
    public FontSession BuildFonts(in FontRecipeContext recipe)
        => recipe.BuildDefault(SpicaKgTheme.Type);

    // 按需出帧模式下逻辑节拍：加载/寻址时保持 60Hz 走状态机；播放 10Hz 足够检测曲尾与进度；
    // 菜单栏歌词状态条的逐字进度和悬停按钮都靠 tick 刷新，开启时保持 20Hz；
    // 其它情况低频兜底（签到轮询、落盘防抖、托盘/媒体会话同步），异步结果本身会 RequestFrame。
    public double TickInterval(bool windowVisible)
    {
        var player = _store.Player;
        if (!ReferenceEquals(player, PlayerState.Empty))
        {
            if (player.Loading) return 1.0 / 60.0;
        }
        if (_trayLyricsShown) return 0.05;
        if (!ReferenceEquals(player, PlayerState.Empty) && player.IsPlaying) return 0.1;
        if (_store.HasPendingRequests) return windowVisible ? 0.1 : 0.5;
        return windowVisible ? 0.25 : 1.0;
    }

    public void Update(in HostFrame frame)
    {
        _store.Pump();
        UpdateTray();
        DrainMediaCommands();
        EnsureUpdateCheck();

        var player = _store.Player;
        if (_store.Content == LoadState.Ready)
        {
            if (!_startupApplied)
            {
                _startupApplied = true;
                // 启动动作可能改页面/打开浮层，按需出帧下需要显式补一帧把它画出来
                frame.Context.RequestWakeAt(frame.Now);
                
                bool waitPlaylist = _startupSearch is null && _startupPlaylist >= 0
                    && _startupPlaylist >= player.Playlists.Length;
                if (waitPlaylist) player.Page = Page.Playlists;
                else if (_startupPage is { } page)
                {
                    player.Page = page;
                    if (page == Page.Now) _view.SnapDetailOpen();
                }
                if (_autoplaySeek >= 0f && player.Daily.Count > 0)
                {
                    _store.PlayFrom(player.FullDailyTracks, 0, "每日推荐");
                    if (_autoplaySeek > 0f) _store.Seek(_autoplaySeek);
                }
                if (_startupSearch is { Length: > 0 }) _store.Search(_startupSearch);
                if (_startupLogin) _view.OpenLogin();
                if (_startupLyrics) _store.SetDesktopLyrics(true);
                if (_startupMini) EnterMiniMode();
            }
            if (_startupSearch is null && _startupPlaylist >= 0
                && player.Playlists.Length > _startupPlaylist
                && !ReferenceEquals(player.OpenPlaylist, player.Playlists[_startupPlaylist]))
            {
                _store.OpenPlaylist(player.Playlists[_startupPlaylist]);
                frame.Context.RequestWakeAt(frame.Now);
            }
        }

        try
        {
            _store.Update();
            _updateErrorLogged = false;
        }
        catch (Exception ex)
        {
            if (!_updateErrorLogged)
            {
                _updateErrorLogged = true;
                Console.Error.WriteLine("[app] update failed: " + ex.Message);
            }
        }
        EnsureDesktopLyricsWindow();
        UpdateMiniWindow();
        UpdateHiddenReclaim();
        UpdateMediaSessionState();

        if (_trace && frame.Index % 20 == 0 && _services is { IsMainWindowSuspended: false } s)
        {
            Console.WriteLine($"[trace] frame={frame.Index} " +
                              $"glyphRows={s.Renderer.Atlas.GlyphRegionUsedHeight} " +
                              $"imageRows={s.Renderer.Atlas.ImageRegionUsedHeight} draws={s.Renderer.DrawCallsThisFrame} " +
                              $"verts={s.Renderer.LastVertexCount} " +
                              $"covers={_assets.LoadedCovers} anim={frame.Context.Anim.Count} " +
                              $"mem={GC.GetTotalMemory(false) / 1048576}MB " +
                              $"ws={Environment.WorkingSet / 1048576}MB " +
                              $"cache={s.ImageDecodeCache.Bytes / 1048576}MB");
        }
    }

    public void Suspend()
    {
        _pendingTransition?.Dispose();
        _pendingTransition = null;
        _assets.ReleaseHandles();
    }

    public void Resume()
    {
        if (_services is not null) _assets.Rebind(_services.ImageStore);
    }

    public void Draw(ref Ui ui) => _view.Draw(ref ui);

    internal void RequestShowFromSecondInstance() => PostTray(ReopenPrimaryWindow);

    public IFrameTransition? TakeTransitionRequest()
    {
        var transition = _pendingTransition;
        _pendingTransition = null;
        return transition;
    }

    private void EnsureUpdateCheck()
    {
        if (_updaterStarted || _updater is null || !_updaterAllowed || !_store.CheckUpdates) return;
        _updaterStarted = true;
        _updater.Start();
    }

    private void RequestThemeRift(float seconds, float originX, float originY,
        float directionX, float directionY, bool targetDark)
    {
        _pendingTransition?.Dispose();
        _pendingTransition = new RiftThemeTransition(seconds, originX, originY, directionX, directionY, targetDark);
    }

    public void Shutdown()
    {
        ShutdownMediaSession();
        ShutdownTray();
        _lyricsWindow?.Dispose();
        _lyricsWindow = null;
        _miniActive = false;
        CloseMiniWindow();
        _store.Flush(force: true);
        (_musicBackend as IDisposable)?.Dispose();
        _musicBackend = null;
        _updater?.Dispose();
        _audio?.Dispose();
        _pendingTransition?.Dispose();
    }

    private static T? ParseEnum<T>(string variable) where T : struct, Enum
    {
        string? value = Environment.GetEnvironmentVariable(variable);
        return value is not null && Enum.TryParse(value, ignoreCase: true, out T parsed) ? parsed : null;
    }

    private IMusicBackend CreateBackend()
    {
        if (!_fixture) return new KugouMusicBackend();

        string dataDir = Path.Combine(AppContext.BaseDirectory, "Data");
        string path = Environment.GetEnvironmentVariable("SPICA_KG_SNAPSHOT")
            ?? Path.Combine(dataDir, SnapshotRecorder.SnapshotFile);
        if (!File.Exists(path))
            throw new InvalidOperationException($"缺少真实 API 快照：{path}。先运行 tools/record-snapshot.sh 录制。");

        try
        {
            _snapshot = JsonSerializer.Deserialize(File.ReadAllText(path), SnapshotJsonContext.Default.SnapshotData)
                ?? throw new InvalidDataException("快照内容为空");
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"真实 API 快照无法读取（{path}）：{ex.Message}", ex);
        }
        return new FixtureMusicBackend(_snapshot, Path.GetDirectoryName(path) ?? dataDir,
            latencyMs: _headless ? 0 : 350);
    }



    private sealed class MemorySessionStore : ISessionStore
    {
        private AuthSession? _session;

        public MemorySessionStore(AuthSession? initial = null) => _session = initial;

        public System.Threading.Tasks.Task<AuthSession?> LoadAsync(CancellationToken ct = default)
            => System.Threading.Tasks.Task.FromResult(_session);

        public System.Threading.Tasks.Task SaveAsync(AuthSession session, CancellationToken ct = default)
        {
            _session = session;
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public System.Threading.Tasks.Task ClearAsync(CancellationToken ct = default)
        {
            _session = null;
            return System.Threading.Tasks.Task.CompletedTask;
        }
    }
}
