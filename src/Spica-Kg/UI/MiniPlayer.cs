using System;
using Spica.Abstractions;
using Spica.Hosting;
using Spica.Platform;
using Spica.Render;
using Spica.Runtime;
using Spica.Text;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;

internal sealed class MiniPlayer : IWindowApp
{
    internal const float WindowWidth = CardWidth + Margin * 2f;

    internal static float WindowHeightFor(bool lyrics)
        => (lyrics ? CardHeightLyrics : CardHeightPure) + Margin * 2f;

    private static readonly string[] BilingualLabels = ["原文", "双语"];

    private const float Margin = 20f;
    private const float CardWidth = 360f;
    private const float CardHeightLyrics = 146f;
    private const float CardHeightPure = 116f;
    private const float CardRadius = 20f;
    private const float CardPadX = 14f;
    private const float CardPadY = 12f;
    private const float CoverLyrics = 104f;
    private const float CoverPure = 84f;
    private const float CoverGap = 14f;
    private const float PanelWidth = 300f;
    private const float PanelHeight = 194f;
    private const float PanelGap = 8f;
    private const float ToolsWidth = 64f;

    private const int IdBase = 0x7C00_0000;
    private const int IdCover = IdBase + 1;
    private const int IdSeek = IdBase + 2;
    private const int IdPrev = IdBase + 3;
    private const int IdPlay = IdBase + 4;
    private const int IdNext = IdBase + 5;
    private const int IdLyricButton = IdBase + 6;
    private const int IdMore = IdBase + 7;
    private const int IdPin = IdBase + 8;
    private const int IdRestore = IdBase + 9;
    private const int IdClose = IdBase + 10;
    private const int IdQueueClose = IdBase + 11;
    private const int IdOptionsClose = IdBase + 12;
    private const int IdLike = IdBase + 13;
    private const int IdVolume = IdBase + 14;
    private const int IdQueueEntry = IdBase + 15;
    private const int IdModeBase = IdBase + 20;
    private const int IdBilingualBase = IdBase + 30;
    private const int IdQualityBase = IdBase + 40;
    private const int IdQueueRowBase = IdBase + 50;

    private const string OptionsTitle = "快捷控制";
    private const string QueueTitle = "播放队列";

    private readonly AppStore _store;
    private readonly ViewAssets _assets;
    private readonly PlatformServices? _platform;
    private readonly Action _returnToMain;
    private readonly Action _closeMini;
    private readonly string? _shotPath;
    private readonly ImageSlot _coverSlot = new();
    private readonly ImageSlot[] _thumbSlots = [new(), new()];
    private readonly Rect[] _hits = new Rect[16];
    private int _hitCount;

    private SecondaryWindow? _window;
    private ImageStore? _imageStore;
    private Layout _layout;
    private bool _geometryInit;
    private float _lastCardH;
    private int _appliedW, _appliedH;
    private int _appliedWinX, _appliedWinY;
    private int _cardX, _cardY;
    private bool _panelBelow = true;
    private bool _optionsOpen;
    private bool _queueOpen;
    private double _panelShownAt = -10;
    private double _queueShownAt = -10;
    private double _openedAt = -10;
    private double _likePopAt = -10;
    private double _lyricChangedAt = -10;
    private string _toastText = "";
    private bool _seekDragging;
    private int _seekTrack = -1;
    private float _seekProgress;
    private int _lyricTrack = -1;
    private int _lyricIndex = -1;
    private bool _pointerInCard;
    private int _frames;
    private bool _shotCaptured;
    private bool _coverSeen;
    private int _ignoreWindowMoveFrames;

    public MiniPlayer(AppStore store, ViewAssets assets, PlatformServices? platform,
        Action returnToMain, Action closeMini)
    {
        _store = store;
        _assets = assets;
        _platform = platform;
        _returnToMain = returnToMain;
        _closeMini = closeMini;
        _shotPath = Environment.GetEnvironmentVariable("SPICA_KG_MINI_SHOT");
    }

    public void Attach(SecondaryWindow window)
    {
        _window = window;
        _imageStore = window.ImageStore;
        ResetUiState();
        window.SetHitTest(Hit);
        PlaceInitial(window);
    }

    public void Detach()
    {
        CommitOpenSeek();
        ReleaseImages();
        PersistPosition();
        _window = null;
        _imageStore = null;
        ResetUiState();
    }

    private void ResetUiState()
    {
        _hitCount = 0;
        _layout = default;
        _geometryInit = false;
        _lastCardH = 0f;
        _appliedW = _appliedH = 0;
        _appliedWinX = _appliedWinY = 0;
        _panelBelow = true;
        _optionsOpen = false;
        _queueOpen = false;
        _panelShownAt = _queueShownAt = _openedAt = -10;
        _likePopAt = _lyricChangedAt = -10;
        _toastText = "";
        _seekDragging = false;
        _seekTrack = -1;
        _seekProgress = 0f;
        _lyricTrack = -1;
        _lyricIndex = -1;
        _pointerInCard = false;
        _frames = 0;
        _shotCaptured = false;
        _coverSeen = false;
        _ignoreWindowMoveFrames = 0;
    }

    private void PlaceInitial(SecondaryWindow window)
    {
        float scale = ScaleOf(window);
        float cardWpx = CardWidth * scale;
        float cardHpx = CardHeightNow() * scale;
        int savedX = _store.MiniX, savedY = _store.MiniY;
        Rect work;
        if (savedX >= 0 && savedY >= 0)
        {
            work = WorkForPoint(window, savedX + (int)MathF.Round(cardWpx * 0.5f),
                savedY + (int)MathF.Round(cardHpx * 0.5f));
            _cardX = savedX;
            _cardY = savedY;
        }
        else
        {
            work = PrimaryWork(window);
            _cardX = (int)MathF.Round(work.X + (work.W - cardWpx) * 0.5f);
            _cardY = (int)MathF.Round(work.Y + (work.H - cardHpx) * 0.5f);
        }
        ClampCard(work, scale);
    }

    private float CardHeightNow()
        => (_queueOpen || _store.MiniLyricsVisible) ? CardHeightLyrics : CardHeightPure;

    private static float ScaleOf(SecondaryWindow window)
        => window.CoordinateScale > 0f ? window.CoordinateScale : 1f;

    private Rect PrimaryWork(SecondaryWindow window)
    {
        Rect work = window.UsableBounds;
        if (work.W > 0f && work.H > 0f) return work;
        if (_platform is not null)
        {
            work = _platform.GetDisplayUsableBounds(0, 0);
            if (work.W > 0f && work.H > 0f) return work;
        }
        return new Rect(0f, 0f, 1440f, 900f);
    }

    private Rect WorkForPoint(SecondaryWindow window, int screenX, int screenY)
    {
        if (_platform is not null)
        {
            Rect work = _platform.GetDisplayUsableBounds(screenX, screenY);
            if (work.W > 0f && work.H > 0f) return work;
        }
        return PrimaryWork(window);
    }

    private void ClampCard(in Rect work, float scale)
    {
        float margin = 8f * scale;
        float maxX = work.Right - CardWidth * scale - margin;
        float maxY = work.Bottom - CardHeightNow() * scale - margin;
        _cardX = (int)MathF.Round(Math.Clamp(_cardX, work.X + margin, MathF.Max(work.X + margin, maxX)));
        _cardY = (int)MathF.Round(Math.Clamp(_cardY, work.Y + margin, MathF.Max(work.Y + margin, maxY)));
    }

    private void PersistPosition()
    {
        if (!_geometryInit) return;
        _store.SetMiniPosition(_cardX, _cardY);
    }

    private bool CanPlacePanelBelow(SecondaryWindow window, float cardHeight)
    {
        Rect work = window.UsableBounds;
        if (work.W <= 0f || work.H <= 0f) work = WorkForPoint(window, _cardX, _cardY);
        float scale = ScaleOf(window);
        float needBelow = (cardHeight + PanelGap + PanelHeight + Margin) * scale;
        float needAbove = (Margin + PanelGap + PanelHeight) * scale;
        bool canBelow = _cardY + needBelow <= work.Bottom + 0.5f;
        bool canAbove = _cardY - needAbove >= work.Y - 0.5f;
        if (canBelow) return true;
        if (canAbove) return false;
        float below = work.Bottom - _cardY;
        float above = _cardY - work.Y;
        return below >= above;
    }

