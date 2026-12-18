using System;
using Spica.Abstractions;
using Spica.Hosting;
using Spica.Platform;
using Spica.Render;
using Spica.Runtime;
using Spica.Text;
using Spica.Widgets;
using SpicaKg.App;

namespace SpicaKg.UI;

// 自绘托盘面板：随封面染色的深浅色浮层卡片，包含封面/歌曲信息、可拖动进度条、
// 紧凑播放控制与带开关的菜单项。
internal sealed class TrayMenu : ISatelliteApp
{
    public const int WindowWidth = 372;
    public const int WindowHeight = 376;

    private const float Margin = 14f;
    private const float CardRadius = 18f;
    private const float ContentPad = 16f;
    private const float HeaderH = 64f;
    private const float CoverRadius = 14f;
    private const float ProgressH = 34f;
    private const float TransportH = 52f;
    private const float RowH = 38f;
    private const float RowRadius = 10f;
    private const float RowGap = 2f;
    private const float ExitGap = 6f;
    private const int CoverPixels = 160;

    private const int IdBase = 0x7B00_0000;
    private const int IdPlay = IdBase + 1;
    private const int IdPrev = IdBase + 2;
    private const int IdNext = IdBase + 3;
    private const int IdLike = IdBase + 4;
    private const int IdMode = IdBase + 5;
    private const int IdSeek = IdBase + 6;
    private const int IdRowWindow = IdBase + 10;
    private const int IdRowLyrics = IdBase + 11;
    private const int IdRowExit = IdBase + 12;

    private static readonly Rect CardBounds = new(Margin, Margin, WindowWidth - Margin * 2f, WindowHeight - Margin * 2f);

    private readonly AppStore _store;
    private readonly ViewAssets _assets;
    private readonly PlatformServices _platform;
    private readonly Func<bool> _isMainWindowVisible;
    private readonly Action _onToggleWindow;
    private readonly Action _onExit;
    private SatelliteWindow? _window;
    private ImageStore? _imageStore;
    private ImageHandle _coverHandle;
    private string _coverKey = "";
    private string _coverPath = "";
    private bool _pendingOpen;
    private int _openX;
    private int _openY;
    private double _openedAt = -10;
    private double _likePopAt = -10;
    private bool _scrubActive;
    private int _scrubTrack = -1;
    private float _scrubProgress;

    public TrayMenu(AppStore store, ViewAssets assets, PlatformServices platform,
        Func<bool> isMainWindowVisible, Action onToggleWindow, Action onExit)
    {
        _store = store;
        _assets = assets;
        _platform = platform;
        _isMainWindowVisible = isMainWindowVisible;
        _onToggleWindow = onToggleWindow;
        _onExit = onExit;
    }

    public void Attach(SatelliteWindow window)
    {
        _window = window;
        _imageStore = window.ImageStore;
    }

    public void RequestOpen(int screenX, int screenY)
    {
        _pendingOpen = true;
        _openX = screenX;
        _openY = screenY;
    }

    private void Close()
    {
        CommitScrub();
        if (_window is not null) _window.Visible = false;
    }

    private void CommitScrub()
    {
        if (!_scrubActive) return;
        float progress = _scrubProgress;
        _scrubActive = false;
        _scrubTrack = -1;
        _scrubProgress = 0f;
        var player = _store.Player;
        if (player is null || player.Playing < 0) return;
        float duration = player.Current.Duration;
        if (duration > 0f) _store.Seek(progress * duration);
    }

    public FontSession BuildFonts(in FontRecipeContext recipe)
    {
        var baker = recipe.CreateBaker(14f, 65536);
        baker.EnableOnDemand();

        var bakery = recipe.CreateBakery(recipe.FontPath, recipe.Text, 65536);
        var body = bakery.Bake(14f, bakeCharset: false);
        var fonts = new FontSet(body ?? baker.Table);
        fonts.SetFactory(size => bakery.BakePhysical(size, bakeCharset: false));

        FontBakery? boldBakery = null;
        if (recipe.BoldFontPath is not null)
        {
            boldBakery = recipe.CreateBakery(recipe.BoldFontPath, recipe.Text, 65536, isBold: true);
            if (boldBakery.Bake(14f, bakeCharset: false) is not null)
            {
                fonts.SetBoldFactory(size =>
                {
                    var boldTable = boldBakery.BakePhysical(size, bakeCharset: false);
                    if (boldTable is null) return null;
                    var normal = bakery.BakePhysical(size, bakeCharset: false);
                    if (normal is not null) boldTable.AddFallback(normal);
                    return boldTable;
                });
            }
        }
        return new FontSession(baker, bakery, boldBakery, fonts);
    }

