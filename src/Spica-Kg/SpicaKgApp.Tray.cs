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
    private const int StatusEllipsisUnits = 2;
    // 长歌词滚动时，让当前进度保持在窗口左侧约 2/3 处，留出后续歌词
    private const float StatusFollowUnits = 14f;

    // 菜单栏文字统一用白色，只把已唱进度换成暖金色高亮，避免主题切换时出现难看或看不清的黑色
    private static readonly Color StatusBarTextColor = new(255, 255, 255);
    private static readonly Color StatusBarProgressColor = new(255, 221, 128);

    private ITrayIcon? _tray;
    private TrayMenu? _trayMenu;
    private bool _trayLyricsShown;
    private long _nextTrayRetryAt;
    private bool _traySetupFailureLogged;
    private readonly Queue<Action> _trayCommands = new();
    private string? _lastTrayToolTip;
    private bool _hideToTrayRequested;
    private bool _exitRequested;

    // 托盘文本变化很慢，缓存上一次输入避免每帧重新拼字符串（仍每帧调用 SetStatusBar 保留悬停轮询）
    private bool _trayStatusCached;
    private bool _trayStatusReady;
    private bool _trayStatusHasTrack;
    private bool _trayStatusPlaying;
    private bool _trayStatusLiked;
    private int _trayStatusTrack = -1;
    private int _trayStatusLyricIndex = -1;
    private LyricLine[]? _trayStatusLyricLines;
    private PlayerState? _trayStatusPlayer;
    private string _trayStatusText = "";
    private string _trayStatusLyric = "";
    private int _trayStatusLyricLead;
    private int _trayStatusLyricStart;
    private int _trayStatusLyricEnd;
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
        if (services.Headless || services.Platform is null) return;
        // 首次创建失败时也先接管关闭请求，并在 UpdateTray 中定时重试创建托盘图标；
        // 重试成功前 _tray 为空，关闭请求仍按原有逻辑放行退出，避免藏进没有图标的托盘。
        services.Window.OnCloseRequested = OnWindowCloseRequested;
        if (!TryCreateTray(services) && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
            _nextTrayRetryAt = Environment.TickCount64 + 1000;
    }

    private bool TryCreateTray(HostServices services)
    {
        if (services.Headless || services.Platform is not { } platform) return false;
        bool isMac = OperatingSystem.IsMacOS();
        bool showTrayLyrics = isMac && _store.TrayLyrics;
        ITrayIcon? tray;
        try
        {
            if (showTrayLyrics)
            {
                // macOS 菜单栏：平时显示歌词（逐字高亮），悬停切换为播放控制，右键走原生菜单
                tray = platform.CreateTrayIcon(new TrayIconOptions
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
            else if (isMac)
            {
                tray = platform.CreateTrayIcon(new TrayIconOptions
                {
                    ToolTip = "Spica-Kg",
                    IconPainter = TrayIconArt.RenderLogo,
                    MenuProvider = BuildMacTrayMenu,
                    Activated = () => PostTray(ShowMainWindow),
                });
            }
            else
            {
                tray = platform.CreateTrayIcon(new TrayIconOptions
                {
                    ToolTip = "Spica-Kg",
                    IconPainter = TrayIconArt.Render,
                    NotificationIconPainter = TrayIconArt.RenderAppIcon,
                    ContextMenuRequested = OnTrayContextMenu,
                    Activated = () => PostTray(ShowMainWindow),
                });
            }
        }
        catch (Exception ex)
        {
            ReportTraySetupFailure("create failed: " + ex.Message);
            return false;
        }
        if (tray is null)
        {
            ReportTraySetupFailure("create returned null");
            return false;
        }

        TrayMenu? menu = null;
        if (!isMac)
        {
            try
            {
                menu = new TrayMenu(_store, _assets, platform,
                    () => _services?.Window.Visible ?? false,
                    () => PostTray(ToggleMainWindow),
                    () => PostTray(RequestExitFromTray));
                menu.Attach(services.OpenSatellite(new SatelliteOptions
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
                }, menu));
            }
            catch (Exception ex)
            {
                tray.Dispose();
                ReportTraySetupFailure("menu setup failed: " + ex.Message);
                return false;
            }
        }

        _tray = tray;
        _trayMenu = menu;
        _trayLyricsShown = showTrayLyrics;
        _traySetupFailureLogged = false;
        platform.SetReopenHandler(() => PostTray(ShowMainWindow));
        UpdateTrayStatusBar();
        return true;
    }

    private void RebuildTray()
    {
        if (_services is null) return;
        _tray?.Dispose();
        _tray = null;
        _trayMenu = null;
        _trayLyricsShown = false;
        _trayStatusCached = false;
        _lastTrayToolTip = null;
        _trayToolTipCached = false;
        if (!TryCreateTray(_services))
            _nextTrayRetryAt = Environment.TickCount64 + 1000;
    }

    private void ReportTraySetupFailure(string message)
    {
        if (_traySetupFailureLogged) return;
        _traySetupFailureLogged = true;
        Console.Error.WriteLine("[tray] " + message + "; will retry");
    }

    private IReadOnlyList<TrayMenuEntry> BuildMacTrayMenu()
    {
        bool visible = _services?.Window.Visible ?? false;
        bool lyricsOn = _store.DesktopLyrics;
        bool trayLyricsOn = _store.TrayLyrics;
        var player = _store.Player;
        bool ready = _store.Content == LoadState.Ready
            && !ReferenceEquals(player, PlayerState.Empty);
        bool hasTrack = ready && player.Playing >= 0;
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
            TrayMenuEntry.Check("菜单栏歌词", trayLyricsOn, () => PostTray(() => _store.SetTrayLyrics(!_store.TrayLyrics))),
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
        if (_tray is null && !_exitRequested && !_services.Headless && _services.Platform is not null
            && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
        {
            long now = Environment.TickCount64;
            if (now >= _nextTrayRetryAt)
            {
                _nextTrayRetryAt = now + 1000;
                TryCreateTray(_services);
            }
        }
        if (_tray is not null && OperatingSystem.IsMacOS() && _trayLyricsShown != _store.TrayLyrics)
            RebuildTray();
        if (_hideToTrayRequested)
        {
            _hideToTrayRequested = false;
            HideMainWindowToTray();
        }
        if (_tray is null) return;
        // 主窗口隐藏后宿主不再调用 Draw，异步结果需要在这里落到 Store
        if (!_services.Window.Visible) _store.Pump();
        UpdateTrayStatusBar();
        if (_trayLyricsShown) return;
        var player = _store.Player;
        bool ready = _store.Content == LoadState.Ready
            && !ReferenceEquals(player, PlayerState.Empty) && player.Playing >= 0;
        int track = ready  ? player.Playing : -1;
        bool playing = ready && player.IsPlaying;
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
        if (!_trayLyricsShown || _tray is not ITrayStatusBar statusBar || _services is null) return;
        var player = _store.Player;
        bool ready = _store.Content == LoadState.Ready
            && !ReferenceEquals(player, PlayerState.Empty);
        bool hasTrack = ready && player!.Playing >= 0;
        bool playing = hasTrack && player!.IsPlaying;
        bool liked = hasTrack && player!.IsLiked(player.Playing);
        LyricLine[]? lines = null;
        int lyricIndex = -1;
        int track = -1;
        if (hasTrack )
        {
            track = player.Playing;
            lines = player.LyricsOf(track);
            lyricIndex = player.LyricIndex();
        }
        bool contentChanged = !_trayStatusCached
            || _trayStatusReady != ready || _trayStatusHasTrack != hasTrack
            || _trayStatusPlaying != playing || _trayStatusLiked != liked
            || _trayStatusTrack != track || _trayStatusLyricIndex != lyricIndex
            || !ReferenceEquals(_trayStatusLyricLines, lines)
            || !ReferenceEquals(_trayStatusPlayer, player);
        if (contentChanged)
        {
            _trayStatusReady = ready;
            _trayStatusHasTrack = hasTrack;
            _trayStatusPlaying = playing;
            _trayStatusLiked = liked;
            _trayStatusTrack = track;
            _trayStatusLyricIndex = lyricIndex;
            _trayStatusLyricLines = lines;
            _trayStatusPlayer = player;
            BuildTrayStatusLayout(player, hasTrack,
                out _trayStatusText, out _trayStatusLyric, out _trayStatusLyricLead);
            _trayStatusLyricStart = 0;
            _trayStatusLyricEnd = _trayStatusLyric.Length;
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

        bool hasLyric = _trayStatusLyric.Length > 0;
        float progress = 0f;
        bool windowChanged = false;
        if (hasLyric && hasTrack && lyricIndex >= 0)
        {
            float cursor = Math.Clamp(player.LyricCursor(lyricIndex) - _trayStatusLyricLead,
                0f, _trayStatusLyric.Length);
            windowChanged = UpdateTrayLyricWindow(cursor, out float displayCursor);
            progress = MathF.Floor(displayCursor * 8f) / 8f;
            if (progress > _trayStatusText.Length) progress = _trayStatusText.Length;
        }
        if (contentChanged || windowChanged || progress != _trayStatusProgress)
        {
            _trayStatusProgress = progress;
            var spans = BuildTrayLyricSpans(_trayStatusText, hasLyric, progress,
                StatusBarProgressColor, StatusBarTextColor);
            _trayStatusState = new TrayStatusBarState(
                _trayStatusText, StatusBarTextColor, spans, _trayStatusButtons);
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

    // 平时显示当前歌词（可逐字高亮、过长自动滚动）；没有歌词时显示歌名与歌手。
    private static void BuildTrayStatusLayout(PlayerState? player, bool hasTrack,
        out string text, out string lyric, out int lyricLead)
    {
        text = "Spica-Kg - 听我想听";
        lyric = "";
        lyricLead = 0;
        if (!hasTrack || player is null) return;

        var current = player.Current;
        string title = current.Title.Trim();
        if (title.Length == 0) title = "Spica-Kg";

        string? currentLyric = null;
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
                currentLyric = candidate;
                lead = skip;
            }
        }

        if (currentLyric is not null)
        {
            text = currentLyric;
            lyric = currentLyric;
            lyricLead = lead;
            return;
        }

        string artist = current.Artist.Trim();
        text = FitStatusText(artist.Length > 0 ? $"{title} - {artist}" : title, StatusMaxUnits);
    }

    // 按当前进度计算可见歌词窗口：短歌词完整显示，过长时播放进度接近右侧后自动向左滚动。
    private bool UpdateTrayLyricWindow(float cursor, out float displayCursor)
    {
        string lyric = _trayStatusLyric;
        int len = lyric.Length;
        if (StatusTextUnits(lyric) <= StatusMaxUnits)
        {
            bool textChanged = !string.Equals(_trayStatusText, lyric, StringComparison.Ordinal);
            _trayStatusText = lyric;
            _trayStatusLyricStart = 0;
            _trayStatusLyricEnd = len;
            displayCursor = Math.Clamp(cursor, 0f, len);
            return textChanged;
        }

        float cursorUnits = StatusCursorUnits(lyric, cursor);
        int start = StatusWindowStart(lyric, MathF.Max(0f, cursorUnits - StatusFollowUnits));
        // 临近行尾时让窗口贴住结尾，避免停在半截；末尾没有省略号空间时自动回收
        int tailStart = StatusTailStart(lyric, StatusMaxUnits - StatusEllipsisUnits);
        if (start > tailStart) start = tailStart;
        int end = StatusWindowEnd(lyric, start, StatusMaxUnits);

        bool changed = start != _trayStatusLyricStart || end != _trayStatusLyricEnd
            || string.IsNullOrEmpty(_trayStatusText);
        if (changed)
        {
            _trayStatusLyricStart = start;
            _trayStatusLyricEnd = end;
            _trayStatusText = BuildStatusWindowText(lyric, start, end);
        }
        int prefix = start > 0 ? 1 : 0;
        displayCursor = prefix + Math.Clamp(cursor - start, 0f, end - start);
        if (displayCursor > _trayStatusText.Length) displayCursor = _trayStatusText.Length;
        return changed;
    }

    private static int StatusCharUnits(char c) => c <= 0x7F ? 1 : 2;

    private static int StatusTextUnits(string text)
    {
        int units = 0;
        for (int i = 0; i < text.Length; i++) units += StatusCharUnits(text[i]);
        return units;
    }

    private static float StatusCursorUnits(string text, float cursor)
    {
        if (cursor <= 0f) return 0f;
        if (cursor >= text.Length) return StatusTextUnits(text);
        int full = (int)MathF.Floor(cursor);
        float units = 0f;
        for (int i = 0; i < full; i++) units += StatusCharUnits(text[i]);
        float frac = cursor - full;
        if (frac > 0f) units += frac * StatusCharUnits(text[full]);
        return units;
    }

    // 返回起始下标 s，使窗口左缘累计宽度不小于 startUnits（按字符边界滚动，避免每帧抖动）
    private static int StatusWindowStart(string text, float startUnits)
    {
        if (startUnits <= 0f) return 0;
        float units = 0f;
        for (int i = 0; i < text.Length; i++)
        {
            if (units >= startUnits) return i;
            units += StatusCharUnits(text[i]);
        }
        return Math.Max(0, text.Length - 1);
    }

    // 返回最早的起点，使行尾内容（含前置省略号）恰好能放进状态条
    private static int StatusTailStart(string text, int maxUnits)
    {
        int units = 0;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            int w = StatusCharUnits(text[i]);
            if (units + w > maxUnits) return i + 1;
            units += w;
        }
        return 0;
    }

    private static int StatusWindowEnd(string text, int start, int maxUnits)
    {
        int available = maxUnits - (start > 0 ? StatusEllipsisUnits : 0);
        int units = 0;
        int end = start;
        while (end < text.Length)
        {
            int w = StatusCharUnits(text[end]);
            if (units + w > available) break;
            units += w;
            end++;
        }
        if (end >= text.Length) return end;
        // 后面还有内容：回收末尾字符宽度给省略号腾位置，避免行尾剩余几个窄字符时被卡住显示不全
        while (end > start && units + StatusEllipsisUnits > available)
        {
            end--;
            units -= StatusCharUnits(text[end]);
        }
        return end;
    }

    private static string BuildStatusWindowText(string lyric, int start, int end)
    {
        bool leading = start > 0;
        bool trailing = end < lyric.Length;
        if (!leading && !trailing) return lyric;
        int length = end - start + (leading ? 1 : 0) + (trailing ? 1 : 0);
        Span<char> buffer = stackalloc char[length];
        int pos = 0;
        if (leading) buffer[pos++] = '…';
        lyric.AsSpan(start, end - start).CopyTo(buffer[pos..]);
        pos += end - start;
        if (trailing) buffer[pos] = '…';
        return new string(buffer);
    }

    // 应用侧负责歌词逐字高亮语义：把当前进度转换成通用着色范围（已唱 / 进度边界字 / 未唱）。
    private static ReadOnlyMemory<TrayTextSpan> BuildTrayLyricSpans(
        string text, bool hasLyric, float progress, in Color progressColor, in Color baseColor)
    {
        if (!hasLyric || text.Length == 0) return default;
        if (progress >= text.Length)
            return new ReadOnlyMemory<TrayTextSpan>([new TrayTextSpan(0, text.Length, progressColor)]);
        int full = Math.Clamp((int)MathF.Floor(progress), 0, text.Length);
        float fraction = progress - full;
        var spans = new TrayTextSpan[3];
        int count = 0;
        if (full > 0) spans[count++] = new TrayTextSpan(0, full, progressColor);
        if (fraction > 0.001f && full < text.Length)
        {
            spans[count++] = new TrayTextSpan(full, 1, Color.Lerp(baseColor, progressColor, fraction));
            int restStart = full + 1;
            if (restStart < text.Length)
                spans[count++] = new TrayTextSpan(restStart, text.Length - restStart, baseColor);
        }
        else if (full < text.Length)
        {
            spans[count++] = new TrayTextSpan(full, text.Length - full, baseColor);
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
            int w = StatusCharUnits(text[i]);
            if (units + w > maxUnits) break;
            units += w;
        }
        if (i >= text.Length) return text;
        // 预留省略号宽度（按全角两格），避免截断后反而超出状态栏可用宽度
        int cutUnits = Math.Max(1, maxUnits - StatusEllipsisUnits);
        int cut = 0, used = 0;
        for (; cut < text.Length; cut++)
        {
            int w = StatusCharUnits(text[cut]);
            if (used + w > cutUnits) break;
            used += w;
        }
        return text[..Math.Max(1, cut)].TrimEnd() + "…";
    }

    private void TrayPrevious()
    {
        var player = _store.Player;
        if (ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0) return;
        _store.Prev();
    }

    private void TrayNext()
    {
        var player = _store.Player;
        if (ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0) return;
        _store.Next();
    }

    private void TrayPlayPause()
    {
        var player = _store.Player;
        if (ReferenceEquals(player, PlayerState.Empty)
            || _store.Content != LoadState.Ready) return;
        if (player.Playing >= 0 || player.Daily.Count > 0) _store.TogglePlay();
    }

    private void TrayToggleLike()
    {
        var player = _store.Player;
        if (ReferenceEquals(player, PlayerState.Empty) || player.Playing < 0) return;
        _store.ToggleLike(player.Playing);
    }

    private void HideMainWindowToTray()
    {
        if (_services is null) return;
        if (_tray is null)
        {
            _services.Window.ShouldClose = true;
            return;
        }
        bool wasVisible = _services.Window.Visible;
        _services.Window.Visible = false;
        if (wasVisible) OnMainWindowHidden();
    }

    private void ShowMainWindow()
    {
        if (_services is null) return;
        OnMainWindowShown();
        _services.Window.Visible = true;
        _services.Window.Activate();
        Volatile.Write(ref _wakeFlag, 1);
    }

    private void ToggleMainWindow()
    {
        if (_services is null) return;
        if (_services.Window.Visible) HideMainWindowToTray();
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
        _trayLyricsShown = false;
        if (_services is not null) _services.Window.OnCloseRequested = null;
    }
}