    private Layout ComputeLayout()
    {
        bool queue = _queueOpen;
        bool panel = _optionsOpen && !queue;
        float cardH = (queue || _store.MiniLyricsVisible) ? CardHeightLyrics : CardHeightPure;
        float cardY = Margin + (panel && !_panelBelow ? PanelHeight + PanelGap : 0f);
        var layout = new Layout
        {
            WindowW = WindowWidth,
            WindowH = Margin * 2f + cardH + (panel ? PanelHeight + PanelGap : 0f),
            Card = new Rect(Margin, cardY, CardWidth, cardH)
        };
        if (panel)
        {
            layout.Panel = new Rect(Margin + CardWidth - PanelWidth,
                _panelBelow ? layout.Card.Bottom + PanelGap : Margin, PanelWidth, PanelHeight);
        }

        float coverSize = cardH > CardHeightPure + 1f ? CoverLyrics : CoverPure;
        float innerH = cardH - CardPadY * 2f;
        float mainX = Margin + CardPadX + coverSize + CoverGap;
        float mainY = cardY + CardPadY;
        float mainW = CardWidth - CardPadX * 2f - coverSize - CoverGap;
        float mainH = innerH;
        float coverY = mainY + (mainH - coverSize) * 0.5f;
        layout.Cover = new Rect(Margin + CardPadX, coverY, coverSize, coverSize);
        layout.MainX = mainX;
        layout.MainY = mainY;
        layout.MainW = mainW;
        layout.MainH = mainH;
        layout.Main = new Rect(mainX, mainY, mainW, mainH);

        float toolsX = mainX + mainW - ToolsWidth;
        layout.PinRect = new Rect(toolsX, mainY, 20f, 20f);
        layout.RestoreRect = new Rect(toolsX + 22f, mainY, 20f, 20f);
        layout.CloseRect = new Rect(toolsX + 44f, mainY, 20f, 20f);
        layout.TitleRect = new Rect(mainX + 15f, mainY, mainW - 15f, 18f);
        layout.MetaRect = new Rect(mainX, mainY + 18f, mainW, 14f);
        layout.LyricRect = new Rect(mainX, mainY + 35f, mainW, 29f);

        float controlsY = mainY + mainH - 34f;
        layout.ControlsY = controlsY;
        layout.PrevRect = new Rect(mainX, controlsY + 3f, 28f, 28f);
        layout.PlayRect = new Rect(mainX + 32f, controlsY, 32f, 32f);
        layout.NextRect = new Rect(mainX + 68f, controlsY + 3f, 28f, 28f);
        layout.MoreRect = new Rect(mainX + mainW - 26f, controlsY + 4f, 26f, 26f);
        layout.LyricBtnRect = new Rect(layout.MoreRect.X - 28f, controlsY + 4f, 26f, 26f);
        float seekCenterY = controlsY - 12f;
        layout.TimeNowRect = new Rect(mainX, seekCenterY - 7f, 26f, 14f);
        layout.TimeTotalRect = new Rect(mainX + mainW - 26f, seekCenterY - 7f, 26f, 14f);
        layout.SeekTrackX = mainX + 32f;
        layout.SeekW = mainW - 64f;
        layout.SeekTrackRect = new Rect(layout.SeekTrackX, seekCenterY - 7f, layout.SeekW, 14f);
        layout.SeekHit = new Rect(layout.SeekTrackX, seekCenterY - 8f, layout.SeekW, 16f);
        return layout;
    }

    private void SyncGeometry(SecondaryWindow window, in HostFrame frame)
    {
        var layout = ComputeLayout();
        float scale = ScaleOf(window);
        if (_geometryInit && MathF.Abs(_lastCardH - layout.Card.H) > 0.01f)
        {
            var work = WorkForPoint(window,
                _cardX + (int)MathF.Round(layout.Card.W * scale * 0.5f),
                _cardY + (int)MathF.Round(layout.Card.H * scale * 0.5f));
            if (work.W > 0f && work.H > 0f) ClampCard(work, scale);
        }
        _lastCardH = layout.Card.H;
        int w = Math.Max(1, (int)MathF.Round(layout.WindowW));
        int h = Math.Max(1, (int)MathF.Round(layout.WindowH));
        int x = _cardX - (int)MathF.Round(layout.Card.X * scale);
        int y = _cardY - (int)MathF.Round(layout.Card.Y * scale);
        if (!_geometryInit || w != _appliedW || h != _appliedH)
        {
            window.SetSize(w, h);
            _appliedW = w;
            _appliedH = h;
            _ignoreWindowMoveFrames = 2;
        }
        if (!_geometryInit || x != _appliedWinX || y != _appliedWinY)
        {
            window.SetPosition(x, y);
            _appliedWinX = x;
            _appliedWinY = y;
            _ignoreWindowMoveFrames = 2;
        }
        _geometryInit = true;
        _layout = layout;
        PersistPosition();
    }

    public void Update(in HostFrame frame)
    {
        if (_window is not { } window) return;
        var input = frame.Context.Input;
        if (_openedAt < 0) _openedAt = frame.Now;

        if (_optionsOpen)
        {
            bool close = input.FocusLost || input.EscapePressed;
            if (!close && input.LeftPressed && window.TryGetPointer(out float px, out float py))
            {
                var lay = ComputeLayout();
                if (!lay.Panel.Contains(px, py) && !lay.MoreRect.Contains(px, py)) close = true;
            }
            if (close) _optionsOpen = false;
        }
        if (_queueOpen && (input.FocusLost || input.EscapePressed)) _queueOpen = false;

        if (!_optionsOpen && !_queueOpen && input.ConsumeShortcut(KeyCode.Space)) _store.TogglePlay();

        if (_store.TakeNotice() is { Length: > 0 } notice)
            _toastText = Kit.SingleLine(notice);

        if (_geometryInit && _ignoreWindowMoveFrames > 0) _ignoreWindowMoveFrames--;
        if (_geometryInit && _ignoreWindowMoveFrames == 0)
        {
            var bounds = window.UsableBounds;
            if (bounds.W > 0f && bounds.H > 0f)
            {
                int wx = window.X, wy = window.Y;
                if (wx != _appliedWinX || wy != _appliedWinY)
                {
                    float scale = ScaleOf(window);
                    float offX = _layout.WindowW > 0f ? _layout.Card.X : Margin;
                    float offY = _layout.WindowW > 0f ? _layout.Card.Y : Margin;
                    _cardX = wx + (int)MathF.Round(offX * scale);
                    _cardY = wy + (int)MathF.Round(offY * scale);
                    _appliedWinX = wx;
                    _appliedWinY = wy;
                }
            }
        }

        var player = _store.Player;
        if (_seekDragging && player.Playing != _seekTrack)
        {
            _seekDragging = false;
            _seekTrack = -1;
            _seekProgress = 0f;
        }

        SyncGeometry(window, frame);
        window.Visible = true;
        _frames++;

        if (_shotPath is not null && !_shotCaptured
            && (_frames >= 240 || (_frames >= 60 && _coverSeen)))
        {
            _shotCaptured = window.Capture(_shotPath);
        }
    }

    private void CommitOpenSeek()
    {
        if (!_seekDragging) return;
        int track = _seekTrack;
        float progress = _seekProgress;
        _seekDragging = false;
        _seekTrack = -1;
        _seekProgress = 0f;
        var player = _store.Player;
        if (track < 0 || player.Playing != track) return;
        float duration = player.Current.Duration;
        if (duration > 0f) _store.Seek(progress * duration);
    }

    private WindowHit Hit(int x, int y)
    {
        if (_window is null || !_geometryInit || _optionsOpen || _queueOpen) return WindowHit.Normal;
        if (!_layout.Card.Contains(x, y)) return WindowHit.Normal;
        for (int i = 0; i < _hitCount; i++)
            if (_hits[i].Contains(x, y)) return WindowHit.Normal;
        return WindowHit.Draggable;
    }

    private void ResetHits()
    {
        _hitCount = 0;
        AddHit(_layout.Cover);
        AddHit(_layout.SeekHit);
        AddHit(_layout.PrevRect);
        AddHit(_layout.PlayRect);
        AddHit(_layout.NextRect);
        AddHit(_layout.LyricBtnRect);
        AddHit(_layout.MoreRect);
        AddHit(_layout.PinRect);
        AddHit(_layout.RestoreRect);
        AddHit(_layout.CloseRect);
    }

