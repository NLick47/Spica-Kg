using System;
using System.Collections.Generic;
using System.Threading;
using Spica.Abstractions;
using Spica.Hosting;
using Spica.Runtime;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.UI;

namespace SpicaKg;

internal sealed partial class SpicaKgApp
{
    // 菜单栏状态项文字预算（单位：半角宽度，中文按 2 计）
    private const int StatusMaxUnits = 22;

    private ITrayIcon? _tray;
    private TrayMenu? _trayMenu;
    private readonly Queue<Action> _trayCommands = new();
    private string? _lastTrayToolTip;
    private bool _hideToTrayRequested;
    private bool _trayHintShown;
    private bool _exitRequested;

    // 托盘文本变化很慢，缓存上一次输入避免每帧重新拼字符串（仍每帧调用 SetStatusBar 保留悬停轮询）
    private bool _trayStatusCached;
    private bool _trayStatusLight;
    private bool _trayStatusReady;
    private bool _trayStatusHasTrack;
    private bool _trayStatusPlaying;
    private bool _trayStatusLiked;
    private int _trayStatusTrack = -1;
    private int _trayStatusLyricIndex = -1;
    private LyricLine[]? _trayStatusLyricLines;
    private PlayerState? _trayStatusPlayer;
    private string _trayStatusText = "";
    private Color _trayStatusTextColor;
    private Color _trayStatusMutedColor;
    private bool _trayStatusHasLyric;
    private int _trayStatusLyricLead;
    private int _trayStatusLyricShown;
    private float _trayStatusProgress = float.NaN;
    private TrayStatusBarButton[]? _trayStatusButtons;
    private bool _trayStatusButtonsPlaying;
    private bool _trayStatusButtonsLiked;
    private TrayStatusBarState _trayStatusState;

    private bool _trayToolTipCached;
    private bool _trayToolTipReady;
    private bool _trayToolTipPlaying;
    private int _trayToolTipTrack = -1;
    private PlayerState? _trayToolTipPlayer;
    private string _trayToolTipValue = "Spica-Kg";

    private void SetupTray(HostServices services)
    {
        if (services.Headless || services.Platform is not { } platform) return;
        bool isMac = OperatingSystem.IsMacOS();
        if (isMac)
        {
            // macOS 菜单栏：平时显示歌词（逐字高亮），悬停切换为播放控制，右键走原生菜单
            _tray = platform.CreateTrayIcon(new TrayIconOptions
            {
                ToolTip = "",
                MenuProvider = BuildMacTrayMenu,
                StatusBar = new TrayStatusBarOptions
                {
                    IconPainter = TrayIconArt.RenderLogo,
                    Activated = () => PostTray(ShowMainWindow),
                },
            });
        }
        else
        {
            _tray = platform.CreateTrayIcon(new TrayIconOptions
            {
                ToolTip = "Spica-Kg",
                IconPainter = TrayIconArt.Render,
                NotificationIconPainter = TrayIconArt.RenderAppIcon,
                ContextMenuRequested = OnTrayContextMenu,
                Activated = () => PostTray(ShowMainWindow),
            });
        }
        if (_tray is null) return;

        if (!isMac)
        {
            _trayMenu = new TrayMenu(_store, _assets, platform,
                () => _services?.Window.Visible ?? false,
                () => PostTray(ToggleMainWindow),
                () => PostTray(RequestExitFromTray));
            _trayMenu.Attach(services.OpenSatellite(new SatelliteOptions
            {
                Title = "Spica-Kg 托盘菜单",
                Width = TrayMenu.WindowWidth,
                Height = TrayMenu.WindowHeight,
                AtlasSize = 1024,
                Images = true,
                Transparent = true,
                AlwaysOnTop = true,
                Utility = true,
                Focusable = true,
                X = 0,
                Y = 0,
            }, _trayMenu));
        }

        platform.SetReopenHandler(() => PostTray(ShowMainWindow));
        services.Window.OnCloseRequested = OnWindowCloseRequested;
        UpdateTrayStatusBar();
    }

