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

// 自绘托盘面板：克制的深色/浅色卡片，真实专辑封面 + 紧凑播放控制 + 菜单项。
internal sealed class TrayMenu : ISatelliteApp
{
    public const int WindowWidth = 288;
    public const int WindowHeight = 268;

    private const float CardPad = 12f;
    private const float CardW = 264f;
    private const float CardH = 244f;
    private const float CardRadius = 14f;
    private const float ContentPad = 10f;
    private const float HeaderH = 48f;
    private const float TransportH = 32f;
    private const float RowH = 34f;
    private const int CoverPixels = 128;

    private const int IdBase = 0x7B00_0000;
    private const int IdPlay = IdBase + 1;
    private const int IdPrev = IdBase + 2;
    private const int IdNext = IdBase + 3;
    private const int IdRowWindow = IdBase + 10;
    private const int IdRowLyrics = IdBase + 11;
    private const int IdRowExit = IdBase + 12;

    private static readonly Rect CardBounds = new(CardPad, CardPad, CardW, CardH);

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
        if (_window is not null) _window.Visible = false;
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

        var input = frame.Context.Input;
        bool outside = input.LeftPressed && !CardBounds.Contains(input.MouseX, input.MouseY);
        if (input.EscapePressed || input.FocusLost || outside)
            Close();
    }

    private void Open(in HostFrame frame, SatelliteWindow window)
    {
        _pendingOpen = false;
        float scale = _platform.GetDisplayContentScale(_openX, _openY);
        if (scale <= 0f) scale = frame.Context.DpiScale > 0f ? frame.Context.DpiScale : 1f;
        int width = Math.Max(1, (int)MathF.Round(WindowWidth * scale));
        int height = Math.Max(1, (int)MathF.Round(WindowHeight * scale));
        int margin = (int)MathF.Round(10f * scale);
        int x = _openX - width + (int)MathF.Round(20f * scale);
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

        float t = ui.Anim(_openedAt, 0.14, EaseKind.OutCubic);
        float appear = 0.6f + 0.4f * t;
        var windowBounds = new Rect(0f, 0f, WindowWidth, WindowHeight);
        using (ui.PushOpacity(appear))
        using (ui.PushTransform(windowBounds, 1f, 0f, (1f - t) * 4f))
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
        var primaryText = light ? new Color(24, 26, 32) : new Color(244, 245, 249);
        var secondaryText = light ? new Color(108, 113, 126) : new Color(154, 157, 170);
        var line = light ? new Color(0, 0, 0, 18) : new Color(255, 255, 255, 20);
        var hoverFill = light ? new Color(0, 0, 0, 13) : new Color(255, 255, 255, 18);
        var danger = ui.Theme.Palette.Danger;

        var card = CardBounds;
        ui.Shadow(card, CardRadius, new Color(0, 0, 0, light ? (byte)54 : (byte)132), 8f, 3f);
        ui.Box(card, new BoxStyle
        {
            Fill = light ? new Color(250, 251, 253) : new Color(33, 34, 40),
            Border = light ? new Color(0, 0, 0, 26) : new Color(255, 255, 255, 30),
            BorderWidth = 1f,
            Radius = CardRadius,
            Padding = 0f,
        });

        float x = card.X + ContentPad;
        float w = card.W - ContentPad * 2f;
        float y = card.Y + ContentPad;

        // 歌曲信息：真实封面 + 两行文字
        var header = new Rect(x, y, w, HeaderH);
        var art = new Rect(header.X, header.Y, HeaderH, HeaderH);
        if (cover is { } artCover)
        {
            ui.ImageCoverRounded(artCover, art, 9f);
            ui.Box(art, new BoxStyle
            {
                Fill = Color.Transparent,
                Border = light ? new Color(0, 0, 0, 26) : new Color(255, 255, 255, 30),
                BorderWidth = 1f,
                Radius = 9f,
                Padding = 0f,
            });
        }
        else
        {
            ui.Box(art, new BoxStyle
            {
                Fill = light ? new Color(0, 0, 0, 14) : new Color(255, 255, 255, 16),
                Border = line,
                BorderWidth = 1f,
                Radius = 9f,
                Padding = 0f,
            });
            ui.Icon(IconId.Music, art.Center(20f, 20f), secondaryText);
        }

        float textX = art.Right + 10f;
        float textW = MathF.Max(40f, header.Right - textX - 22f);
        string title = hasTrack ? player!.Current.Title : "Spica-Kg";
        if (title.Length == 0) title = hasTrack ? "未知歌曲" : "Spica-Kg";
        string subtitle = hasTrack ? player!.Current.Artist : "选一首歌开始播放";
        if (subtitle.Length == 0) subtitle = hasTrack ? "未知歌手" : "";
        ui.TextFit(title, new Rect(textX, header.Y + 5f, textW, 20f), Kit.Txt(primaryText, 14f, bold: true));
        ui.TextFit(subtitle, new Rect(textX, header.Y + 27f, textW, 16f), Kit.Txt(secondaryText, 11f));
        if (playing)
        {
            Kit.PlayingBars(ref ui, header.Right - 12f, header.CenterY, accent, true,
                width: 2f, step: 3.5f, minH: 3f, maxH: 9f);
        }

        y = header.Bottom + 8f;
        DrawTransport(ref ui, new Rect(x, y, w, TransportH), hasTrack, playing, canPlay,
            light, accent, primaryText, secondaryText, hoverFill);

        float sep1Y = y + TransportH + 9f;
        ui.Hairline(x + 2f, sep1Y, w - 4f, false, line);
        float rowY = sep1Y + 1f + 7f;

        var windowRow = new Rect(x, rowY, w, RowH);
        var windowSt = DrawRow(ref ui, IdRowWindow, windowRow, windowVisible ? IconId.Minimize : IconId.Restore,
            windowVisible ? "隐藏到托盘" : "显示主窗口", primaryText, secondaryText, hoverFill, danger, false);
        if (windowSt.Clicked || windowSt.Activated)
        {
            Close();
            _onToggleWindow();
            return;
        }

        var lyricsRow = new Rect(x, windowRow.Bottom + 2f, w, RowH);
        var lyricsSt = DrawRow(ref ui, IdRowLyrics, lyricsRow, IconId.DesktopLyrics, "桌面歌词",
            primaryText, secondaryText, hoverFill, danger, false);
        if (lyricsOn)
            ui.Icon(IconId.Check, new Rect(lyricsRow.Right - 10f - 16f, lyricsRow.CenterY - 8f, 16f, 16f), accent);
        if (lyricsSt.Clicked || lyricsSt.Activated)
            _store.SetDesktopLyrics(!_store.DesktopLyrics);

        float sep2Y = lyricsRow.Bottom + 7f;
        ui.Hairline(x + 2f, sep2Y, w - 4f, false, line);
        var exitRow = new Rect(x, sep2Y + 1f + 6f, w, RowH);
        var exitSt = DrawRow(ref ui, IdRowExit, exitRow, IconId.Close, "退出 Spica-Kg",
            primaryText, secondaryText, hoverFill, danger, true);
        if (exitSt.Clicked || exitSt.Activated)
        {
            Close();
            _onExit();
        }
    }

    private void DrawTransport(ref Ui ui, in Rect area, bool hasTrack, bool playing, bool canPlay,
        bool light, Color accent, Color primaryText, Color secondaryText, Color hoverFill)
    {
        const float ButtonW = 34f, Gap = 8f;
        float total = ButtonW * 3f + Gap * 2f;
        float startX = area.X + (area.W - total) * 0.5f;
        float buttonY = area.Y;
        var prevRect = new Rect(startX, buttonY, ButtonW, area.H);
        var playRect = new Rect(startX + ButtonW + Gap, buttonY, ButtonW, area.H);
        var nextRect = new Rect(startX + (ButtonW + Gap) * 2f, buttonY, ButtonW, area.H);

        var prevSt = DrawGhostButton(ref ui, IdPrev, prevRect, IconId.Previous, hasTrack,
            primaryText, secondaryText, hoverFill);
        var playSt = ui.Action(IdPlay, playRect, focusable: false, focusRadius: 9f);
        if (canPlay)
        {
            ui.Box(playRect, Kit.Fill(accent, 9f));
            if (playSt.HoverT > 0.01f)
                ui.Box(playRect, Kit.Fill(Color.White.WithAlpha(0.10f * playSt.HoverT), 9f));
            if (playSt.PressT > 0.01f)
                ui.Box(playRect, Kit.Fill(Color.Black.WithAlpha(0.12f * playSt.PressT), 9f));
            float press = playSt.PressT;
            ui.Icon(playing ? IconId.Pause : IconId.Play,
                playRect.Center(16f, 16f).Offset(0f, press), Color.White);
        }
        else
        {
            ui.Box(playRect, new BoxStyle
            {
                Fill = light ? new Color(0, 0, 0, 12) : new Color(255, 255, 255, 14),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = 9f,
                Padding = 0f,
            });
            ui.Icon(IconId.Play, playRect.Center(16f, 16f), secondaryText.WithAlpha(0.4f));
        }
        var nextSt = DrawGhostButton(ref ui, IdNext, nextRect, IconId.Next, hasTrack,
            primaryText, secondaryText, hoverFill);

        if (canPlay && (playSt.Clicked || playSt.Activated)) _store.TogglePlay();
        if (hasTrack && (prevSt.Clicked || prevSt.Activated)) _store.Prev();
        if (hasTrack && (nextSt.Clicked || nextSt.Activated)) _store.Next();
    }

    private static WidgetState DrawGhostButton(ref Ui ui, int id, in Rect r, IconId icon, bool enabled,
        Color primaryText, Color secondaryText, Color hoverFill)
    {
        var st = ui.Action(id, r, focusable: false, focusRadius: 8f);
        if (enabled)
        {
            if (st.HoverT > 0.01f)
            {
                var fill = new Color(hoverFill.R, hoverFill.G, hoverFill.B, (byte)(hoverFill.A * st.HoverT));
                ui.Box(r, Kit.Fill(fill, 8f));
            }
            float press = st.PressT;
            ui.Icon(icon, r.Center(16f, 16f).Offset(0f, press),
                Color.Lerp(secondaryText, primaryText, st.HoverT));
        }
        else
        {
            ui.Icon(icon, r.Center(16f, 16f), secondaryText.WithAlpha(0.36f));
        }
        return st;
    }

    private static WidgetState DrawRow(ref Ui ui, int id, in Rect row, IconId icon, string label,
        Color primaryText, Color secondaryText, Color hoverFill, Color danger, bool dangerStyle)
    {
        var st = ui.Action(id, row, focusable: false, focusRadius: 8f);
        float hover = st.HoverT;
        if (hover > 0.01f)
        {
            if (dangerStyle)
            {
                ui.Box(row, Kit.Fill(danger.WithAlpha(0.14f * hover), 8f));
            }
            else
            {
                var fill = new Color(hoverFill.R, hoverFill.G, hoverFill.B, (byte)(hoverFill.A * hover));
                ui.Box(row, Kit.Fill(fill, 8f));
            }
        }
        float press = st.PressT;
        Color iconColor = dangerStyle
            ? Color.Lerp(secondaryText, danger, hover)
            : Color.Lerp(secondaryText, primaryText, hover);
        Color labelColor = dangerStyle
            ? Color.Lerp(primaryText, danger, hover)
            : primaryText;
        ui.Icon(icon, new Rect(row.X + 8f, row.CenterY - 8f + press, 16f, 16f), iconColor);
        float labelX = row.X + 32f;
        ui.TextFit(label, new Rect(labelX, row.Y + press, row.Right - 10f - labelX, row.H),
            Kit.Txt(labelColor, 13f));
        return st;
    }
}