    public void Update(in HostFrame frame)
    {
        if (_window is not { } window) return;
        bool openedNow = false;
        if (_pendingOpen)
        {
            openedNow = true;
            Open(frame, window);
        }
        if (!window.Visible || openedNow) return;

        var player = _store.Player;
        if (_scrubActive && (player is null || player.Playing != _scrubTrack))
        {
            _scrubActive = false;
            _scrubTrack = -1;
            _scrubProgress = 0f;
        }

        var input = frame.Context.Input;
        bool outside = input.LeftPressed && !CardBounds.Contains(input.MouseX, input.MouseY);
        if (input.EscapePressed || input.FocusLost || outside)
            Close();
    }

    private void Open(in HostFrame frame, SatelliteWindow window)
    {
        _pendingOpen = false;
        _scrubActive = false;
        _scrubTrack = -1;
        float scale = _platform.GetDisplayContentScale(_openX, _openY);
        if (scale <= 0f) scale = window.CoordinateScale;
        if (scale <= 0f) scale = frame.Context.DpiScale > 0f ? frame.Context.DpiScale : 1f;
        int width = Math.Max(1, (int)MathF.Round(WindowWidth * scale));
        int height = Math.Max(1, (int)MathF.Round(WindowHeight * scale));
        int margin = (int)MathF.Round(10f * scale);
        // 右对齐到托盘图标/光标附近，弹出在任务栏上方
        int x = _openX - width + (int)MathF.Round(30f * scale);
        int y = _openY - height - (int)MathF.Round(8f * scale);

        var work = _platform.GetDisplayUsableBounds(_openX, _openY);
        if (work.W > 0f && work.H > 0f)
        {
            int minX = (int)MathF.Round(work.X) + margin;
            int minY = (int)MathF.Round(work.Y) + margin;
            int maxX = (int)MathF.Round(work.Right) - width - margin;
            int maxY = (int)MathF.Round(work.Bottom) - height - margin;
            x = Math.Clamp(x, minX, Math.Max(minX, maxX));
            y = Math.Clamp(y, minY, Math.Max(minY, maxY));
        }

        window.SetPosition(x, y);
        window.Visible = true;
        window.Activate();
        _openedAt = frame.Now;
    }

    public void Draw(ref Ui ui)
    {
        var store = _store;
        var player = store.Player;
        bool ready = player is not null && !ReferenceEquals(player, PlayerState.Empty)
            && store.Content == LoadState.Ready;
        bool hasTrack = ready && player!.Playing >= 0;
        bool playing = hasTrack && player!.IsPlaying;
        bool canPlay = hasTrack || (ready && player!.Daily.Count > 0);
        bool windowVisible = _isMainWindowVisible();
        bool lyricsOn = store.DesktopLyrics;

        var cover = hasTrack ? ResolveCover(player!.Current.Cover) : null;

        float t = ui.Anim(_openedAt, 0.16, EaseKind.OutCubic);
        float appear = 0.7f + 0.3f * t;
        using (ui.PushOpacity(appear))
        using (ui.PushTransform(CardBounds, 0.97f + 0.03f * t, 0f, (1f - t) * 6f))
        {
            DrawPanel(ref ui, player, hasTrack, playing, canPlay, lyricsOn, windowVisible, cover);
        }
    }

    private AtlasRect? ResolveCover(string coverKey)
    {
        if (coverKey.Length == 0)
        {
            ReleaseCover();
            _coverKey = "";
            return null;
        }
        if (!string.Equals(coverKey, _coverKey, StringComparison.Ordinal))
        {
            ReleaseCover();
            _coverKey = coverKey;
            _coverPath = "";
        }
        if (_imageStore is null) return null;
        if (!_assets.TryGetSmallPath(coverKey, out string path))
        {
            _store.RequestCover(coverKey, CoverSlot.Small);
            return null;
        }
        if (string.Equals(path, _coverPath, StringComparison.Ordinal) && _coverHandle.IsValid)
            return _imageStore.TryGet(_coverHandle, out var existing) ? existing : null;

        ReleaseCover();
        _coverPath = path;
        _coverHandle = _imageStore.Request("tray-cover:" + coverKey, path, CoverPixels, CoverPixels,
            ImageFit.Cover, 0f);
        return _coverHandle.IsValid && _imageStore.TryGet(_coverHandle, out var rect) ? rect : null;
    }