    private IReadOnlyList<TrayMenuEntry> BuildMacTrayMenu()
    {
        bool visible = _services?.Window.Visible ?? false;
        bool lyricsOn = _store.DesktopLyrics;
        var player = _store.Player;
        bool ready = _store.Content == LoadState.Ready && player is not null
            && !ReferenceEquals(player, PlayerState.Empty);
        bool hasTrack = ready && player is not null && player.Playing >= 0;
        bool playing = hasTrack && player!.IsPlaying;
        bool liked = hasTrack && player!.IsLiked(player.Playing);
        return
        [
            TrayMenuEntry.Item("上一首", () => PostTray(TrayPrevious), hasTrack),
            TrayMenuEntry.Item(playing ? "暂停" : "播放", () => PostTray(TrayPlayPause), ready),
            TrayMenuEntry.Item("下一首", () => PostTray(TrayNext), hasTrack),
            TrayMenuEntry.Item(liked ? "取消喜欢" : "喜欢", () => PostTray(TrayToggleLike), hasTrack),
            TrayMenuEntry.Separator(),
            TrayMenuEntry.Item(visible ? "隐藏主窗口" : "显示主窗口", () => PostTray(ToggleMainWindow)),
            TrayMenuEntry.Separator(),
            TrayMenuEntry.Check("桌面歌词", lyricsOn, () => PostTray(() => _store.SetDesktopLyrics(!_store.DesktopLyrics))),
            TrayMenuEntry.Separator(),
            TrayMenuEntry.Item("退出 Spica-Kg", () => PostTray(RequestExitFromTray)),
        ];
    }

    private void OnTrayContextMenu(int x, int y)
    {
        // 还在 WndProc 事件分发里：只登记，通知收起和菜单打开都放到主循环 Update
        _trayMenu?.RequestOpen(x, y);
        PostTray(() => _tray?.HideNotification());
    }

    // 关闭按钮/Alt+F4 先把关闭请求拦下来，真正隐藏放到 Update 里做，避免在事件分发里重入窗口操作
    private bool OnWindowCloseRequested()
    {
        if (_tray is null || _exitRequested) return false;
        _hideToTrayRequested = true;
        return true;
    }

    private void PostTray(Action command)
    {
        lock (_trayCommands) _trayCommands.Enqueue(command);
    }

    private void DrainTrayCommands()
    {
        while (true)
        {
            Action? command;
            lock (_trayCommands)
            {
                if (_trayCommands.Count == 0) break;
                command = _trayCommands.Dequeue();
            }
            try { command(); }
            catch (Exception ex) { Console.Error.WriteLine("[tray] " + ex.Message); }
        }
    }

    private void UpdateTray()
    {
        DrainTrayCommands();
        if (_services is null) return;
        if (_hideToTrayRequested)
        {
            _hideToTrayRequested = false;
            HideMainWindowToTray(notify: true);
        }
        if (_tray is null) return;
        // 主窗口隐藏后宿主不再调用 Draw，异步结果需要在这里落到 Store
        if (!_services.Window.Visible) _store.Pump();
        UpdateTrayStatusBar();
        if (_tray is ITrayStatusBar) return;
        var player = _store.Player;
        bool ready = _store.Content == LoadState.Ready && player is not null
            && !ReferenceEquals(player, PlayerState.Empty) && player.Playing >= 0;
        int track = ready && player is not null ? player.Playing : -1;
        bool playing = ready && player is not null && player.IsPlaying;
        string toolTip;
        if (_trayToolTipCached && ReferenceEquals(_trayToolTipPlayer, player)
            && _trayToolTipReady == ready && _trayToolTipPlaying == playing && _trayToolTipTrack == track)
        {
            toolTip = _trayToolTipValue;
        }
        else
        {
            toolTip = BuildTrayToolTip();
            _trayToolTipValue = toolTip;
            _trayToolTipReady = ready;
            _trayToolTipPlaying = playing;
            _trayToolTipTrack = track;
            _trayToolTipPlayer = player;
            _trayToolTipCached = true;
        }
        if (string.Equals(toolTip, _lastTrayToolTip, StringComparison.Ordinal)) return;
        _lastTrayToolTip = toolTip;
        _tray.SetToolTip(toolTip);
    }

