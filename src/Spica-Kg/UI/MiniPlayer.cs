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

    private const float Margin = 14f;
    private const float CardWidth = 432f;
    private const float CardHeightPure = 68f;
    private const float CardHeightLyrics = 84f;
    private const float CardHeightQueue = 140f;
    private const float CardRadius = 12f;
    private const float QueuePadX = 12f;
    private const float QueuePadY = 10f;
    private const float CoverLyrics = 54f;
    private const float CoverPure = 48f;
    private const float CoverGap = 10f;
    private const float ToolSize = 18f;
    private const float ToolGap = 1f;
    private const float ActionSize = 26f;
    private const float PanelWidth = 300f;
    private const float PanelHeight = 194f;
    private const float PanelGap = 8f;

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
    private const int IdQueueButton = IdBase + 16;
    private const int IdModeButton = IdBase + 17;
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
        => _queueOpen ? CardHeightQueue : _store.MiniLyricsVisible ? CardHeightLyrics : CardHeightPure;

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
        float cardH = CardHeightNow();
        float cardY = Margin + (panel && !_panelBelow ? PanelHeight + PanelGap : 0f);
        var layout = new Layout
        {
            WindowW = WindowWidth,
            WindowH = Margin * 2f + cardH + (panel ? PanelHeight + PanelGap : 0f),
            Card = new Rect(Margin, cardY, CardWidth, cardH)
        };
        var card = layout.Card;
        if (panel)
        {
            layout.Panel = new Rect(card.X + card.W - PanelWidth,
                _panelBelow ? card.Bottom + PanelGap : Margin, PanelWidth, PanelHeight);
        }

        float toolsH = ToolSize * 3f + ToolGap * 2f;
        float toolsX = card.X + 7f;
        float toolsY = card.Y + (cardH - toolsH) * 0.5f;
        layout.CloseRect = new Rect(toolsX, toolsY, ToolSize, ToolSize);
        layout.RestoreRect = new Rect(toolsX, toolsY + ToolSize + ToolGap, ToolSize, ToolSize);
        layout.PinRect = new Rect(toolsX, toolsY + (ToolSize + ToolGap) * 2f, ToolSize, ToolSize);

        bool lyrics = !queue && _store.MiniLyricsVisible;
        float coverSize = cardH > CardHeightPure + 0.5f && !queue ? CoverLyrics : CoverPure;
        float coverX = toolsX + ToolSize + 6f;
        float coverY = card.Y + (cardH - coverSize) * 0.5f;
        layout.Cover = new Rect(coverX, coverY, coverSize, coverSize);

        float actionY = card.Y + (cardH - ActionSize) * 0.5f;
        float actionX = card.Right - 6f - ActionSize * 5f;
        layout.LikeRect = new Rect(actionX, actionY, ActionSize, ActionSize);
        layout.LyricBtnRect = new Rect(actionX + ActionSize, actionY, ActionSize, ActionSize);
        layout.ModeRect = new Rect(actionX + ActionSize * 2f, actionY, ActionSize, ActionSize);
        layout.QueueRect = new Rect(actionX + ActionSize * 3f, actionY, ActionSize, ActionSize);
        layout.MoreRect = new Rect(actionX + ActionSize * 4f, actionY, ActionSize, ActionSize);

        float textX = layout.Cover.Right + CoverGap;
        float textW = MathF.Max(80f, actionX - 8f - textX);
        float middleH = MathF.Max(30f, cardH - 22f);
        layout.MiddleRect = new Rect(textX - 4f, card.Y + (cardH - middleH) * 0.5f,
            actionX - 4f - textX, middleH);
        const float TransportSide = 28f;
        const float TransportPlay = 36f;
        const float TransportGap = 10f;
        float transportX = layout.MiddleRect.X + 12f;
        float transportCy = layout.MiddleRect.CenterY;
        layout.PrevRect = new Rect(transportX, transportCy - TransportSide * 0.5f, TransportSide, TransportSide);
        layout.PlayRect = new Rect(layout.PrevRect.Right + TransportGap,
            transportCy - TransportPlay * 0.5f, TransportPlay, TransportPlay);
        layout.NextRect = new Rect(layout.PlayRect.Right + TransportGap,
            transportCy - TransportSide * 0.5f, TransportSide, TransportSide);
        const float TitleH = 17f;
        const float MetaH = 14f;
        const float LyricH = 16f;
        const float TransH = 12f;
        float contentH = TitleH + 1f + MetaH;
        if (lyrics) contentH += 3f + LyricH + (_store.LyricsTranslation ? 1f + TransH : 0f);
        float top = card.Y + (cardH - contentH) * 0.5f;
        layout.TitleRect = new Rect(textX, top, textW, TitleH);
        layout.MetaRect = new Rect(textX, top + TitleH + 1f, textW, MetaH);
        if (lyrics)
        {
            float lyricY = top + TitleH + 1f + MetaH + 3f;
            layout.LyricRect = new Rect(textX, lyricY, textW, LyricH);
            layout.TransRect = new Rect(textX, lyricY + LyricH + 1f, textW, TransH);
        }
        layout.SeekTrackRect = new Rect(card.X + 10f, card.Bottom - 4f, card.W - 20f, 2f);
        layout.SeekHit = new Rect(card.X + 6f, card.Bottom - 11f, card.W - 12f, 12f);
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

        if (!_optionsOpen && !_queueOpen)
        {
            bool hasTrack = _store.Player.Playing >= 0;
            if (input.ConsumeShortcut(KeyCode.Space)) _store.TogglePlay();
            if (hasTrack && input.ConsumeShortcut(KeyCode.Left)) _store.Prev();
            if (hasTrack && input.ConsumeShortcut(KeyCode.Right)) _store.Next();
            if (input.RightPressed && _geometryInit
                && window.TryGetPointer(out float rx, out float ry)
                && ComputeLayout().Card.Contains(rx, ry))
            {
                _optionsOpen = true;
                _panelBelow = CanPlacePanelBelow(window, CardHeightNow());
                _panelShownAt = frame.Now;
            }
        }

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
        AddHit(_layout.CloseRect);
        AddHit(_layout.RestoreRect);
        AddHit(_layout.PinRect);
        AddHit(_layout.LikeRect);
        AddHit(_layout.LyricBtnRect);
        AddHit(_layout.ModeRect);
        AddHit(_layout.QueueRect);
        AddHit(_layout.MoreRect);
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
            if (showOptions) DrawOptions(ref ui, layout, pal, player);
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
        ui.Shadow(card, CardRadius, pal.Shadow, 10f, 4f);
        using (ui.ClipRounded(card, CardRadius))
        {
            DrawCardSurface(ref ui, card, pal);
            if (_queueOpen) DrawQueueView(ref ui, layout, pal);
            else DrawMainView(ref ui, layout, pal, cover);
        }
        ui.Box(card, Kit.Outline(Color.Transparent, pal.CardBorder, CardRadius));
    }

    private static void DrawCardSurface(ref Ui ui, in Rect card, in Palette pal)
    {
        ui.Fill(card, pal.CardFill);
    }

    private void DrawMainView(ref Ui ui, in Layout layout, in Palette pal, AtlasRect? cover)
    {
        var player = _store.Player;
        bool hasTrack = player.Playing >= 0;
        bool playing = hasTrack && player.IsPlaying;
        bool canPlay = hasTrack || (_store.Content == LoadState.Ready
            && (player.Daily.Count > 0 || player.QueueCount > 0));
        string title = hasTrack ? player.Current.Title : "Spica-Kg";
        if (title.Length == 0) title = hasTrack ? "未知歌曲" : "Spica-Kg";
        string artist = hasTrack ? player.Current.Artist : "选一首歌开始播放";
        if (hasTrack && artist.Length == 0) artist = "未知歌手";

        DrawCover(ref ui, layout, pal, cover, canPlay);
        DrawWindowTools(ref ui, layout, pal);

        bool middleHovered = false;
        if (!_optionsOpen && !_seekDragging)
        {
            middleHovered = _platform is not null
                ? _window!.TryGetPointer(out float pointerX, out float pointerY)
                  && layout.MiddleRect.Contains(pointerX, pointerY)
                : ui.Hit(layout.MiddleRect);
        }
        if (middleHovered)
        {
            DrawTransport(ref ui, layout, pal, hasTrack, playing, canPlay);
        }
        else
        {
            ui.TextFit(title, layout.TitleRect, Kit.Txt(pal.Text, 13.5f, bold: true));
            ui.TextFit(artist, layout.MetaRect, Kit.Txt(pal.TextDim, 11f));
            if (_store.MiniLyricsVisible)
                DrawLyrics(ref ui, layout, pal, player, hasTrack);
        }

        DrawSeek(ref ui, layout, pal, player, hasTrack);
        DrawActions(ref ui, layout, pal, player, hasTrack);
    }

    private void DrawTransport(ref Ui ui, in Layout layout, in Palette pal,
        bool hasTrack, bool playing, bool canPlay)
    {
        var prevRect = layout.PrevRect;
        var playRect = layout.PlayRect;
        var nextRect = layout.NextRect;
        var prevSt = ui.Action(IdPrev, prevRect, focusable: false, focusRadius: prevRect.W * 0.5f);
        DrawTransportButton(ref ui, prevRect, prevSt, IconId.Previous, hasTrack, 13f, 1.6f, pal);
        var playSt = ui.Action(IdPlay, playRect, focusable: false, focusRadius: playRect.W * 0.5f);
        DrawTransportButton(ref ui, playRect, playSt, playing ? IconId.Pause : IconId.Play,
            canPlay, 16f, 1.8f, pal, playing ? 0f : 0.5f);
        var nextSt = ui.Action(IdNext, nextRect, focusable: false, focusRadius: nextRect.W * 0.5f);
        DrawTransportButton(ref ui, nextRect, nextSt, IconId.Next, hasTrack, 13f, 1.6f, pal);

        if (hasTrack && (prevSt.Clicked || prevSt.Activated)) _store.Prev();
        if (canPlay && (playSt.Clicked || playSt.Activated)) _store.TogglePlay();
        if (hasTrack && (nextSt.Clicked || nextSt.Activated)) _store.Next();
    }

    private static void DrawTransportButton(ref Ui ui, in Rect r, in WidgetState st, IconId icon,
        bool enabled, float iconSize, float stroke, in Palette pal, float offsetX = 0f)
    {
        Color ring = enabled
            ? Color.Lerp(pal.Accent.WithAlpha(0.78f), pal.Accent, st.HoverT)
            : pal.TextMuted.WithAlpha(0.35f);
        Color ink = enabled
            ? Color.Lerp(pal.Accent.WithAlpha(0.85f), pal.Accent, st.HoverT)
            : pal.TextMuted.WithAlpha(0.35f);
        if (enabled && st.HoverT > 0.01f)
            ui.Box(r, Kit.Fill(pal.AccentSoft.MultiplyAlpha(st.HoverT), r.W * 0.5f));
        ui.Box(r, new BoxStyle
        {
            Fill = Color.Transparent,
            Border = ring,
            BorderWidth = stroke,
            Radius = r.W * 0.5f,
            Padding = 0f,
        });
        ui.Icon(icon, r.Center(iconSize, iconSize).Offset(offsetX, st.PressT * 0.6f), ink);
    }

    private void DrawActions(ref Ui ui, in Layout layout, in Palette pal, PlayerState player, bool hasTrack)
    {
        var likeRect = layout.LikeRect;
        var likeSt = DrawActionBase(ref ui, IdLike, likeRect, pal);
        bool liked = hasTrack && player.IsLiked(player.Playing);
        Color likeInk = liked ? pal.Like
            : hasTrack ? Color.Lerp(pal.TextMuted, pal.Text, likeSt.HoverT)
            : pal.TextMuted.WithAlpha(0.4f);
        float pop = ui.Anim(_likePopAt, 0.28f);
        float bump = pop < 1f ? MathF.Max(0f, MathF.Sin(MathF.PI * pop)) : 0f;
        var likeIcon = likeRect.Center(17f, 17f).Offset(0f, likeSt.PressT * 0.6f);
        if (bump > 0.01f)
        {
            using (ui.PushTransform(likeIcon, 1f + 0.16f * bump))
                ui.Icon(liked ? IconId.LikeFilled : IconId.Like, likeIcon, likeInk);
        }
        else ui.Icon(liked ? IconId.LikeFilled : IconId.Like, likeIcon, likeInk);
        if (hasTrack && (likeSt.Clicked || likeSt.Activated))
        {
            _store.ToggleLike(player.Playing);
            _likePopAt = ui.Now;
        }

        bool lyricsOn = _store.MiniLyricsVisible;
        var lyricSt = DrawActionBase(ref ui, IdLyricButton, layout.LyricBtnRect, pal);
        Color lyricInk = lyricsOn ? pal.Text : Color.Lerp(pal.TextMuted, pal.Text, lyricSt.HoverT);
        ui.Text("词", layout.LyricBtnRect.Offset(0f, lyricSt.PressT * 0.5f),
            Kit.Txt(lyricInk, 12f, bold: true, alignX: 0.5f));
        if (lyricSt.Clicked || lyricSt.Activated) _store.SetMiniLyricsVisible(!lyricsOn);

        var modeSt = DrawActionBase(ref ui, IdModeButton, layout.ModeRect, pal);
        bool modeActive = player.Mode != PlayMode.Loop;
        Color modeInk = Color.Lerp(modeActive ? pal.Text : pal.TextMuted, pal.Text, modeSt.HoverT);
        ui.Icon(Kit.ModeIcon(player.Mode), layout.ModeRect.Center(16f, 16f).Offset(0f, modeSt.PressT * 0.5f), modeInk);
        if (modeSt.Clicked || modeSt.Activated) _store.CycleMode();

        var queueSt = DrawActionBase(ref ui, IdQueueButton, layout.QueueRect, pal);
        ui.Icon(IconId.Queue, layout.QueueRect.Center(17f, 17f).Offset(0f, queueSt.PressT * 0.5f),
            Color.Lerp(pal.TextMuted, pal.Text, queueSt.HoverT));
        if (queueSt.Clicked || queueSt.Activated)
        {
            _optionsOpen = false;
            _queueOpen = true;
            _queueShownAt = ui.Now;
        }

        var moreSt = DrawActionBase(ref ui, IdMore, layout.MoreRect, pal);
        Color moreInk = _optionsOpen ? pal.Accent : Color.Lerp(pal.TextMuted, pal.Text, moreSt.HoverT);
        ui.Icon(IconId.More, layout.MoreRect.Center(15f, 15f).Offset(0f, moreSt.PressT * 0.5f), moreInk);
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

    private static WidgetState DrawActionBase(ref Ui ui, int id, in Rect r, in Palette pal)
    {
        var st = ui.Action(id, r, focusable: false, focusRadius: 7f);
        if (st.HoverT > 0.01f)
            ui.Box(r, Kit.Fill(pal.Hover.WithAlpha(0.65f * st.HoverT), 7f));
        return st;
    }

    private void DrawCover(ref Ui ui, in Layout layout, in Palette pal, AtlasRect? cover, bool canPlay)
    {
        var r = layout.Cover;
        const float Radius = 8f;
        var st = ui.Action(IdCover, r, focusable: false, focusRadius: Radius);
        if (cover is { } src)
        {
            using (ui.ClipRounded(r, Radius))
                ui.ImageCover(src, r);
        }
        else
        {
            ui.Box(r, new BoxStyle
            {
                Gradient = Gradient.Diagonal(pal.PlaceholderA, pal.PlaceholderB),
                Border = Color.Transparent,
                BorderWidth = 0f,
                Radius = Radius,
                Padding = 0f,
            });
            ui.Icon(IconId.Music, r.Center(18f, 18f), pal.TextMuted.WithAlpha(0.85f));
        }
        ui.Box(r, Kit.Outline(Color.Transparent, pal.CoverBorder, Radius));

        if (canPlay && (st.Clicked || st.Activated)) _store.TogglePlay();
    }

    private void DrawWindowTools(ref Ui ui, in Layout layout, in Palette pal)
    {
        var closeSt = ui.Action(IdClose, layout.CloseRect, focusable: false, focusRadius: 5f);
        if (closeSt.HoverT > 0.01f)
            ui.Box(layout.CloseRect, Kit.Fill(pal.Danger.WithAlpha(0.9f * closeSt.HoverT), 5f));
        ui.Icon(IconId.Close, layout.CloseRect.Center(11.5f, 11.5f),
            Color.Lerp(pal.TextMuted, Color.White, closeSt.HoverT));
        if (closeSt.Clicked || closeSt.Activated) _closeMini();

        var restoreSt = ui.Action(IdRestore, layout.RestoreRect, focusable: false, focusRadius: 5f);
        DrawToolButtonBg(ref ui, layout.RestoreRect, restoreSt, false, pal);
        ui.Icon(IconId.Restore, layout.RestoreRect.Center(11.5f, 11.5f),
            Color.Lerp(pal.TextMuted, pal.Text, restoreSt.HoverT));
        if (restoreSt.Clicked || restoreSt.Activated) _returnToMain();

        bool pinned = _store.MiniAlwaysOnTop;
        var pinSt = ui.Action(IdPin, layout.PinRect, focusable: false, focusRadius: 5f);
        DrawToolButtonBg(ref ui, layout.PinRect, pinSt, pinned, pal);
        Color pinInk = pinned ? pal.Accent : Color.Lerp(pal.TextMuted, pal.Text, pinSt.HoverT);
        DrawPin(ref ui, layout.PinRect.CenterX, layout.PinRect.CenterY, pinInk);
        if (pinSt.Clicked || pinSt.Activated) _store.SetMiniAlwaysOnTop(!pinned);
    }

    private static void DrawToolButtonBg(ref Ui ui, in Rect r, in WidgetState st, bool active, in Palette pal)
    {
        if (active)
        {
            ui.Box(r, Kit.Fill(pal.AccentSoft, 5f));
            if (st.HoverT > 0.01f)
                ui.Box(r, Kit.Fill(pal.Accent.WithAlpha(0.07f * st.HoverT), 5f));
        }
        else if (st.HoverT > 0.01f)
        {
            ui.Box(r, Kit.Fill(pal.Hover.WithAlpha(st.HoverT), 5f));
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
        float dy = (1f - enter) * 2f;
        var origRect = new Rect(block.X, block.Y + dy, block.W, block.H);
        float scale = SpicaKgTheme.ScaleFor(12f);
        int fit = ui.FitLength(raw, block.W, scale, 0f, bold: true);
        if (fit <= 0) return;
        string text = raw.Length > fit ? raw[..Math.Max(1, fit - 1)] + "…" : raw;
        float cursor = Math.Clamp(player.LyricCursor(idx), 0f, text.Length);
        using (ui.PushOpacity(alpha))
        {
            ui.Text(text, origRect, Kit.Txt(pal.LyricBase, 12f, bold: true) with { NoWrap = true },
                cursor, pal.LyricLit, soft: 1f);
            if (translated)
            {
                var trans = layout.TransRect;
                ui.TextFit(line.Translation, new Rect(trans.X, trans.Y + dy, trans.W, trans.H),
                    Kit.Txt(pal.Trans, 10f));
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
        }
        else
        {
            CommitOpenSeek();
        }

        var track = layout.SeekTrackRect;
        float cy = track.CenterY;
        float t = MathF.Max(st.HoverT, st.PressT);
        float trackH = 2f + 1f * t;
        var trackRect = new Rect(track.X, cy - trackH * 0.5f, track.W, trackH);
        ui.Box(trackRect, Kit.Fill(pal.Track, trackH * 0.5f));
        if (hasTrack && progress > 0.001f)
        {
            float fillW = MathF.Max(trackH, track.W * progress);
            ui.Box(trackRect.Take(MathF.Min(track.W, fillW), trackH),
                Kit.Grad(pal.Accent, pal.AccentTo, trackH * 0.5f));
        }
        if (ready && (t > 0.01f || _seekDragging))
        {
            float kx = track.X + track.W * progress;
            float kr = 2.5f + 1.5f * st.HoverT;
            ui.FillCircle(kx, cy, kr + 1.5f, pal.Accent);
            ui.FillCircle(kx, cy, kr, pal.Thumb);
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
            float x = card.X + QueuePadX;
            float right = card.Right - QueuePadX;
            float headY = card.Y + QueuePadY;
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

    private void DrawOptions(ref Ui ui, in Layout layout, in Palette pal, PlayerState player)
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
        public Color AccentSoft { get; init; }
        public Color Like { get; init; }
        public Color Danger { get; init; }
        public Color Thumb { get; init; }
        public Color LyricBase { get; init; }
        public Color LyricLit { get; init; }
        public Color Trans { get; init; }
        public Color CardFill { get; init; }
        public Color CardBorder { get; init; }
        public Color Shadow { get; init; }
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
        Color shadow = tok.Line.Shadow.WithAlpha(light ? 0.18f : 0.30f);
        return new Palette
        {
            Text = tok.Text.Primary,
            TextDim = tok.Text.Secondary,
            TextMuted = tok.Text.Muted,
            Hover = tok.Nav.HoverBackground,
            Track = theme.App().Player.ProgressTrack,
            Accent = accent,
            AccentTo = tok.Accent.GradientTo,
            AccentSoft = accent.WithAlpha(0.14f),
            Like = tok.Effect.Like,
            Danger = theme.Palette.Danger,
            Thumb = theme.App().Player.Thumb,
            LyricBase = tok.Text.Primary.WithAlpha(0.42f),
            LyricLit = tok.Text.Primary,
            Trans = tok.Text.Secondary.WithAlpha(0.86f),
            CardFill = light
                ? tok.Surface.Base
                : Color.Lerp(tok.Surface.CanvasBottom, Color.Black, 0.22f),
            CardBorder = tok.Effect.GlassRim,
            Shadow = shadow,
            CoverBorder = tok.Effect.GlassRim,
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
        public Rect Card, Panel, Cover, MiddleRect;
        public Rect TitleRect, MetaRect, LyricRect, TransRect;
        public Rect PinRect, RestoreRect, CloseRect, PrevRect, PlayRect, NextRect;
        public Rect LikeRect, LyricBtnRect, ModeRect, QueueRect, MoreRect;
        public Rect SeekTrackRect, SeekHit;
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