    private void ReleaseCover()
    {
        if (_imageStore is not null && _coverHandle.IsValid) _imageStore.Release(_coverHandle);
        _coverHandle = default;
    }

    private void DrawPanel(ref Ui ui, PlayerState? player, bool hasTrack, bool playing, bool canPlay,
        bool lyricsOn, bool windowVisible, AtlasRect? cover)
    {
        bool light = SpicaKgTheme.IsLight;
        var accent = SpicaKgTheme.Accent;
        var accentTo = SpicaKgTheme.GradTo;
        var like = SpicaKgTheme.Like;
        var primaryText = light ? new Color(24, 26, 32) : new Color(246, 247, 250);
        var secondaryText = light ? new Color(104, 110, 124) : new Color(166, 170, 184);
        var line = light ? new Color(0, 0, 0, 16) : new Color(255, 255, 255, 18);
        var border = light ? new Color(0, 0, 0, 24) : new Color(255, 255, 255, 30);
        var hoverFill = light ? new Color(0, 0, 0, 15) : new Color(255, 255, 255, 20);
        var track = light ? new Color(0, 0, 0, 22) : new Color(255, 255, 255, 32);
        var danger = ui.Theme.Palette.Danger;

        var card = CardBounds;
        ui.Shadow(card, CardRadius, new Color(0, 0, 0, light ? (byte)52 : (byte)150), 10f, 3f);
        ui.Box(card, new BoxStyle
        {
            Gradient = Gradient.Vertical(
                light ? new Color(252, 253, 255) : new Color(39, 41, 50),
                light ? new Color(242, 244, 249) : new Color(26, 27, 34)),
            Border = Color.Transparent,
            BorderWidth = 0f,
            Radius = CardRadius,
            Padding = 0f,
        });

        using (ui.ClipRounded(card, CardRadius))
        {
            Color tint = accent;
            if (cover is not null && _imageStore is not null && _coverHandle.IsValid
                && _imageStore.TryGetPalette(_coverHandle, out Color paletteTop, out _))
                tint = Color.Lerp(accent, paletteTop, 0.7f);
            ui.RadialGradient(new Rect(card.X, card.Y, card.W, 190f),
                tint.WithAlpha(light ? 0.15f : 0.24f), Color.Transparent,
                centerU: 0.18f, centerV: 0f, radiusU: 0.9f, radiusV: 1f, falloff: 1.2f);

            float x = card.X + ContentPad;
            float w = card.W - ContentPad * 2f;
            float y = card.Y + ContentPad;

            DrawHeader(ref ui, new Rect(x, y, w, HeaderH), player, hasTrack, playing, cover,
                light, accent, primaryText, secondaryText);
            y += HeaderH + 14f;

            DrawProgress(ref ui, new Rect(x, y, w, ProgressH), player, hasTrack,
                light, accent, accentTo, secondaryText, track);
            y += ProgressH + 10f;

            DrawTransport(ref ui, new Rect(x, y, w, TransportH), player, hasTrack, playing, canPlay,
                light, accent, accentTo, like, primaryText, secondaryText, hoverFill);
            y += TransportH + 10f;

            ui.Hairline(x + 4f, y, w - 8f, false, line);
            y += 1f + 8f;

            var windowRow = new Rect(x, y, w, RowH);
            var lyricsRow = new Rect(x, windowRow.Bottom + RowGap, w, RowH);
            var exitRow = new Rect(x, lyricsRow.Bottom + ExitGap, w, RowH);

            var windowSt = DrawActionRow(ref ui, IdRowWindow, windowRow,
                windowVisible ? IconId.Minimize : IconId.Restore,
                windowVisible ? "隐藏到托盘" : "显示主窗口",
                primaryText, secondaryText, hoverFill, danger, dangerStyle: false);
            if (windowSt.Clicked || windowSt.Activated)
            {
                Close();
                _onToggleWindow();
                return;
            }

            var lyricsSt = DrawToggleRow(ref ui, IdRowLyrics, lyricsRow, IconId.DesktopLyrics,
                "桌面歌词", lyricsOn, primaryText, secondaryText, hoverFill, accent, light);
            if (lyricsSt.Clicked || lyricsSt.Activated)
                _store.SetDesktopLyrics(!_store.DesktopLyrics);

            var exitSt = DrawActionRow(ref ui, IdRowExit, exitRow, IconId.Close, "退出 Spica-Kg",
                primaryText, secondaryText, hoverFill, danger, dangerStyle: true);
            if (exitSt.Clicked || exitSt.Activated)
            {
                Close();
                _onExit();
            }
        }

        ui.Box(card, new BoxStyle
        {
            Fill = Color.Transparent,
            Border = border,
            BorderWidth = 1f,
            Radius = CardRadius,
            Padding = 0f,
        });
    }