    private void AddHit(in Rect r)
    {
        if (_hitCount < _hits.Length) _hits[_hitCount++] = r;
    }

    public void Draw(ref Ui ui)
    {
        if (_window is null || _layout.WindowW <= 0f) return;
        var layout = _layout;
        ResetHits();
        var player = _store.Player;
        bool hasTrack = player.Playing >= 0;
        Song? song = hasTrack ? player.Current : null;
        _pointerInCard = _window.TryGetPointer(out float pointerX, out float pointerY)
            && layout.Card.Contains(pointerX, pointerY);

        ResolveImages(song?.Cover ?? "", song != null);
        var pal = BuildPalette(ui.Theme, ui.Theme.ResolvedTokens);
        var coverSrc = _coverSlot.Atlas(_imageStore);
        if (coverSrc is not null) _coverSeen = true;

        bool showOptions = _optionsOpen;
        float appear = ui.Anim(_openedAt, 0.18f, EaseKind.OutCubic);
        using (ui.PushOpacity(0.55f + 0.45f * appear))
        using (ui.PushTransform(new Rect(0f, 0f, layout.WindowW, layout.WindowH),
            0.985f + 0.015f * appear, 0f, (1f - appear) * 4f))
        {
            DrawFrameShadowAndCard(ref ui, layout, pal, coverSrc);
            if (showOptions) DrawOptions(ref ui, layout, pal, player, hasTrack);
            if (_toastText.Length > 0)
            {
                ui.Toast(_toastText);
                _toastText = "";
            }
        }
    }

    private void DrawFrameShadowAndCard(ref Ui ui, in Layout layout, in Palette pal, AtlasRect? cover)
    {
        var card = layout.Card;
        ui.Shadow(card, CardRadius, pal.Shadow, 12f, 5f);
        ui.Shadow(card, CardRadius, pal.ShadowTight, 4f, 1f);
        using (ui.ClipRounded(card, CardRadius))
        {
            DrawCardSurface(ref ui, card, pal);
            if (_queueOpen) DrawQueueView(ref ui, layout, pal);
            else DrawMainView(ref ui, layout, pal, cover);
        }
        ui.Box(card, new BoxStyle
        {
            Fill = Color.Transparent,
            Border = pal.CardBorder,
            BorderWidth = 1f,
            Radius = CardRadius,
            Padding = 0f,
        });
    }

    private static void DrawCardSurface(ref Ui ui, in Rect card, in Palette pal)
    {
        ui.GradientRect(card, Gradient.Vertical(pal.CardTop, pal.CardBottom));
    }

