using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Spica.Abstractions;
using Spica.Hosting;
using Spica.Runtime;
using Spica.Text;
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
    private readonly Page? _startupPage = ParseEnum<Page>("SPICA_KG_PAGE");
    private readonly string? _startupSearch;
    private readonly bool _startupLogin;
    private readonly bool _startupLyrics;
    private readonly int _startupPlaylist;
    private readonly float _autoplaySeek;
    private readonly string _uiText;
    private readonly bool _forceEmptyState = Environment.GetEnvironmentVariable("SPICA_KG_EMPTY_STATE") is not null;
    private SnapshotData? _snapshot;

    private HostServices? _services;
    private AppStore _store = null!;
    private SpicaKgView _view = null!;
    private ViewAssets _assets = null!;
    private DesktopLyrics? _lyrics;
    private IAudioPlayer? _audio;
    private int _wakeFlag;
    private bool _startupApplied;

    public SpicaKgApp()
    {
        
        _uiText = SpicaGlyphs.All;

        DarkTheme = SpicaKgTheme.Create(ColorScheme.Dark);
        LightTheme = SpicaKgTheme.Create(ColorScheme.Light);

        
        
        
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

    public Theme DarkTheme { get; }

    public Theme LightTheme { get; }

    public ColorScheme? ForcedScheme => _store is { ThemeLight: { } light }
        ? (light ? ColorScheme.Light : ColorScheme.Dark)
        : _forcedScheme;

    
    public bool AnimationsEnabled => !_headless || Environment.GetEnvironmentVariable("SPICA_KG_ANIM") is not null;

    public bool ContentReady => _store.Content is LoadState.Ready or LoadState.Failed;

    
    public bool ShotReady
    {
        get
        {
            bool ready = ContentReady && !_store.HasPendingRequests;
            var player = _store.Player;
            if (ready && player is not null)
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

        
        _assets = ViewAssets.Load(services.ImageStore);
        IMusicBackend musicBackend = CreateBackend();
        
        ISessionStore sessions = _headless || _fixture
            ? new MemorySessionStore(_fixture && Environment.GetEnvironmentVariable("SPICA_KG_SIGNED_IN") is not null
                ? new AuthSession("fixture", "", "", DateTimeOffset.MaxValue,
                    new UserProfile("fixture", "已登录", "已"), BackendState: "fixture")
                : null)
            : new FileSessionStore();
        ILocalStateStore local = _headless || _fixture
            ? new MemoryLocalStateStore()
            : new FileLocalStateStore(forceEmpty: _forceEmptyState);

        
        
        string? audioMode = Environment.GetEnvironmentVariable("SPICA_KG_AUDIO");
        bool useAvPlayer = OperatingSystem.IsMacOS()
            && (audioMode == "avplayer" || (audioMode is null && !_fixture && !_headless));
        _audio = useAvPlayer
            ? new MacAudioPlayer()
            : new VirtualAudioPlayer(_headless ? () => services.Window.Now : null);

        _store = new AppStore(musicBackend, sessions, local, _audio);
        _store.CoverReady += _assets.Register;
        _store.Wake += () => Volatile.Write(ref _wakeFlag, 1);
        _store.Start();
        _view = new SpicaKgView(_store, _assets, _headless);

        
        _lyrics = new DesktopLyrics(_store);
        _lyrics.Attach(services.OpenSatellite(new SatelliteOptions
        {
            Title = "Spica-Kg 桌面歌词",
            Width = (int)SpicaKgTheme.DesktopLyric.Width,
            Height = (int)SpicaKgTheme.DesktopLyric.Height,
            AtlasSize = 2048,
            Transparent = true,
            AlwaysOnTop = true,
            Focusable = false,
            Utility = true,
            X = _store.DesktopLyricsX >= 0 ? _store.DesktopLyricsX : null,
            Y = _store.DesktopLyricsY >= 0 ? _store.DesktopLyricsY : null,
        }, _lyrics));

    }

    
    public FontSession BuildFonts(in FontRecipeContext recipe)
    {
        float uiScale = recipe.Dpi <= 0f ? 1f : recipe.Dpi;
        float[] typeSizes = SpicaKgTheme.PhysicalTypeSizes(uiScale);

        var baker = new FontBaker(recipe.Atlas, recipe.FontPath, 14f, 65536, recipe.PhaseCount);
        baker.BakeRange(32, 126);
        baker.BakeText(recipe.Text);
        baker.EnableOnDemand();

        var bakery = new FontBakery(recipe.Atlas, recipe.FontPath, recipe.Text, 65536, recipe.PhaseCount);

        
        
        foreach (float size in typeSizes)
            bakery.Bake(size, size / uiScale < 18f ? recipe.Text : recipe.CoreText);

        
        
        string[] fontPaths = FontLocator.ResolveAll();
        for (int i = 1; i < fontPaths.Length && i < 4; i++)
        {
            bakery.BakeFallback(fontPaths[i], 14f * uiScale, bakeCharset: false);
            bakery.BakeFallback(fontPaths[i], 22f * uiScale, bakeCharset: false);
        }

        var fonts = new FontSet(baker.Table);
        fonts.SetFactory(size => bakery.Bake(size));

        
        FontBakery? boldBakery = null;
        if (recipe.BoldFontPath is not null)
        {
            boldBakery = new FontBakery(recipe.Atlas, recipe.BoldFontPath, recipe.Text, 65536,
                recipe.PhaseCount, isBold: true);
            if (boldBakery.Bake(14f * uiScale, bakeCharset: false) is not null)
            {
                fonts.SetBoldFactory(size =>
                {
                    var boldTable = boldBakery.Bake(size, bakeCharset: false);
                    if (boldTable is null) return null;
                    
                    var normal = bakery.Bake(size, bakeCharset: size / uiScale < 18f);
                    if (normal is not null) boldTable.AddFallback(normal);
                    return boldTable;
                });
            }
        }

        return new FontSession(baker, bakery, boldBakery, fonts);
    }

    public void Update(in HostFrame frame)
    {
        
        if (Volatile.Read(ref _wakeFlag) == 1)
        {
            Volatile.Write(ref _wakeFlag, 0);
            frame.Context.RequestWakeAt(frame.Context.Now);
        }

        
        var player = _store.Player;
        if (player is not null && _store.Content == LoadState.Ready)
        {
            if (!_startupApplied)
            {
                _startupApplied = true;
                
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
                    _store.Play(player.Daily[0]);
                    if (_autoplaySeek > 0f) _store.Seek(_autoplaySeek);
                }
                if (_startupSearch is { Length: > 0 }) _store.Search(_startupSearch);
                if (_startupLogin) _view.OpenLogin();
                if (_startupLyrics) _store.SetDesktopLyrics(true);
            }
            if (_startupSearch is null && _startupPlaylist >= 0
                && player.Playlists.Length > _startupPlaylist
                && !ReferenceEquals(player.OpenPlaylist, player.Playlists[_startupPlaylist]))
                _store.OpenPlaylist(player.Playlists[_startupPlaylist]);
        }

        _store.Update();
        SpicaKgTheme.Use(frame.Scheme);

        if (_trace && frame.Index % 20 == 0 && _services is { } s)
        {
            Console.WriteLine($"[trace] frame={frame.Index} " +
                              $"glyphRows={s.Renderer.Atlas.GlyphRegionUsedHeight} " +
                              $"imageRows={s.Renderer.Atlas.ImageRegionUsedHeight} draws={s.Renderer.DrawCallsThisFrame} " +
                              $"covers={_assets.LoadedCovers} anim={frame.Context.Anim.Count} " +
                              $"mem={GC.GetTotalMemory(false) / 1048576}MB");
        }
    }

    public void Draw(ref Ui ui) => _view.Draw(ref ui);

    public void Shutdown()
    {
        _store.Flush(force: true);
        _audio?.Dispose();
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