    private static void DrawHeader(ref Ui ui, in Rect header, PlayerState? player, bool hasTrack,
        bool playing, AtlasRect? cover, bool light, Color accent, Color primaryText, Color secondaryText)
    {
        var art = new Rect(header.X, header.Y, header.H, header.H);
        ui.Shadow(art, CoverRadius, new Color(0, 0, 0, light ? (byte)32 : (byte)96), 8f, 3f);
        if (cover is { } artCover)
        {
            ui.ImageCoverRounded(artCover, art, CoverRadius);
        }
        else
        {
            ui.Box(art, new BoxStyle
            {
                Gradient = Gradient.Diagonal(
                    light ? new Color(232, 236, 244) : new Color(58, 61, 74),
                    light ? new Color(214, 220, 232) : new Color(39, 41, 52)),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = CoverRadius,
                Padding = 0f,
            });
            ui.Icon(IconId.Music, art.Center(26f, 26f), secondaryText.WithAlpha(0.85f));
        }
        ui.Box(art, new BoxStyle
        {
            Fill = Color.Transparent,
            Border = light ? new Color(0, 0, 0, 28) : new Color(255, 255, 255, 36),
            BorderWidth = 1f,
            Radius = CoverRadius,
            Padding = 0f,
        });

        float textX = art.Right + 12f;
        float rightReserve = hasTrack ? 28f : 0f;
        float textW = MathF.Max(40f, header.Right - textX - rightReserve);
        string title = hasTrack ? player!.Current.Title : "Spica-Kg";
        if (title.Length == 0) title = hasTrack ? "未知歌曲" : "Spica-Kg";
        string artist = hasTrack ? player!.Current.Artist : "选一首歌开始播放";
        if (artist.Length == 0) artist = hasTrack ? "未知歌手" : "";
        ui.TextFit(title, new Rect(textX, header.Y + 10f, textW, 22f), Kit.Txt(primaryText, 15f, bold: true));
        ui.TextFit(artist, new Rect(textX, header.Y + 35f, textW, 18f), Kit.Txt(secondaryText, 12f));

        if (hasTrack)
        {
            if (playing)
            {
                Kit.PlayingBars(ref ui, header.Right - 11f, header.CenterY, accent, true,
                    width: 2.5f, step: 4.5f, minH: 4f, maxH: 12f);
            }
            else
            {
                ui.Icon(IconId.Pause, new Rect(header.Right - 21f, header.CenterY - 8f, 16f, 16f),
                    secondaryText.WithAlpha(0.65f));
            }
        }
    }