    private void DrawMainView(ref Ui ui, in Layout layout, in Palette pal, AtlasRect? cover)
    {
        var player = _store.Player;
        bool hasTrack = player.Playing >= 0;
        bool playing = hasTrack && player.IsPlaying;
        bool canPlay = hasTrack || (_store.Content == LoadState.Ready
            && (player.Daily.Count > 0 || player.QueueCount > 0));
        bool lyricsMode = layout.Card.H > CardHeightPure + 1f;
        string title = hasTrack ? player.Current.Title : "Spica-Kg";
        if (title.Length == 0) title = hasTrack ? "未知歌曲" : "Spica-Kg";
        string artist = hasTrack ? player.Current.Artist : "选一首歌开始播放";
        if (hasTrack && artist.Length == 0) artist = "未知歌手";

        DrawCover(ref ui, layout, pal, cover);

        if (hasTrack)
            Kit.PlayingBars(ref ui, layout.MainX + 6f, layout.MainY + 9f, pal.Accent, playing,
                width: 2f, step: 3.5f, minH: 2.5f, maxH: 9f);
        bool showTools = _pointerInCard && !_optionsOpen;
        var titleRect = hasTrack
            ? layout.TitleRect
            : new Rect(layout.MainX, layout.TitleRect.Y, layout.MainW, layout.TitleRect.H);
        if (showTools)
        {
            float titleW = MathF.Max(16f, layout.PinRect.X - 4f - titleRect.X);
            titleRect = new Rect(titleRect.X, titleRect.Y, titleW, titleRect.H);
        }
        ui.TextFit(title, titleRect, Kit.Txt(pal.Text, 13.5f, bold: true));
        if (showTools) DrawWindowTools(ref ui, layout, pal);
        ui.TextFit(artist, layout.MetaRect, Kit.Txt(pal.TextDim, 11.5f));

        if (lyricsMode && _store.MiniLyricsVisible)
            DrawLyrics(ref ui, layout, pal, player, hasTrack);

        DrawSeek(ref ui, layout, pal, player, hasTrack);

        var prevSt = DrawPrevNext(ref ui, IdPrev, layout.PrevRect, IconId.Previous, hasTrack, pal);
        if (prevSt.Hovered) ui.TooltipFor(IdPrev, "上一首", layout.PrevRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (hasTrack && (prevSt.Clicked || prevSt.Activated)) _store.Prev();

        var playSt = DrawPlayButton(ref ui, layout.PlayRect, pal, playing, canPlay);
        if (playSt.Hovered) ui.TooltipFor(IdPlay, playing ? "暂停" : "播放", layout.PlayRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (canPlay && (playSt.Clicked || playSt.Activated)) _store.TogglePlay();

        var nextSt = DrawPrevNext(ref ui, IdNext, layout.NextRect, IconId.Next, hasTrack, pal);
        if (nextSt.Hovered) ui.TooltipFor(IdNext, "下一首", layout.NextRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (hasTrack && (nextSt.Clicked || nextSt.Activated)) _store.Next();

        bool lyricsOn = _store.MiniLyricsVisible;
        DrawTextToggle(ref ui, IdLyricButton, layout.LyricBtnRect, "词", lyricsOn, pal, out var lyricSt);
        if (lyricSt.Hovered)
            ui.TooltipFor(IdLyricButton, lyricsOn ? "隐藏歌词" : "显示歌词",
                layout.LyricBtnRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (lyricSt.Clicked || lyricSt.Activated) _store.SetMiniLyricsVisible(!lyricsOn);

        DrawIconToggle(ref ui, IdMore, layout.MoreRect, IconId.More, _optionsOpen, 16f, pal, out var moreSt);
        if (moreSt.Hovered) ui.TooltipFor(IdMore, _optionsOpen ? "收起设置" : "更多设置", layout.MoreRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (moreSt.Clicked || moreSt.Activated)
        {
            _optionsOpen = !_optionsOpen;
            if (_optionsOpen)
            {
                _panelBelow = CanPlacePanelBelow(_window!, CardHeightNow());
                _panelShownAt = ui.Now;
            }
        }
    }

    private void DrawCover(ref Ui ui, in Layout layout, in Palette pal, AtlasRect? cover)
    {
        var r = layout.Cover;
        float radius = r.W >= CoverLyrics - 0.5f ? 18f : 16f;
        var st = ui.Action(IdCover, r, focusable: false, focusRadius: radius);
        if (cover is { } src)
        {
            ui.Shadow(r, radius, pal.CoverShadow, 8f, 4f);
            using (ui.PushTransform(r, 1f + 0.015f * st.HoverT))
            using (ui.ClipRounded(r, radius))
                ui.ImageCover(src, r);
        }
        else
        {
            ui.Box(r, new BoxStyle
            {
                Gradient = Gradient.Diagonal(pal.PlaceholderA, pal.PlaceholderB),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = radius,
                Padding = 0f,
            });
            ui.Icon(IconId.Music, r.Center(22f, 22f), pal.TextMuted.WithAlpha(0.85f));
        }
        ui.Box(r, Kit.Outline(Color.Transparent, pal.CoverBorder, radius));

        if (st.HoverT > 0.01f)
        {
            float chip = 22f * (0.88f + 0.12f * st.HoverT);
            var chipRect = new Rect(r.Right - 5f - chip, r.Bottom - 5f - chip, chip, chip);
            ui.FillCircle(chipRect.CenterX, chipRect.CenterY, chip * 0.5f, pal.CoverChip.MultiplyAlpha(0.68f * st.HoverT));
            ui.Icon(IconId.Restore, chipRect.Center(11f, 11f), Color.White.WithAlpha(0.92f * st.HoverT));
        }
        if (st.Hovered) ui.TooltipFor(IdCover, "回到主界面", r, true, OverlayWidgets.TooltipPlacement.Auto);
        if (st.Clicked || st.Activated) _returnToMain();
    }

    private void DrawWindowTools(ref Ui ui, in Layout layout, in Palette pal)
    {
        bool pinned = _store.MiniAlwaysOnTop;
        var pinSt = ui.Action(IdPin, layout.PinRect, focusable: false, focusRadius: 6f);
        DrawToolButtonBg(ref ui, layout.PinRect, pinSt, pinned, pal);
        Color pinInk = pinned ? pal.Accent : Color.Lerp(pal.TextMuted, pal.Text, pinSt.HoverT);
        DrawPin(ref ui, layout.PinRect.CenterX, layout.PinRect.CenterY, pinInk);
        if (pinSt.Hovered) ui.TooltipFor(IdPin, pinned ? "取消置顶" : "置顶窗口", layout.PinRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (pinSt.Clicked || pinSt.Activated) _store.SetMiniAlwaysOnTop(!pinned);

        var restoreSt = ui.Action(IdRestore, layout.RestoreRect, focusable: false, focusRadius: 6f);
        DrawToolButtonBg(ref ui, layout.RestoreRect, restoreSt, false, pal);
        ui.Icon(IconId.Restore, layout.RestoreRect.Center(12.5f, 12.5f),
            Color.Lerp(pal.TextMuted, pal.Text, restoreSt.HoverT));
        if (restoreSt.Hovered) ui.TooltipFor(IdRestore, "回到主界面", layout.RestoreRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (restoreSt.Clicked || restoreSt.Activated) _returnToMain();

        var closeSt = ui.Action(IdClose, layout.CloseRect, focusable: false, focusRadius: 6f);
        if (closeSt.HoverT > 0.01f)
            ui.Box(layout.CloseRect, Kit.Fill(pal.Danger.WithAlpha(closeSt.HoverT), 6f));
        ui.Icon(IconId.Close, layout.CloseRect.Center(12.5f, 12.5f),
            Color.Lerp(pal.TextMuted, Color.White, closeSt.HoverT));
        if (closeSt.Hovered) ui.TooltipFor(IdClose, "关闭小窗口", layout.CloseRect, true, OverlayWidgets.TooltipPlacement.Auto);
        if (closeSt.Clicked || closeSt.Activated) _closeMini();
    }

    private static void DrawToolButtonBg(ref Ui ui, in Rect r, in WidgetState st, bool active, in Palette pal)
    {
        if (active)
        {
            ui.Box(r, Kit.Fill(pal.AccentSoft, 6f));
            if (st.HoverT > 0.01f)
                ui.Box(r, Kit.Fill(pal.Accent.WithAlpha(0.07f * st.HoverT), 6f));
        }
        else if (st.HoverT > 0.01f)
        {
            ui.Box(r, Kit.Fill(pal.Hover.WithAlpha(st.HoverT), 6f));
        }
    }

    private static void DrawPin(ref Ui ui, float cx, float cy, in Color ink)
    {
        ui.Box(new Rect(cx - 4.2f, cy - 5.8f, 8.4f, 1.7f), Kit.Fill(ink, 0.85f));
        ui.Box(new Rect(cx - 2.9f, cy - 4.2f, 5.8f, 4.3f), Kit.Fill(ink, 1.2f));
        ui.Box(new Rect(cx - 0.9f, cy, 1.8f, 4.2f), Kit.Fill(ink, 0.9f));
        ui.FillCircle(cx, cy + 4.6f, 1.1f, ink);
    }

    private void DrawLyrics(ref Ui ui, in Layout layout, in Palette pal, PlayerState player, bool hasTrack)
    {
        var block = layout.LyricRect;
        if (!hasTrack)
        {
            _lyricTrack = -1;
            _lyricIndex = -1;
            return;
        }
        int track = player.Playing;
        var lines = player.LyricsOf(track);
        if (lines.Length == 0)
        {
            _lyricTrack = -1;
            _lyricIndex = -1;
            return;
        }
        int idx = player.LyricIndex();
        var line = lines[idx];
        string raw = Kit.SingleLine(line.Text ?? "").Trim();
        string title = player.Current.Title.Trim();
        if (!IsUsableLyric(raw, title))
        {
            _lyricTrack = track;
            _lyricIndex = idx;
            return;
        }
        if (_lyricTrack != track || _lyricIndex != idx)
        {
            _lyricTrack = track;
            _lyricIndex = idx;
            _lyricChangedAt = ui.Now;
        }

        bool translated = _store.LyricsTranslation && line.Translation is { Length: > 0 };
        float enter = ui.Anim(_lyricChangedAt, 0.30f, EaseKind.OutCubic);
        float alpha = 0.35f + 0.65f * enter;
        float dy = (1f - enter) * 3f;
        var origRect = new Rect(block.X, block.Y + (translated ? 0f : 4f) + dy, block.W, 18f);
        float scale = SpicaKgTheme.ScaleFor(13f);
        int fit = ui.FitLength(raw, block.W, scale, 0f, bold: true);
        if (fit <= 0) return;
        string text = raw.Length > fit ? raw[..Math.Max(1, fit - 1)] + "…" : raw;
        float cursor = Math.Clamp(player.LyricCursor(idx), 0f, text.Length);
        using (ui.PushOpacity(alpha))
        {
            ui.Text(text, origRect, Kit.Txt(pal.LyricBase, 13f, bold: true) with { NoWrap = true },
                cursor, pal.LyricLit, soft: 1f);
            if (translated)
            {
                var transRect = new Rect(block.X, block.Y + 17f + dy, block.W, 12f);
                ui.TextFit(line.Translation, transRect, Kit.Txt(pal.Trans, 10.5f));
            }
        }
    }

    private static bool IsUsableLyric(string text, string title)
        => text.Length > 0 && text != "♪" && !text.Contains("暂无歌词", StringComparison.Ordinal)
           && !string.Equals(text, title, StringComparison.Ordinal);

    private void DrawSeek(ref Ui ui, in Layout layout, in Palette pal, PlayerState player, bool hasTrack)
    {
        float duration = hasTrack ? Math.Max(0f, player.Current.Duration) : 0f;
        bool ready = hasTrack && duration > 0f;
        float shown = hasTrack ? Math.Max(0f, player.Position) : 0f;
        float progress = 0f;
        var st = default(WidgetState);
        if (ready)
        {
            progress = _seekDragging && _seekTrack == player.Playing
                ? _seekProgress
                : Math.Clamp(player.Position / duration, 0f, 1f);
            float step = 5f / duration;
            st = ui.SliderInput(IdSeek, ref progress, layout.SeekHit, focusable: false, step: step);
            if (st.Held)
            {
                _seekDragging = true;
                _seekTrack = player.Playing;
                _seekProgress = progress;
            }
            else if (_seekDragging)
            {
                float target = _seekProgress;
                bool sameTrack = _seekTrack == player.Playing;
                _seekDragging = false;
                _seekTrack = -1;
                _seekProgress = 0f;
                progress = target;
                if (sameTrack) _store.Seek(target * duration);
            }
            if (_seekDragging && _seekTrack == player.Playing)
            {
                progress = _seekProgress;
            }
            progress = Math.Clamp(progress, 0f, 1f);
            shown = progress * duration;
        }
        else
        {
            CommitOpenSeek();
        }

        ui.TextTime(shown, layout.TimeNowRect, Kit.Txt(pal.TextMuted, 10.5f));
        ui.TextTime(duration, layout.TimeTotalRect, Kit.Txt(pal.TextMuted, 10.5f, alignX: 1f));

        var track = layout.SeekTrackRect;
        float cy = track.CenterY;
        float t = MathF.Max(st.HoverT, st.PressT);
        float trackH = 2.5f + 1.5f * t;
        var trackRect = new Rect(track.X, cy - trackH * 0.5f, track.W, trackH);
        ui.Box(trackRect, Kit.Fill(pal.Track, trackH * 0.5f));
        if (hasTrack && progress > 0.001f)
        {
            float fillW = MathF.Max(trackH, track.W * progress);
            ui.Box(trackRect.Take(MathF.Min(track.W, fillW), trackH),
                new BoxStyle
                {
                    Gradient = Gradient.Horizontal(pal.Accent, pal.AccentTo),
                    Border = Color.Transparent,
                    BorderWidth = 0f,
                    Radius = trackH * 0.5f,
                    Padding = 0f,
                });
        }
        if (ready)
        {
            float kx = track.X + track.W * progress;
            float kr = 3f + 1.5f * st.HoverT + 1.5f * st.PressT;
            if (st.PressT > 0.01f)
                ui.FillCircle(kx, cy, kr + 8f, pal.Accent.WithAlpha(0.22f * st.PressT));
            ui.FillCircle(kx, cy, kr + 2f * t, pal.Accent);
            ui.FillCircle(kx, cy, (kr - 1f) * t, pal.Thumb);
        }
        if (!_optionsOpen && !_queueOpen && st.Hovered)
            ui.TooltipFor(IdSeek, "拖动调整进度", track, true, OverlayWidgets.TooltipPlacement.Auto);
    }

    private WidgetState DrawPrevNext(ref Ui ui, int id, in Rect r, IconId icon, bool enabled, in Palette pal)
    {
        var st = ui.Action(id, r, focusable: false, focusRadius: r.H * 0.5f);
        if (enabled)
        {
            if (st.HoverT > 0.01f) ui.Box(r, Kit.Fill(pal.Hover.WithAlpha(st.HoverT), r.H * 0.5f));
            ui.Icon(icon, r.Center(18f, 18f).Offset(0f, st.PressT * 0.6f),
                Color.Lerp(pal.TextDim, pal.Text, st.HoverT));
        }
        else
        {
            ui.Icon(icon, r.Center(18f, 18f), pal.TextMuted.WithAlpha(0.4f));
        }
        return st;
    }

    private WidgetState DrawPlayButton(ref Ui ui, in Rect r, in Palette pal, bool playing, bool enabled)
    {
        var st = ui.Action(IdPlay, r, focusable: false, focusRadius: r.W * 0.5f);
        if (!enabled)
        {
            var offCore = r.Center(28f, 28f);
            ui.Box(offCore, Kit.Fill(pal.SurfaceAlt, 14f));
            ui.Icon(IconId.Play, offCore.Center(13f, 13f).Offset(0.8f, 0f), pal.TextMuted.WithAlpha(0.5f));
            return st;
        }
        float scale = 1f + 0.04f * st.HoverT - 0.06f * st.PressT;
        float coreR = 16f * scale;
        var core = r.Center(coreR * 2f, coreR * 2f);
        ui.Shadow(core, coreR, pal.PlayShadow, 6f, 3f);
        ui.Box(core, new BoxStyle
        {
            Gradient = Gradient.Horizontal(pal.Accent, pal.AccentTo),
            Border = Color.Transparent,
            BorderWidth = 0f,
            Radius = coreR,
            Padding = 0f,
        });
        if (st.HoverT > 0.01f)
            ui.Box(core, Kit.Fill(Color.White.WithAlpha(0.10f * st.HoverT), coreR));
        if (st.PressT > 0.01f)
            ui.Box(core, Kit.Fill(Color.Black.WithAlpha(0.10f * st.PressT), coreR));
        var iconRect = core.Center(14.5f, 14.5f).Offset(playing ? 0f : 0.8f, 0f);
        ui.Icon(playing ? IconId.Pause : IconId.Play, iconRect, pal.OnAccent);
        return st;
    }

    private void DrawTextToggle(ref Ui ui, int id, in Rect r, string label, bool active, in Palette pal,
        out WidgetState st)
    {
        st = ui.Action(id, r, focusable: false, focusRadius: 8f);
        DrawToggleBg(ref ui, r, st, active, pal, 8f);
        Color ink = active ? pal.Accent : Color.Lerp(pal.TextDim, pal.Text, st.HoverT);
        ui.Text(label, r.Offset(0f, st.PressT * 0.5f), Kit.Txt(ink, 11.5f, bold: true, alignX: 0.5f) with { AlignY = 0.5f });
    }

    private static void DrawIconToggle(ref Ui ui, int id, in Rect r, IconId icon, bool active, float iconSize,
        in Palette pal, out WidgetState st)
    {
        st = ui.Action(id, r, focusable: false, focusRadius: 8f);
        DrawToggleBg(ref ui, r, st, active, pal, 8f);
        Color ink = active ? pal.Accent : Color.Lerp(pal.TextDim, pal.Text, st.HoverT);
        ui.Icon(icon, r.Center(iconSize, iconSize).Offset(0f, st.PressT * 0.5f), ink);
    }

    private static void DrawToggleBg(ref Ui ui, in Rect r, in WidgetState st, bool active, in Palette pal, float radius)
    {
        if (active)
        {
            ui.Box(r, Kit.Fill(pal.AccentSoft, radius));
            if (st.HoverT > 0.01f)
                ui.Box(r, Kit.Fill(pal.Accent.WithAlpha(0.07f * st.HoverT), radius));
        }
        else if (st.HoverT > 0.01f)
        {
            ui.Box(r, Kit.Fill(pal.Hover.WithAlpha(st.HoverT), radius));
        }
    }

    private void DrawQueueView(ref Ui ui, in Layout layout, in Palette pal)
    {
        var card = layout.Card;
        float t = ui.Anim(_queueShownAt, 0.18f, EaseKind.OutCubic);
        using (ui.PushOpacity(0.45f + 0.55f * t))
        {
            var player = _store.Player;
            bool hasTrack = player.Playing >= 0;
            float x = card.X + CardPadX;
            float right = card.Right - CardPadX;
            float headY = card.Y + CardPadY;
            const float HeadH = 24f;
            ui.Text(QueueTitle, new Rect(x, headY, 80f, HeadH),
                Kit.Txt(pal.Text, 12f, bold: true, letterSpacing: .3f));
            string countText = player.QueueCount + " 首";
            float queueTitleW = ui.MeasureText(QueueTitle, SpicaKgTheme.ScaleFor(12f), 0.3f, bold: true);
            ui.Text(countText, new Rect(x + queueTitleW + 8f, headY, 80f, HeadH), Kit.Txt(pal.TextMuted, 10f));
            var closeRect = new Rect(right - HeadH, headY, HeadH, HeadH);
            var closeSt = ui.Action(IdQueueClose, closeRect, focusable: false, focusRadius: 6f);
            if (closeSt.HoverT > 0.01f)
                ui.Box(closeRect, Kit.Fill(pal.Hover.WithAlpha(closeSt.HoverT), 6f));
            ui.Icon(IconId.Close, closeRect.Center(12f, 12f),
                Color.Lerp(pal.TextMuted, pal.Text, closeSt.HoverT));
            if (closeSt.Clicked || closeSt.Activated) _queueOpen = false;

            float rowY = card.Y + 40f;
            float rowW = right - x;
            int shown = 0;
            int thumbsUsed = 0;
            if (hasTrack)
            {
                int track = player.Playing;
                DrawQueueRow(ref ui, new Rect(x, rowY, rowW, 28f), player, track,
                    isCurrent: true, queueIndex: -1, number: 0, pal, _coverSlot.Atlas(_imageStore));
                rowY += 29f;
                shown++;
            }
            for (int qi = 0; qi < player.QueueCount && shown < 3; qi++)
            {
                int track = player.QueueAt(qi);
                if ((uint)track >= (uint)player.SongCount) continue;
                AtlasRect? thumb = thumbsUsed < _thumbSlots.Length
                    ? ResolveThumb(thumbsUsed, player[track].Cover)
                    : null;
                DrawQueueRow(ref ui, new Rect(x, rowY, rowW, 28f), player, track,
                    isCurrent: false, queueIndex: qi, number: shown + 1, pal, thumb);
                thumbsUsed++;
                rowY += 29f;
                shown++;
            }
            for (int i = thumbsUsed; i < _thumbSlots.Length; i++) _thumbSlots[i].Release(_imageStore);
            if (shown == 0)
            {
                ui.Text("播放队列是空的", new Rect(x, rowY + 12f, rowW, 28f),
                    Kit.Txt(pal.TextMuted, 11f, alignX: 0.5f));
            }
            else if (hasTrack && player.QueueCount == 0)
            {
                ui.Text("队列里暂无下一首", new Rect(x, rowY + 3f, rowW, 26f),
                    Kit.Txt(pal.TextMuted, 10.5f, alignX: 0.5f));
            }
        }
    }

    private void DrawQueueRow(ref Ui ui, in Rect row, PlayerState player, int track,
        bool isCurrent, int queueIndex, int number, in Palette pal, AtlasRect? cover)
    {
        WidgetState st = default;
        if (!isCurrent)
        {
            st = ui.Action(IdQueueRowBase + number, row, focusable: false, focusRadius: 8f);
            if (st.HoverT > 0.01f)
                ui.Box(row, Kit.Fill(pal.Hover.WithAlpha(st.HoverT), 8f));
        }
        else
        {
            ui.Box(row, Kit.Fill(pal.AccentSoft, 8f));
        }
        Color numberInk = isCurrent ? pal.Accent : pal.TextMuted;
        if (isCurrent)
        {
            Kit.PlayingBars(ref ui, row.X + 14f, row.CenterY, pal.Accent, player.IsPlaying,
                width: 2f, step: 3.5f, minH: 2.5f, maxH: 9f);
        }
        else
        {
            ui.Text(Kit.TwoDigitLabel(number), new Rect(row.X + 7f, row.CenterY - 8f, 14f, 16f),
                Kit.Txt(numberInk, 10f, bold: true, alignX: 0.5f));
        }

        var art = new Rect(row.X + 27f, row.CenterY - 11f, 22f, 22f);
        if (cover is { } src)
        {
            ui.ImageCoverRounded(src, art, 6f);
            ui.Box(art, Kit.Outline(Color.Transparent, pal.CoverBorder, 6f));
        }
        else
        {
            ui.Box(art, Kit.Fill(pal.SurfaceAlt, 6f));
            ui.Icon(IconId.Music, art.Center(11f, 11f), pal.TextMuted);
        }

        var song = player[track];
        string title = song.Title.Length > 0 ? song.Title : "未知歌曲";
        string artist = song.Artist;
        float textX = art.Right + 8f;
        float durX = row.Right - 8f - 26f;
        var durRect = new Rect(durX, row.CenterY - 8f, 26f, 16f);
        float mainW = MathF.Max(0f, durX - 6f - textX);
        if (mainW > 12f)
        {
            float titleMeasured = ui.MeasureText(title, SpicaKgTheme.ScaleFor(11.5f), 0f, bold: true);
            float titleMax = MathF.Min(mainW * 0.62f, 140f);
            float titleW = MathF.Min(titleMeasured, titleMax);
            var titleRect = new Rect(textX, row.CenterY - 8f, titleW, 16f);
            ui.TextFit(title, titleRect,
                Kit.Txt(isCurrent ? pal.Text : Color.Lerp(pal.TextDim, pal.Text, st.HoverT), 11.5f, bold: true));
            float artistX = textX + titleW + 6f;
            float artistW = durX - 6f - artistX;
            if (artist.Length > 0 && artistW > 12f)
            {
                ui.TextFit(artist, new Rect(artistX, row.CenterY - 8f, artistW, 16f),
                    Kit.Txt(pal.TextMuted, 10f));
            }
            ui.TextTime(song.Duration, durRect, Kit.Txt(pal.TextMuted, 10f, alignX: 1f));
        }
        if (!isCurrent && (st.Clicked || st.Activated))
        {
            _queueOpen = false;
            _store.PlayQueueAt(queueIndex);
        }
    }

    private void DrawOptions(ref Ui ui, in Layout layout, in Palette pal, PlayerState player, bool hasTrack)
    {
        var panel = layout.Panel;
        float t = ui.Anim(_panelShownAt, 0.16f, EaseKind.OutCubic);
        using (ui.PushOpacity(0.55f + 0.45f * t))
        {
            ui.Shadow(panel, 16f, pal.PopupShadow, 10f, 4f);
            ui.Box(panel, new BoxStyle
            {
                Fill = pal.PopupBg,
                Border = pal.PopupBorder,
                BorderWidth = 1f,
                Radius = 16f,
                Padding = 0f,
            });

            float left = panel.X + 14f;
            float right = panel.Right - 14f;
            float headY = panel.Y + 10f;
            ui.Text(OptionsTitle, new Rect(left, headY, 100f, 22f),
                Kit.Txt(pal.TextDim, 11f, bold: true, letterSpacing: .4f));

            var closeRect = new Rect(right - 22f, headY, 22f, 22f);
            var closeSt = ui.Action(IdOptionsClose, closeRect, focusable: false, focusRadius: 6f);
            if (closeSt.HoverT > 0.01f)
                ui.Box(closeRect, Kit.Fill(pal.Hover.WithAlpha(closeSt.HoverT), 6f));
            ui.Icon(IconId.Close, closeRect.Center(12f, 12f),
                Color.Lerp(pal.TextMuted, pal.Text, closeSt.HoverT));
            if (closeSt.Clicked || closeSt.Activated) _optionsOpen = false;

            bool liked = hasTrack && player.IsLiked(player.Playing);
            string likeLabel = liked ? "已喜欢" : "喜欢";
            float likeTextW = ui.MeasureText(likeLabel, SpicaKgTheme.ScaleFor(10.5f), 0f, bold: true);
            float likeW = 6f + 13f + 4f + likeTextW + 8f;
            var likeRect = new Rect(closeRect.X - 4f - likeW, headY, likeW, 22f);
            var likeSt = hasTrack ? ui.Action(IdLike, likeRect, focusable: false, focusRadius: 11f) : ui.Hover(IdLike, likeRect);
            if (liked) ui.Box(likeRect, Kit.Fill(pal.Like.WithAlpha(0.14f), 11f));
            else if (likeSt.HoverT > 0.01f) ui.Box(likeRect, Kit.Fill(pal.Hover.WithAlpha(likeSt.HoverT), 11f));
            Color likeInk = liked ? pal.Like
                : hasTrack ? Color.Lerp(pal.TextMuted, pal.Text, likeSt.HoverT)
                : pal.TextMuted.WithAlpha(0.4f);
            float pop = ui.Anim(_likePopAt, 0.28f);
            float bump = pop < 1f ? MathF.Max(0f, MathF.Sin(MathF.PI * pop)) : 0f;
            var heartRect = new Rect(likeRect.X + 6f, likeRect.CenterY - 6.5f, 13f, 13f);
            if (bump > 0.01f)
            {
                using (ui.PushTransform(heartRect, 1f + 0.16f * bump))
                    ui.Icon(liked ? IconId.LikeFilled : IconId.Like, heartRect, likeInk);
            }
            else ui.Icon(liked ? IconId.LikeFilled : IconId.Like, heartRect, likeInk);
            ui.Text(likeLabel, new Rect(likeRect.X + 23f, likeRect.Y, likeTextW + 2f, likeRect.H),
                Kit.Txt(likeInk, 10.5f, bold: true));
            if (hasTrack && (likeSt.Clicked || likeSt.Activated))
            {
                _store.ToggleLike(player.Playing);
                _likePopAt = ui.Now;
            }

            float rowW = right - left;
            float row0Y = panel.Y + 38f;
            const float LabelW = 44f;
            const float LabelGap = 8f;
            float controlX = left + LabelW + LabelGap;
            float controlW = rowW - LabelW - LabelGap;
            const float RowH = 26f;
            const float RowPitch = 28f;

            DrawOptionLabel(ref ui, "播放模式", new Rect(left, row0Y, LabelW, RowH), pal);
            DrawModeRow(ref ui, new Rect(controlX, row0Y, controlW, RowH), pal, player.Mode);

            float row1Y = row0Y + RowPitch;
            DrawOptionLabel(ref ui, "歌词", new Rect(left, row1Y, LabelW, RowH), pal);
            DrawBilingualRow(ref ui, new Rect(controlX, row1Y, controlW, RowH), pal);

            float row2Y = row0Y + RowPitch * 2f;
            DrawOptionLabel(ref ui, "音质", new Rect(left, row2Y, LabelW, RowH), pal);
            DrawQualityRow(ref ui, new Rect(controlX, row2Y, controlW, RowH), pal);

            float row3Y = row0Y + RowPitch * 3f;
            DrawOptionLabel(ref ui, "音量", new Rect(left, row3Y, LabelW, RowH), pal);
            DrawVolumeRow(ref ui, new Rect(controlX, row3Y, controlW, RowH), pal, player.Volume);

            float dividerY = row3Y + RowH + 6f;
            ui.Hairline(left, dividerY, rowW, false, pal.Hairline);

            var queueRect = new Rect(left, dividerY + 6f, rowW, 26f);
            var queueSt = ui.Action(IdQueueEntry, queueRect, focusable: false, focusRadius: 8f);
            if (queueSt.HoverT > 0.01f)
                ui.Box(queueRect, Kit.Fill(pal.Hover.WithAlpha(queueSt.HoverT), 8f));
            float qx = queueRect.X + 6f;
            float qcy = queueRect.CenterY;
            ui.Icon(IconId.Queue, new Rect(qx, qcy - 7f, 14f, 14f),
                Color.Lerp(pal.TextDim, pal.Text, queueSt.HoverT));
            ui.Text("播放队列", new Rect(qx + 22f, queueRect.Y, 72f, queueRect.H),
                Kit.Txt(pal.Text, 11f, bold: true));
            string countText = player.QueueCount + " 首";
            ui.Text(countText, new Rect(queueRect.Right - 26f - 56f, queueRect.Y, 56f, queueRect.H),
                Kit.Txt(pal.TextMuted, 10f, alignX: 1f));
            ui.Icon(IconId.ChevronRight, new Rect(queueRect.Right - 18f, qcy - 6f, 12f, 12f), pal.TextMuted);
            if (queueSt.Clicked || queueSt.Activated)
            {
                _optionsOpen = false;
                _queueOpen = true;
                _queueShownAt = ui.Now;
            }
        }
    }

    private static void DrawOptionLabel(ref Ui ui, string label, in Rect r, in Palette pal)
    {
        ui.Text(label, r, Kit.Txt(pal.TextMuted, 10.5f));
    }

    private static void DrawSegTrack(ref Ui ui, in Rect seg, in Palette pal)
    {
        ui.Box(seg, new BoxStyle
        {
            Gradient = Gradient.Vertical(pal.SegTrackTop, pal.SegTrackBottom),
            Border = pal.SegBorder,
            BorderWidth = 1f,
            Radius = 9f,
            Padding = 0f,
        });
    }

    private static void DrawSegThumb(ref Ui ui, in Rect btn, in WidgetState st, bool on, in Palette pal)
    {
        if (on)
        {
            ui.Box(btn, new BoxStyle
            {
                Gradient = Gradient.Vertical(pal.SegThumbTop, pal.SegThumbBottom),
                Border = pal.SegThumbBorder,
                BorderWidth = 1f,
                Radius = 7f,
                Padding = 0f,
            });
        }
        else if (st.HoverT > 0.01f)
        {
            ui.Box(btn, Kit.Fill(pal.SegHover.MultiplyAlpha(st.HoverT), 7f));
        }
    }

    private void DrawModeRow(ref Ui ui, in Rect area, in Palette pal, PlayMode mode)
    {
        const float BtnW = 26f;
        const float Gap = 1f;
        float segW = 4f + BtnW * 4f + Gap * 3f;
        var seg = new Rect(area.X, area.Y, segW, 26f);
        DrawSegTrack(ref ui, seg, pal);
        for (int i = 0; i < 4; i++)
        {
            var btn = new Rect(seg.X + 2f + i * (BtnW + Gap), seg.Y + 2f, BtnW, 22f);
            var st = ui.Action(IdModeBase + i, btn, focusable: false, focusRadius: 7f);
            var playMode = (PlayMode)i;
            bool on = mode == playMode;
            DrawSegThumb(ref ui, btn, st, on, pal);
            Color ink = on ? pal.SegSelectedText : Color.Lerp(pal.TextDim, pal.Text, st.HoverT);
            ui.Icon(Kit.ModeIcon(playMode), btn.Center(13f, 13f), ink);
            if (st.Clicked || st.Activated) _store.SetPlayMode(playMode);
        }
    }

    private void DrawBilingualRow(ref Ui ui, in Rect area, in Palette pal)
    {
        var labels = BilingualLabels;
        float w0 = ui.MeasureText(labels[0], SpicaKgTheme.ScaleFor(10.5f), 0f, bold: true) + 16f;
        float w1 = ui.MeasureText(labels[1], SpicaKgTheme.ScaleFor(10.5f), 0f, bold: true) + 16f;
        var seg = new Rect(area.X, area.Y, 4f + w0 + w1 + 2f, 26f);
        DrawSegTrack(ref ui, seg, pal);
        float x = seg.X + 2f;
        for (int i = 0; i < 2; i++)
        {
            float w = i == 0 ? w0 : w1;
            var btn = new Rect(x, seg.Y + 2f, w, 22f);
            var st = ui.Action(IdBilingualBase + i, btn, focusable: false, focusRadius: 7f);
            bool on = _store.LyricsTranslation == (i == 1);
            DrawSegThumb(ref ui, btn, st, on, pal);
            Color ink = on ? pal.SegSelectedText : Color.Lerp(pal.TextDim, pal.Text, st.HoverT);
            ui.Text(labels[i], btn, Kit.Txt(ink, 10.5f, bold: true, alignX: 0.5f));
            if (st.Clicked || st.Activated) _store.SetLyricsTranslation(i == 1);
            x += w + 2f;
        }
    }

    private void DrawQualityRow(ref Ui ui, in Rect area, in Palette pal)
    {
        float x = area.X + 2f;
        float total = 4f;
        Span<float> widths = stackalloc float[4];
        for (int i = 0; i < 4; i++)
        {
            widths[i] = ui.MeasureText(QualityTier.Label(QualityTier.Ordered[i]),
                SpicaKgTheme.ScaleFor(10.5f), 0f, bold: true) + 16f;
            total += widths[i] + (i > 0 ? 2f : 0f);
        }
        var seg = new Rect(area.X, area.Y, total, 26f);
        DrawSegTrack(ref ui, seg, pal);
        string active = _store.Quality;
        bool signedIn = _store.IsSignedIn;
        for (int i = 0; i < 4; i++)
        {
            string tier = QualityTier.Ordered[i];
            float w = widths[i];
            var btn = new Rect(x, seg.Y + 2f, w, 22f);
            var st = ui.Action(IdQualityBase + i, btn, focusable: false, focusRadius: 7f);
            bool on = string.Equals(active, tier, StringComparison.Ordinal);
            bool locked = !signedIn && tier != QualityTier.Standard;
            DrawSegThumb(ref ui, btn, locked ? default : st, on, pal);
            Color ink = on ? pal.SegSelectedText : Color.Lerp(pal.TextDim, pal.Text, locked ? 0f : st.HoverT);
            if (locked) ink = ink.WithAlpha(0.42f);
            ui.Text(QualityTier.Label(tier), btn, Kit.Txt(ink, 10.5f, bold: true, alignX: 0.5f));
            if (st.Clicked || st.Activated) _store.SetQuality(tier);
            x += w + 2f;
        }
    }

    private void DrawVolumeRow(ref Ui ui, in Rect area, in Palette pal, float currentVolume)
    {
        float cy = area.CenterY;
        ui.Icon(currentVolume <= 0.001f ? IconId.VolumeOff : IconId.Volume,
            new Rect(area.X, cy - 6.5f, 13f, 13f), pal.TextMuted);
        float trackX = area.X + 20f;
        float trackW = MathF.Max(40f, area.W - 20f - 6f - 22f);
        var hit = new Rect(trackX, cy - 7f, trackW, 14f);
        float value = Math.Clamp(currentVolume, 0f, 1f);
        var st = ui.SliderInput(IdVolume, ref value, hit, focusable: false, step: 0.01f);
        if (st.Held) _store.SetVolume(value);
        value = Math.Clamp(value, 0f, 1f);

        float t = MathF.Max(st.HoverT, st.PressT);
        float trackH = 3f + 1f * t;
        var track = new Rect(hit.X, cy - trackH * 0.5f, hit.W, trackH);
        ui.Box(track, Kit.Fill(pal.Track, trackH * 0.5f));
        if (value > 0.001f)
        {
            float fillW = MathF.Max(trackH, track.W * value);
            ui.Box(track.Take(MathF.Min(track.W, fillW), trackH), new BoxStyle
            {
                Gradient = Gradient.Horizontal(pal.Accent, pal.AccentTo),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = trackH * 0.5f,
                Padding = 0f,
            });
        }
        if (t > 0.01f)
        {
            float kx = track.X + track.W * value;
            float kr = 5f + 1.5f * st.PressT;
            ui.FillCircle(kx, cy, kr + 2.5f, pal.Accent);
            ui.FillCircle(kx, cy, kr, pal.Thumb);
        }
        ui.Text(MathF.Round(value * 100f).ToString("0"),
            new Rect(area.Right - 20f, area.Y, 20f, area.H),
            Kit.Txt(pal.TextMuted, 10f, alignX: 1f));
    }

    private void ResolveImages(string coverKey, bool requestLarge)
    {
        if (_imageStore is null) return;
        _coverSlot.Resolve(_imageStore, _assets, _store, coverKey, 256, 256, ImageFit.Cover, 0f,
            preferSmall: !requestLarge, requestSlot: CoverSlot.Large, "mini-cover");
    }

    private AtlasRect? ResolveThumb(int slot, string coverKey)
    {
        var cache = _thumbSlots[slot];
        if (_imageStore is null) return null;
        return cache.Resolve(_imageStore, _assets, _store, coverKey, 64, 64, ImageFit.Cover, 0f,
            preferSmall: true, requestSlot: CoverSlot.Small, "mini-thumb-" + slot);
    }

    private void ReleaseImages()
    {
        _coverSlot.Release(_imageStore);
        for (int i = 0; i < _thumbSlots.Length; i++) _thumbSlots[i].Release(_imageStore);
    }

    private readonly record struct Palette
    {
        public Color Text { get; init; }
        public Color TextDim { get; init; }
        public Color TextMuted { get; init; }
        public Color Hover { get; init; }
        public Color Track { get; init; }
        public Color Accent { get; init; }
        public Color AccentTo { get; init; }
        public Color OnAccent { get; init; }
        public Color AccentSoft { get; init; }
        public Color PlayShadow { get; init; }
        public Color Like { get; init; }
        public Color Danger { get; init; }
        public Color Thumb { get; init; }
        public Color LyricBase { get; init; }
        public Color LyricLit { get; init; }
        public Color Trans { get; init; }
        public Color CardTop { get; init; }
        public Color CardBottom { get; init; }
        public Color CardBorder { get; init; }
        public Color Shadow { get; init; }
        public Color ShadowTight { get; init; }
        public Color CoverShadow { get; init; }
        public Color CoverBorder { get; init; }
        public Color CoverChip { get; init; }
        public Color PlaceholderA { get; init; }
        public Color PlaceholderB { get; init; }
        public Color SurfaceAlt { get; init; }
        public Color PopupBg { get; init; }
        public Color PopupBorder { get; init; }
        public Color PopupShadow { get; init; }
        public Color SegTrackTop { get; init; }
        public Color SegTrackBottom { get; init; }
        public Color SegBorder { get; init; }
        public Color SegThumbTop { get; init; }
        public Color SegThumbBottom { get; init; }
        public Color SegThumbBorder { get; init; }
        public Color SegHover { get; init; }
        public Color SegSelectedText { get; init; }
        public Color Hairline { get; init; }
    }

    private static Palette BuildPalette(Theme theme, in ThemeTokens tok)
    {
        bool light = ColorTone.IsLight(theme.Palette.Background);
        Color accent = tok.Accent.Primary;
        Color shadow = tok.Line.Shadow;
        if (light) shadow = shadow.WithAlpha(0.24f);
        return new Palette
        {
            Text = tok.Text.Primary,
            TextDim = tok.Text.Secondary,
            TextMuted = tok.Text.Muted,
            Hover = tok.Nav.HoverBackground,
            Track = theme.App().Player.ProgressTrack,
            Accent = accent,
            AccentTo = tok.Accent.GradientTo,
            OnAccent = tok.Accent.OnPrimary,
            AccentSoft = accent.WithAlpha(0.14f),
            PlayShadow = accent.WithAlpha(light ? 0.26f : 0.34f),
            Like = tok.Effect.Like,
            Danger = theme.Palette.Danger,
            Thumb = theme.App().Player.Thumb,
            LyricBase = tok.Text.Primary.WithAlpha(0.42f),
            LyricLit = tok.Text.Primary,
            Trans = tok.Text.Secondary.WithAlpha(0.86f),
            CardTop = light ? tok.Surface.Base : Color.Lerp(tok.Surface.Base, tok.Surface.Alt, 0.35f),
            CardBottom = light
                ? tok.Surface.Canvas
                : Color.Lerp(tok.Surface.Canvas, tok.Surface.Base, 0.18f),
            CardBorder = tok.Effect.GlassRim,
            Shadow = shadow,
            ShadowTight = tok.Line.Shadow.WithAlpha(light ? 0.10f : 0.28f),
            CoverShadow = theme.App().Media.CoverShadow,
            CoverBorder = theme.App().Media.CoverBorder,
            CoverChip = tok.Effect.Scrim,
            PlaceholderA = tok.Surface.Alt,
            PlaceholderB = tok.Surface.Active,
            SurfaceAlt = tok.Surface.Alt,
            PopupBg = tok.Popup.Background,
            PopupBorder = tok.Popup.Border,
            PopupShadow = shadow,
            SegTrackTop = tok.Segmented.TrackTop,
            SegTrackBottom = tok.Segmented.TrackBottom,
            SegBorder = tok.Segmented.TrackBorder,
            SegThumbTop = tok.Segmented.ThumbTop,
            SegThumbBottom = tok.Segmented.ThumbBottom,
            SegThumbBorder = tok.Segmented.ThumbBorder,
            SegHover = tok.Segmented.HoverFill,
            SegSelectedText = tok.Segmented.SelectedText,
            Hairline = tok.Line.Hairline,
        };
    }

    private struct Layout
    {
        public float WindowW, WindowH;
        public Rect Card, Panel, Cover, Main;
        public float MainX, MainY, MainW, MainH, ControlsY;
        public float SeekTrackX, SeekW;
        public Rect TitleRect, MetaRect, LyricRect;
        public Rect PinRect, RestoreRect, CloseRect;
        public Rect PrevRect, PlayRect, NextRect, LyricBtnRect, MoreRect;
        public Rect TimeNowRect, TimeTotalRect, SeekTrackRect, SeekHit;
    }

    private sealed class ImageSlot
    {
        private string _cover = "";
        private string _path = "";
        private ImageHandle _handle;

        public AtlasRect? Resolve(ImageStore store, ViewAssets assets, AppStore appStore,
            string cover, int width, int height, ImageFit fit, float blur,
            bool preferSmall, CoverSlot requestSlot, string prefix)
        {
            if (cover.Length == 0)
            {
                Release(store);
                _cover = "";
                _path = "";
                return null;
            }
            if (!string.Equals(_cover, cover, StringComparison.Ordinal))
            {
                Release(store);
                _cover = cover;
                _path = "";
            }

            string path;
            if (preferSmall)
            {
                if (!assets.TryGetSmallPath(cover, out path) && !assets.TryGetLargePath(cover, out path))
                {
                    appStore.RequestCover(cover, requestSlot);
                    return null;
                }
            }
            else
            {
                if (!assets.TryGetLargePath(cover, out path) && !assets.TryGetSmallPath(cover, out path))
                {
                    appStore.RequestCover(cover, requestSlot);
                    return null;
                }
            }

            if (!_handle.IsValid || !string.Equals(_path, path, StringComparison.Ordinal))
            {
                Request(store, path, width, height, fit, blur, prefix);
            }
            else if (store.State(_handle) == ImageState.Evicted)
            {
                Release(store);
                Request(store, path, width, height, fit, blur, prefix);
            }
            return _handle.IsValid && store.TryGet(_handle, out var rect) ? rect : null;
        }

        private void Request(ImageStore store, string path, int width, int height, ImageFit fit, float blur,
            string prefix)
        {
            _path = path;
            var options = new ImageOptions
            {
                Fit = fit,
                CornerRatio = 0f,
                BakeCorners = false,
                BlurRadius = blur,
            };
            _handle = store.Request(prefix + ":" + path, path, width, height, options);
        }

        public AtlasRect? Atlas(ImageStore? store)
            => store is not null && _handle.IsValid && store.TryGet(_handle, out var rect) ? rect : null;

        public void Release(ImageStore? store)
        {
            if (store is not null && _handle.IsValid) store.Release(_handle);
            _handle = default;
        }
    }
}