    private void UpdateTrayStatusBar()
    {
        if (_tray is not ITrayStatusBar statusBar || _services is null) return;
        bool light = _services.Platform?.ColorScheme == ColorScheme.Light;
        var player = _store.Player;
        bool ready = _store.Content == LoadState.Ready && player is not null
            && !ReferenceEquals(player, PlayerState.Empty);
        bool hasTrack = ready && player!.Playing >= 0;
        bool playing = hasTrack && player!.IsPlaying;
        bool liked = hasTrack && player!.IsLiked(player.Playing);
        LyricLine[]? lines = null;
        int lyricIndex = -1;
        int track = -1;
        if (hasTrack && player is not null)
        {
            track = player.Playing;
            lines = player.LyricsOf(track);
            lyricIndex = player.LyricIndex();
        }
        bool contentChanged = !_trayStatusCached || _trayStatusLight != light
            || _trayStatusReady != ready || _trayStatusHasTrack != hasTrack
            || _trayStatusPlaying != playing || _trayStatusLiked != liked
            || _trayStatusTrack != track || _trayStatusLyricIndex != lyricIndex
            || !ReferenceEquals(_trayStatusLyricLines, lines)
            || !ReferenceEquals(_trayStatusPlayer, player);
        if (contentChanged)
        {
            _trayStatusLight = light;
            _trayStatusReady = ready;
            _trayStatusHasTrack = hasTrack;
            _trayStatusPlaying = playing;
            _trayStatusLiked = liked;
            _trayStatusTrack = track;
            _trayStatusLyricIndex = lyricIndex;
            _trayStatusLyricLines = lines;
            _trayStatusPlayer = player;
            _trayStatusTextColor = light ? new Color(0, 118, 188) : new Color(101, 214, 255);
            _trayStatusMutedColor = _trayStatusTextColor.WithAlpha(0.5f);
            BuildTrayStatusLayout(player, hasTrack,
                out _trayStatusText, out _trayStatusHasLyric,
                out _trayStatusLyricLead, out _trayStatusLyricShown);
            if (_trayStatusButtons is null || _trayStatusButtonsPlaying != playing
                || _trayStatusButtonsLiked != liked)
            {
                _trayStatusButtons = BuildTrayStatusButtons(playing, liked);
                _trayStatusButtonsPlaying = playing;
                _trayStatusButtonsLiked = liked;
            }
            _trayStatusProgress = float.NaN;
            _trayStatusCached = true;
        }

        float progress = 0f;
        if (_trayStatusHasLyric && hasTrack && player is not null && lyricIndex >= 0)
        {
            float cursor = player.LyricCursor(lyricIndex);
            float chars = Math.Clamp(cursor - _trayStatusLyricLead, 0f, _trayStatusLyricShown);
            progress = MathF.Floor(chars * 8f) / 8f;
        }
        if (contentChanged || progress != _trayStatusProgress)
        {
            _trayStatusProgress = progress;
            var spans = BuildTrayLyricSpans(_trayStatusText, _trayStatusHasLyric, progress,
                _trayStatusTextColor, _trayStatusMutedColor);
            _trayStatusState = new TrayStatusBarState(
                _trayStatusText, _trayStatusTextColor, spans, _trayStatusButtons);
        }
        statusBar.SetStatusBar(_trayStatusState);
    }

    private TrayStatusBarButton[] BuildTrayStatusButtons(bool playing, bool liked) =>
    [
        new TrayStatusBarButton(IconId.Previous, () => PostTray(TrayPrevious)),
        new TrayStatusBarButton(playing ? IconId.Pause : IconId.Play, () => PostTray(TrayPlayPause)),
        new TrayStatusBarButton(IconId.Next, () => PostTray(TrayNext)),
        new TrayStatusBarButton(liked ? IconId.LikeFilled : IconId.Like, () => PostTray(TrayToggleLike)),
    ];

    // 平时显示当前歌词（可逐字高亮）；没有歌词时显示歌名与歌手。
    private static void BuildTrayStatusLayout(PlayerState? player, bool hasTrack,
        out string text, out bool hasLyric, out int lyricLead, out int lyricShown)
    {
        text = "Spica-Kg - 听我想听";
        hasLyric = false;
        lyricLead = 0;
        lyricShown = 0;
        if (!hasTrack || player is null) return;

        var current = player.Current;
        string title = current.Title.Trim();
        if (title.Length == 0) title = "Spica-Kg";

        string? lyric = null;
        int lead = 0;
        var lines = player.LyricsOf(player.Playing);
        int index = player.LyricIndex();
        if ((uint)index < (uint)lines.Length)
        {
            string raw = lines[index].Text ?? "";
            string normalized = raw.Replace('\r', ' ').Replace('\n', ' ');
            int skip = 0;
            while (skip < normalized.Length && char.IsWhiteSpace(normalized[skip])) skip++;
            string candidate = normalized.Trim();
            if (candidate.Length > 0 && candidate != "♪"
                && candidate != title
                && !candidate.Contains("暂无歌词", StringComparison.Ordinal))
            {
                lyric = candidate;
                lead = skip;
            }
        }

        if (lyric is not null)
        {
            string lyricFit = FitStatusText(lyric, StatusMaxUnits);
            text = lyricFit;
            hasLyric = true;
            lyricLead = lead;
            lyricShown = lyricFit.Length;
            return;
        }

        string artist = current.Artist.Trim();
        text = FitStatusText(artist.Length > 0 ? $"{title} - {artist}" : title, StatusMaxUnits);
    }