    private void DrawProgress(ref Ui ui, in Rect area, PlayerState? player, bool hasTrack,
        bool light, Color accent, Color accentTo, Color secondaryText, Color trackColor)
    {
        float x = area.X;
        float w = area.W;
        float centerY = area.Y + 9f;
        float timeY = area.Y + 18f;
        float duration = hasTrack && player is not null ? MathF.Max(0f, player.Current.Duration) : 0f;
        float shown = 0f;
        float progress = 0f;
        float hoverT = 0f;
        float pressT = 0f;
        bool interactive = hasTrack && player is not null && duration > 0f;

        if (interactive)
        {
            var hit = new Rect(x - 6f, area.Y, w + 12f, 18f);
            var st = ui.Action(IdSeek, hit, focusable: false, focusRadius: 8f);
            if (st.Hovered || st.Held) Interaction.SetCursor(ui.Context, CursorShape.ResizeH);
            hoverT = st.HoverT;
            pressT = st.PressT;
            if (st.Held)
            {
                _scrubActive = true;
                _scrubTrack = player!.Playing;
                float tx = ui.Context.Input.MouseX;
                _scrubProgress = Math.Clamp((tx - x) / w, 0f, 1f);
                progress = _scrubProgress;
                shown = progress * duration;
            }
            else if (_scrubActive && _scrubTrack == player!.Playing)
            {
                float final = _scrubProgress;
                _scrubActive = false;
                _scrubTrack = -1;
                _scrubProgress = 0f;
                _store.Seek(final * duration);
                progress = final;
                shown = final * duration;
            }
            else
            {
                _scrubActive = false;
                shown = player!.Position;
                progress = Math.Clamp(shown / duration, 0f, 1f);
            }
        }
        else
        {
            if (_scrubActive) CommitScrub();
            if (hasTrack && player is not null)
            {
                shown = player.Position;
                if (duration > 0f) progress = Math.Clamp(shown / duration, 0f, 1f);
            }
        }

        float t = MathF.Max(hoverT, pressT);
        float trackH = 4f + 2f * t;
        var trackRect = new Rect(x, centerY - trackH * 0.5f, w, trackH);
        ui.Box(trackRect, Kit.Fill(trackColor, trackH * 0.5f));
        if (progress > 0.001f)
        {
            float fillW = MathF.Min(w, MathF.Max(trackH, w * progress));
            ui.Box(trackRect.Take(fillW, trackH), Kit.Grad(accent, accentTo, trackH * 0.5f));
        }

        if (hasTrack)
        {
            float kx = x + w * progress;
            float kr = 4.5f + 1.5f * hoverT + 1f * pressT;
            if (t > 0.01f) ui.FillCircle(kx, centerY, kr + 4f, accent.WithAlpha(0.16f * t));
            ui.FillCircle(kx, centerY, kr + 0.5f, accent);
            ui.FillCircle(kx, centerY, MathF.Max(1f, kr - 1.5f), Color.White);
        }

        ui.TextTime(shown, new Rect(x, timeY, 42f, 14f), Kit.Txt(secondaryText, 11f));
        ui.TextTime(duration, new Rect(x + w - 42f, timeY, 42f, 14f),
            Kit.Txt(secondaryText, 11f, alignX: 1f));
        if (hasTrack)
        {
            string lyric = CurrentLyricText(player);
            if (lyric.Length > 0)
            {
                ui.TextFit(lyric, new Rect(x + 48f, timeY, w - 96f, 14f),
                    Kit.Txt(secondaryText.WithAlpha(0.9f), 11f, alignX: 0.5f));
            }
        }
    }

    private void DrawTransport(ref Ui ui, in Rect area, PlayerState? player, bool hasTrack, bool playing,
        bool canPlay, bool light, Color accent, Color accentTo, Color like, Color primaryText,
        Color secondaryText, Color hoverFill)
    {
        var mode = player?.Mode ?? PlayMode.Loop;
        var modeRect = new Rect(area.X + 2f, area.CenterY - 18f, 36f, 36f);
        var likeRect = new Rect(area.Right - 38f, area.CenterY - 18f, 36f, 36f);

        const float SideSize = 40f, PlaySize = 48f, Gap = 10f;
        float total = SideSize * 2f + PlaySize + Gap * 2f;
        float startX = area.CenterX - total * 0.5f;
        var prevRect = new Rect(startX, area.CenterY - SideSize * 0.5f, SideSize, SideSize);
        var playRect = new Rect(prevRect.Right + Gap, area.CenterY - PlaySize * 0.5f, PlaySize, PlaySize);
        var nextRect = new Rect(playRect.Right + Gap, area.CenterY - SideSize * 0.5f, SideSize, SideSize);

        var modeSt = ui.Action(IdMode, modeRect, focusable: false, focusRadius: 18f);
        if (modeSt.HoverT > 0.01f)
            ui.Box(modeRect, Kit.Fill(hoverFill.MultiplyAlpha(modeSt.HoverT), 18f));
        bool modeActive = mode != PlayMode.Loop;
        Color modeInk = modeActive
            ? Color.Lerp(accent, accentTo, 0.4f)
            : Color.Lerp(secondaryText, primaryText, modeSt.HoverT);
        if (modeSt.HoverT > 0.01f && modeActive)
            modeInk = Color.Lerp(modeInk, accentTo, 0.35f * modeSt.HoverT);
        ui.Icon(ModeIcon(mode), modeRect.Center(18f, 18f).Offset(0f, modeSt.PressT),
            modeInk);
        if (modeSt.Clicked || modeSt.Activated) _store.CycleMode();

        var prevSt = DrawGhostButton(ref ui, IdPrev, prevRect, IconId.Previous, hasTrack,
            primaryText, secondaryText, hoverFill);
        var playSt = ui.Action(IdPlay, playRect, focusable: false, focusRadius: playRect.W * 0.5f);
        if (canPlay)
        {
            ui.Shadow(playRect, playRect.W * 0.5f, accent.WithAlpha(light ? 0.26f : 0.38f), 10f, 3f);
            ui.Box(playRect, new BoxStyle
            {
                Gradient = Gradient.Horizontal(accent, accentTo),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = playRect.W * 0.5f,
                Padding = 0f,
            });
            if (playSt.HoverT > 0.01f)
                ui.Box(playRect, Kit.Fill(Color.White.WithAlpha(0.12f * playSt.HoverT), playRect.W * 0.5f));
            if (playSt.PressT > 0.01f)
                ui.Box(playRect, Kit.Fill(Color.Black.WithAlpha(0.12f * playSt.PressT), playRect.W * 0.5f));
            ui.Icon(playing ? IconId.Pause : IconId.Play,
                playRect.Center(22f, 22f).Offset(0f, playSt.PressT * 1.2f), Color.White);
        }
        else
        {
            ui.Box(playRect, Kit.Fill(light ? new Color(0, 0, 0, 12) : new Color(255, 255, 255, 14),
                playRect.W * 0.5f));
            ui.Icon(IconId.Play, playRect.Center(22f, 22f), secondaryText.WithAlpha(0.38f));
        }
        var nextSt = DrawGhostButton(ref ui, IdNext, nextRect, IconId.Next, hasTrack,
            primaryText, secondaryText, hoverFill);
        if (canPlay && (playSt.Clicked || playSt.Activated)) _store.TogglePlay();
        if (hasTrack && (prevSt.Clicked || prevSt.Activated)) _store.Prev();
        if (hasTrack && (nextSt.Clicked || nextSt.Activated)) _store.Next();

        bool liked = hasTrack && player!.IsLiked(player.Playing);
        var likeSt = ui.Action(IdLike, likeRect, focusable: false, focusRadius: 18f);
        if (hasTrack)
        {
            if (likeSt.HoverT > 0.01f)
            {
                var fill = (liked ? like.WithAlpha(0.16f) : hoverFill).MultiplyAlpha(likeSt.HoverT);
                ui.Box(likeRect, Kit.Fill(fill, 18f));
            }
            Color likeInk = liked ? like : Color.Lerp(secondaryText, primaryText, likeSt.HoverT);
            float pop = ui.Anim(_likePopAt, 0.28f);
            float bump = pop < 1f ? MathF.Max(0f, MathF.Sin(MathF.PI * pop)) : 0f;
            var icon = liked ? IconId.LikeFilled : IconId.Like;
            var iconRect = likeRect.Center(20f, 20f).Offset(0f, likeSt.PressT * 1.1f);
            if (bump > 0.01f)
            {
                using (ui.PushTransform(iconRect, 1f + 0.16f * bump, 0f, likeSt.PressT * 1.1f))
                    ui.Icon(icon, iconRect, likeInk);
            }
            else
            {
                ui.Icon(icon, iconRect, likeInk);
            }
            if (likeSt.Clicked || likeSt.Activated)
            {
                _store.ToggleLike(player!.Playing);
                _likePopAt = ui.Context.Now;
            }
        }
        else
        {
            ui.Icon(IconId.Like, likeRect.Center(20f, 20f), secondaryText.WithAlpha(0.32f));
        }
    }

    private static WidgetState DrawGhostButton(ref Ui ui, int id, in Rect r, IconId icon, bool enabled,
        Color primaryText, Color secondaryText, Color hoverFill)
    {
        var st = ui.Action(id, r, focusable: false, focusRadius: r.H * 0.5f);
        if (enabled)
        {
            if (st.HoverT > 0.01f)
                ui.Box(r, Kit.Fill(hoverFill.MultiplyAlpha(st.HoverT), r.H * 0.5f));
            float press = st.PressT;
            ui.Icon(icon, r.Center(20f, 20f).Offset(0f, press),
                Color.Lerp(secondaryText, primaryText, st.HoverT));
        }
        else
        {
            ui.Icon(icon, r.Center(20f, 20f), secondaryText.WithAlpha(0.32f));
        }
        return st;
    }