    // 应用侧负责歌词逐字高亮语义：把当前进度转换成通用着色范围（已唱 / 进度边界字 / 未唱）。
    private static ReadOnlyMemory<TrayTextSpan> BuildTrayLyricSpans(
        string text, bool hasLyric, float progress, in Color textColor, in Color mutedColor)
    {
        if (!hasLyric || text.Length == 0 || progress >= text.Length) return default;
        int full = Math.Clamp((int)MathF.Floor(progress), 0, text.Length);
        float fraction = progress - full;
        var spans = new TrayTextSpan[3];
        int count = 0;
        if (full > 0) spans[count++] = new TrayTextSpan(0, full, textColor);
        if (fraction > 0.001f && full < text.Length)
        {
            spans[count++] = new TrayTextSpan(full, 1, Color.Lerp(mutedColor, textColor, fraction));
            int restStart = full + 1;
            if (restStart < text.Length)
                spans[count++] = new TrayTextSpan(restStart, text.Length - restStart, mutedColor);
        }
        else if (full < text.Length)
        {
            spans[count++] = new TrayTextSpan(full, text.Length - full, mutedColor);
        }
        return new ReadOnlyMemory<TrayTextSpan>(spans, 0, count);
    }

    private static string FitStatusText(string text, int maxUnits)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length == 0) return "Spica-Kg";
        int units = 0, i = 0;
        for (; i < text.Length; i++)
        {
            int w = text[i] <= 0x7F ? 1 : 2;
            if (units + w > maxUnits) break;
            units += w;
        }
        if (i >= text.Length) return text;
        // 预留省略号宽度（按全角两格），避免截断后反而超出状态栏可用宽度
        int cutUnits = Math.Max(1, maxUnits - 2);
        int cut = 0, used = 0;
        for (; cut < text.Length; cut++)
        {
            int w = text[cut] <= 0x7F ? 1 : 2;
            if (used + w > cutUnits) break;
            used += w;
        }
        return text[..Math.Max(1, cut)].TrimEnd() + "…";
    }

    private void TrayPrevious()
    {
        var player = _store.Player;
        if (player is null || ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0) return;
        _store.Prev();
    }

    private void TrayNext()
    {
        var player = _store.Player;
        if (player is null || ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0) return;
        _store.Next();
    }

    private void TrayPlayPause()
    {
        var player = _store.Player;
        if (player is null || ReferenceEquals(player, PlayerState.Empty)
            || _store.Content != LoadState.Ready) return;
        if (player.Playing >= 0 || player.Daily.Count > 0) _store.TogglePlay();
    }

    private void TrayToggleLike()
    {
        var player = _store.Player;
        if (player is null || ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0) return;
        _store.ToggleLike(player.Playing);
    }

    private void HideMainWindowToTray(bool notify)
    {
        if (_services is null) return;
        if (_tray is null)
        {
            _services.Window.ShouldClose = true;
            return;
        }
        _services.Window.Visible = false;
        if (!notify || _trayHintShown) return;
        _trayHintShown = true;
        _tray.ShowNotification("Spica-Kg", "已最小化到托盘，仍在后台运行。单击托盘图标可恢复窗口。");
    }

    private void ShowMainWindow()
    {
        if (_services is null) return;
        _services.Window.Visible = true;
        _services.Window.Activate();
        Volatile.Write(ref _wakeFlag, 1);
    }

    private void ToggleMainWindow()
    {
        if (_services is null) return;
        if (_services.Window.Visible) HideMainWindowToTray(notify: false);
        else ShowMainWindow();
    }

    private void RequestExitFromTray()
    {
        _exitRequested = true;
        if (_services is not null) _services.Window.ShouldClose = true;
    }

    private string BuildTrayToolTip()
    {
        var player = _store.Player;
        if (_store.Content != LoadState.Ready || player is null
            || ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0)
            return "Spica-Kg";
        var current = player.Current;
        string title = current.Title.Length > 0 ? current.Title : "Spica-Kg";
        string state = player.IsPlaying ? "" : " · 已暂停";
        string text = current.Artist.Length > 0
            ? $"{title} - {current.Artist}{state}"
            : $"{title}{state}";
        if (text.Length > 100) text = text[..99] + "…";
        return "Spica-Kg · " + text;
    }

    private void ShutdownTray()
    {
        _services?.Platform?.SetReopenHandler(null);
        _tray?.Dispose();
        _tray = null;
        _trayMenu = null;
        if (_services is not null) _services.Window.OnCloseRequested = null;
    }
}