    private static WidgetState DrawActionRow(ref Ui ui, int id, in Rect row, IconId icon, string label,
        Color primaryText, Color secondaryText, Color hoverFill, Color danger, bool dangerStyle)
    {
        var st = ui.Action(id, row, focusable: false, focusRadius: RowRadius);
        float hover = st.HoverT;
        if (hover > 0.01f)
        {
            var fill = dangerStyle ? danger.WithAlpha(0.14f * hover) : hoverFill.MultiplyAlpha(hover);
            ui.Box(row, Kit.Fill(fill, RowRadius));
        }
        float press = st.PressT * 0.8f;
        Color iconColor = dangerStyle
            ? Color.Lerp(secondaryText, danger, hover)
            : Color.Lerp(secondaryText, primaryText, hover);
        Color labelColor = dangerStyle
            ? Color.Lerp(primaryText, danger, hover)
            : primaryText;
        ui.Icon(icon, new Rect(row.X + 10f, row.CenterY - 9f + press, 18f, 18f), iconColor);
        float labelX = row.X + 38f;
        ui.TextFit(label, new Rect(labelX, row.Y + press, row.Right - 12f - labelX, row.H),
            Kit.Txt(labelColor, 13f));
        return st;
    }

    private static WidgetState DrawToggleRow(ref Ui ui, int id, in Rect row, IconId icon, string label,
        bool on, Color primaryText, Color secondaryText, Color hoverFill, Color accent, bool light)
    {
        var st = ui.Action(id, row, focusable: false, focusRadius: RowRadius);
        float hover = st.HoverT;
        if (hover > 0.01f)
            ui.Box(row, Kit.Fill(hoverFill.MultiplyAlpha(hover), RowRadius));
        float press = st.PressT * 0.8f;
        Color iconColor = Color.Lerp(on ? accent : secondaryText, primaryText, hover * 0.6f);
        ui.Icon(icon, new Rect(row.X + 10f, row.CenterY - 9f + press, 18f, 18f), iconColor);
        float labelX = row.X + 38f;
        float switchW = 30f, switchH = 18f;
        var sw = new Rect(row.Right - 10f - switchW, row.CenterY - switchH * 0.5f, switchW, switchH);
        ui.TextFit(label, new Rect(labelX, row.Y + press, sw.X - 10f - labelX, row.H),
            Kit.Txt(primaryText, 13f));

        float onT = ui.AnimValue(IdRowLyrics ^ 0x5EED, on ? 1f : 0f, 0.08f);
        Color offTrack = light ? new Color(0, 0, 0, 36) : new Color(255, 255, 255, 38);
        ui.Box(sw, Kit.Fill(Color.Lerp(offTrack, accent, onT), switchH * 0.5f));
        float knobR = 7f;
        float travel = switchW - knobR * 2f - 4f;
        float knobX = sw.X + 2f + travel * onT + knobR;
        var knob = new Rect(knobX - knobR, sw.CenterY - knobR, knobR * 2f, knobR * 2f);
        ui.Shadow(knob, knobR, new Color(0, 0, 0, light ? (byte)38 : (byte)64), 3f, 1f);
        ui.FillCircle(knobX, sw.CenterY, knobR, Color.White);
        return st;
    }

    private static string CurrentLyricText(PlayerState? player)
    {
        if (player is null || player.Playing < 0) return "";
        var lines = player.LyricsOf(player.Playing);
        int index = player.LyricIndex();
        if ((uint)index >= (uint)lines.Length) return "";
        string text = (lines[index].Text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length == 0 || text == "♪" || text.Contains("暂无歌词", StringComparison.Ordinal)
            || text == player.Current.Title.Trim())
            return "";
        return text;
    }

    private static IconId ModeIcon(PlayMode mode) => mode switch
    {
        PlayMode.Shuffle => IconId.Shuffle,
        PlayMode.Single => IconId.RepeatOne,
        PlayMode.Sequential => IconId.List,
        _ => IconId.Repeat,
    };
}
