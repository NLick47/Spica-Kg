using System;
using Spica.Abstractions;
using Spica.Hosting;
using Spica.Platform;
using Spica.Runtime;
using Spica.Text;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;

internal sealed class DesktopLyrics : ISatelliteApp
{
    private const int IdBase = 0x7A00_0000;
    private const int IdScroll = IdBase + 1;
    private const int IdHover = IdBase + 2;
    private const int IdUnlock = IdBase + 3;
    private const int IdSettings = IdBase + 4;
    private const int IdSizeDown = IdBase + 5;
    private const int IdSizeUp = IdBase + 6;
    private const int IdSizeTrack = IdBase + 7;
    private const int IdTransChip = IdBase + 8;
    private const int IdTransSwitch = IdBase + 9;
    private const int IdBack = IdBase + 10;
    private const int IdPrev = IdBase + 11;
    private const int IdPlay = IdBase + 12;
    private const int IdNext = IdBase + 13;
    private const int IdLock = IdBase + 14;
    private const int IdClose = IdBase + 15;

    // 控件胶囊的固定尺寸：不随歌词字号缩放
    private const float Big = 40f;
    private const float Small = 34f;
    private const float CtrlGap = 2f;
    private const float SepW = 1f;
    private const float SepGap = 6f;
    private const float PillPad = 6f;

    // 展开设置条
    private const float StripPad = 8f;
    private const float StepGap = 4f;
    private const float StepW = 34f;
    private const float StepH = 30f;
    private const float SliderW = 124f;
    private const float SliderH = 34f;
    private const float SliderInset = 14f;
    private const float SizeLabelW = 28f;
    private const float SectionGap = 7f;
    private const float ChipPadLeft = 7f;
    private const float ChipPadRight = 8f;
    private const float ChipGap = 7f;
    private const float SwitchW = 32f;
    private const float SwitchH = 18f;
    private const float TranslationLabelSize = 12.5f;

    // 锁定后悬浮解锁胶囊的尺寸固定，Update 里轮询鼠标时也要用同一份区域
    private const float UnlockWidth = 96f;
    private const float UnlockHitPad = 6f;

    // 浮层不随应用主题翻转：始终深色玻璃 + 白色描边文字，保证任意壁纸可读
    private static readonly Color GlassTint = new(9, 10, 14);
    private static readonly Color Accent = new(10, 132, 255);
    private static readonly Color AccentTo = new(64, 196, 255);
    private static readonly Color SwitchOnTo = new(59, 184, 255);

    private readonly AppStore _store;
    private readonly string? _shotPath;
    private readonly bool _forceHover;
    private SatelliteWindow? _window;

    private int _song = -1;
    private int _active = -1;
    private bool _locked;
    private bool _hover;
    private bool _unlockArmed;
    private bool _clickThrough;
    private bool _settingsOpen;
    private float _wheelAccum;
    private float _appliedFontSize;
    private bool _settled;
    private int _settledFrames;
    private int _lastX = int.MinValue, _lastY;

    private LyricLine[]? _lyricLines;
    private bool _linesTranslated;
    private Rect _controls;
    private Rect _unlockPill;
    private Rect _unlockHit;
    // 当前帧实际画出的歌词文字区域：未锁定时只有这些区域和控件条接收鼠标，
    // 其余透明背景让点击穿透到下面的其他软件
    private readonly Rect[] _lyricHits = new Rect[8];
    private int _lyricHitCount;

    public DesktopLyrics(AppStore store)
    {
        _store = store;
        _shotPath = Environment.GetEnvironmentVariable("SPICA_KG_LYRIC_SHOT");
        _forceHover = Environment.GetEnvironmentVariable("SPICA_KG_LYRIC_HOVER") is not null;
    }

    public void Attach(SatelliteWindow window)
    {
        ResetInteraction();
        _window = window;
        window.SetHitTest(Hit);

        var bounds = window.UsableBounds;
        var metrics = SpicaKgTheme.DesktopLyric.MetricsFor(_store.DesktopLyricsFontSize);
        _appliedFontSize = metrics.FontSize;
        if (bounds.W <= 0f || bounds.H <= 0f) return;

        // 窗口位置/屏幕边界是物理像素，尺寸和边距要按窗口坐标倍率换算
        float scale = window.CoordinateScale > 0f ? window.CoordinateScale : 1f;
        int width = (int)MathF.Round(metrics.Width * scale);
        int height = (int)MathF.Round(metrics.Height * scale);
        int minX = (int)MathF.Round(bounds.X);
        int minY = (int)MathF.Round(bounds.Y);
        int maxX = Math.Max(minX, (int)MathF.Round(bounds.Right) - width);
        int maxY = Math.Max(minY, (int)MathF.Round(bounds.Bottom) - height);

        if (_store.DesktopLyricsX < 0 || _store.DesktopLyricsY < 0)
        {
            float margin = 48f * scale;
            int x = (int)MathF.Round(bounds.X + (bounds.W - width) * 0.5f);
            int y = (int)MathF.Round(bounds.Bottom - height - margin);
            window.SetPosition(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
            return;
        }

        // 上次保存的位置可能落在已拔掉的显示器上，恢复时夹回当前显示器可用区域
        int sx = window.X, sy = window.Y;
        int cx = Math.Clamp(sx, minX, maxX);
        int cy = Math.Clamp(sy, minY, maxY);
        if (cx != sx || cy != sy) window.SetPosition(cx, cy);
    }

    public void Detach()
    {
        _window = null;
        ResetInteraction();
    }

    // 附属窗口销毁重建后不能沿用旧窗口的穿透/悬停/位置状态
    private void ResetInteraction()
    {
        _clickThrough = false;
        _hover = false;
        _settingsOpen = false;
        _unlockArmed = false;
        _settled = false;
        _settledFrames = 0;
        _lastX = int.MinValue;
        _lastY = 0;
        _song = -1;
        _active = -1;
        _wheelAccum = 0f;
        _lyricLines = null;
        _lyricHitCount = 0;
        _controls = default;
        _unlockPill = default;
        _unlockHit = default;
    }

    private WindowHit Hit(int x, int y)
    {
        // 锁定时整窗鼠标穿透；只有指针移到解锁胶囊上时会临时解除穿透，此时不需要拖动
        if (_locked) return WindowHit.Normal;
        if (_controls.W > 0f && _controls.Contains(x, y)) return WindowHit.Normal;
        // 只有歌词文字本身可拖动，透明留白保持穿透
        return OverLyrics(x, y) ? WindowHit.Draggable : WindowHit.Normal;
    }

    private bool OverLyrics(float x, float y)
    {
        for (int i = 0; i < _lyricHitCount; i++)
            if (_lyricHits[i].Contains(x, y)) return true;
        return false;
    }

    public FontSession BuildFonts(in FontRecipeContext recipe)
    {
        var baker = recipe.CreateBaker(14f, 65536);
        baker.EnableOnDemand();

        var bakery = recipe.CreateBakery(recipe.FontPath, recipe.Text, 65536);
        // 自定义配方也使用带回退链的正文表，缺字由框架统一处理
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

        var player = _store.Player;
        bool show = _store.DesktopLyrics && player is not null && player.Playing >= 0;
        if (window.Visible != show) window.Visible = show;

        _locked = _store.DesktopLyricsLocked;
        if (_locked) _settingsOpen = false;

        // 全局轮询：即使窗口开着鼠标穿透也能知道指针位置
        float px = 0f, py = 0f;
        bool inside = show && window.TryGetPointer(out px, out py);
        bool overUnlock = _locked && inside && _unlockHit.W > 0f && _unlockHit.Contains(px, py);
        if (!_locked || !show) _unlockArmed = false;
        else if (overUnlock) _unlockArmed = true;
        // 按住解锁按钮拖出范围时保持可交互，松开后再恢复穿透
        else if (_unlockArmed && !frame.Context.Input.LeftDown) _unlockArmed = false;

        // 透明背景始终穿透：锁定时整窗穿透，只保留解锁胶囊；未锁定时只让控件条、
        // 歌词文字和按住中的拖动/滑块接收鼠标，不再让整块透明矩形挡住其他软件
        bool interactive = false;
        if (show && inside)
        {
            if (_locked)
            {
                interactive = _unlockArmed;
            }
            else
            {
                interactive = _controls.W > 0f && _controls.Contains(px, py)
                    || OverLyrics(px, py)
                    || frame.Context.Input.LeftDown;
            }
        }

        // 隐藏时不要设置鼠标穿透：Windows 上给从未显示过的隐藏窗口加 WS_EX_LAYERED +
        // SetLayeredWindowAttributes 会让系统持续给它发 WM_PAINT，拖慢整个事件泵。
        bool wantClickThrough = show && !interactive;
        if (_clickThrough != wantClickThrough)
        {
            _clickThrough = wantClickThrough;
            window.SetClickThrough(wantClickThrough);
        }

        _hover = show && (inside || _forceHover);
        if (!_hover)
        {
            _settingsOpen = false;
            _wheelAccum = 0f;
        }

        // 未锁定时悬停滚轮切字号（上滚放大、下滚缩小）
        if (show && !_locked && inside)
        {
            var input = frame.Context.Input;
            float wheel = input.WheelNotches + input.WheelPixelsY / 52f;
            if (MathF.Abs(wheel) > 0.0001f)
            {
                _wheelAccum += wheel;
                int steps = (int)_wheelAccum;
                if (steps != 0)
                {
                    _wheelAccum -= steps;
                    float next = _store.DesktopLyricsFontSize;
                    int dir = Math.Sign(steps);
                    for (int i = 0; i < Math.Abs(steps); i++) next = DesktopLyricsFont.Step(next, dir);
                    _store.SetDesktopLyricsFontSize(next);
                }
            }
        }
        else
        {
            _wheelAccum = 0f;
        }

        // 滚轮改字号后当帧就完成窗口缩放，避免文字按新度量画进旧窗口一帧
        ApplyFontSize(window, _store.DesktopLyricsFontSize);

        if (show)
        {
            int x = window.X, y = window.Y;
            if (x != _lastX || y != _lastY)
            {
                if (_lastX != int.MinValue) _store.SetDesktopLyricsPosition(x, y);
                _lastX = x;
                _lastY = y;
            }
        }

        if (_shotPath is not null && window.Visible && _settled && ++_settledFrames == 3) window.Capture(_shotPath);
    }

    // 字号变化时重设窗口尺寸，并以底边中心为锚点保持歌词在屏幕上的位置
    private void ApplyFontSize(SatelliteWindow window, float fontSize)
    {
        var metrics = SpicaKgTheme.DesktopLyric.MetricsFor(fontSize);
        if (_appliedFontSize > 0f && MathF.Abs(metrics.FontSize - _appliedFontSize) < 0.01f) return;

        window.SetSize(Math.Max(1, (int)MathF.Round(metrics.Width)), Math.Max(1, (int)MathF.Round(metrics.Height)));
        if (_appliedFontSize > 0f)
        {
            var old = SpicaKgTheme.DesktopLyric.MetricsFor(_appliedFontSize);
            float scale = window.CoordinateScale > 0f ? window.CoordinateScale : 1f;
            int oldW = (int)MathF.Round(old.Width * scale);
            int oldH = (int)MathF.Round(old.Height * scale);
            int newW = (int)MathF.Round(metrics.Width * scale);
            int newH = (int)MathF.Round(metrics.Height * scale);
            int x = window.X + (oldW - newW) / 2;
            int y = window.Y + oldH - newH;

            var bounds = window.UsableBounds;
            if (bounds.W > 0f && bounds.H > 0f)
            {
                int minX = (int)MathF.Round(bounds.X);
                int minY = (int)MathF.Round(bounds.Y);
                int maxX = Math.Max(minX, (int)MathF.Round(bounds.Right) - newW);
                int maxY = Math.Max(minY, (int)MathF.Round(bounds.Bottom) - newH);
                x = Math.Clamp(x, minX, maxX);
                y = Math.Clamp(y, minY, maxY);
            }
            window.SetPosition(x, y);
        }
        _appliedFontSize = metrics.FontSize;
    }

    public void Draw(ref Ui ui)
    {
        _lyricHitCount = 0;
        _controls = default;
        _unlockHit = default;
        var s = _store.Player;
        if (s is null || s.Playing < 0) return;

        var lines = s.LyricsOf(s.Playing);
        int n = lines.Length;
        if (n == 0) return;
        if (!ReferenceEquals(lines, _lyricLines))
        {
            _lyricLines = lines;
            _linesTranslated = HasAnyTranslation(lines);
        }
        int active = s.LyricIndex();

        if (s.Playing != _song || Math.Abs(active - _active) > 1) ui.SetSpringValue(IdScroll, active);
        _song = s.Playing;
        _active = active;

        float scroll = ui.SpringValue(IdScroll, active,
            SpicaKgTheme.DesktopLyric.Stiffness, SpicaKgTheme.DesktopLyric.Damping);
        _settled = MathF.Abs(scroll - active) < 0.002f;
        float w = ui.Context.ViewportW, h = ui.Context.ViewportH;
        var m = SpicaKgTheme.DesktopLyric.MetricsFor(_store.DesktopLyricsFontSize);
        float textW = w - m.Pad * 2f;
        float size = m.Size;
        bool translated = _store.DesktopLyricsTranslation && _linesTranslated;
        float lineH = translated ? m.TranslatedLineHeight : m.LineHeight;

        int from = Math.Max(0, active - 1), to = Math.Min(n - 1, active + 2);
        for (int i = from; i <= to; i++)
        {
            float d = Math.Clamp(i - scroll, -1f, 2f);
            float alpha = d <= 0f ? 1f + d
                : d <= 1f ? 1f + (SpicaKgTheme.DesktopLyric.NextAlpha - 1f) * d
                : SpicaKgTheme.DesktopLyric.NextAlpha * (2f - d);
            if (alpha < 0.01f) continue;

            float zoom = 1f + (SpicaKgTheme.DesktopLyric.NextScale - 1f) * MathF.Min(MathF.Abs(d), 1f);
            float centerY = m.Anchor + d * lineH;
            var r = translated
                ? new Rect(m.Pad, centerY - (m.TranslationRowHeight + m.TranslationGap) * 0.5f * zoom - m.OriginalRowHeight * 0.5f, textW, m.OriginalRowHeight)
                : new Rect(m.Pad, centerY - lineH * 0.5f, textW, lineH);
            string text = lines[i].Text;
            int len = ui.FitLength(text, textW / zoom, SpicaKgTheme.ScaleFor(size), 0f, bold: true);
            if (len == 0) continue;
            var span = text.AsSpan(0, len);
            AddLyricHit(r, ui.MeasureText(span, SpicaKgTheme.ScaleFor(size), 0f, bold: true), zoom);
            var outline = new TextStyle
            {
                OutlineColor = Color.Black.WithAlpha(0.62f * alpha),
                OutlineWidth = m.Stroke,
            };

            if (i == active)
            {
                float cursor = MathF.Min(s.LyricCursor(active), len);
                ui.Text(span, r,
                    Kit.Txt(Color.White.WithAlpha(alpha * SpicaKgTheme.DesktopLyric.UnsungAlpha), size, bold: true, alignX: 0.5f) with
                    {
                        Zoom = zoom,
                        OutlineColor = outline.OutlineColor,
                        OutlineWidth = outline.OutlineWidth,
                    },
                    cursor + m.SoftEdge - 1f,
                    Color.White.WithAlpha(alpha),
                    soft: m.SoftEdge);
            }
            else
            {
                ui.Text(span, r,
                    Kit.Txt(Color.White.WithAlpha(alpha), size, bold: true, alignX: 0.5f) with
                    {
                        Zoom = zoom,
                        OutlineColor = outline.OutlineColor,
                        OutlineWidth = outline.OutlineWidth,
                    });
            }

            if (!translated || lines[i].Translation is not { Length: > 0 } translation) continue;
            int tlen = ui.FitLength(translation, textW / zoom,
                SpicaKgTheme.ScaleFor(m.TranslationSize), 0f, bold: false);
            if (tlen == 0) continue;
            float transCenterY = centerY + (m.OriginalRowHeight + m.TranslationGap) * 0.5f * zoom;
            var tr = new Rect(m.Pad, transCenterY - m.TranslationRowHeight * 0.5f, textW, m.TranslationRowHeight);
            AddLyricHit(tr, ui.MeasureText(translation.AsSpan(0, tlen),
                SpicaKgTheme.ScaleFor(m.TranslationSize), 0f, bold: false), zoom);
            ui.Text(translation.AsSpan(0, tlen), tr,
                Kit.Txt(Color.White.WithAlpha(alpha * SpicaKgTheme.DesktopLyric.TranslationAlpha),
                    m.TranslationSize, alignX: 0.5f) with
                {
                    Zoom = zoom,
                    OutlineColor = outline.OutlineColor,
                    OutlineWidth = outline.OutlineWidth,
                });
        }

        DrawControls(ref ui, s, w, h);
    }

    private void AddLyricHit(in Rect r, float textWidth, float zoom)
    {
        if (_lyricHitCount >= _lyricHits.Length || textWidth <= 0f || r.W <= 0f) return;
        float w = MathF.Min(textWidth * zoom, r.W) + 16f;
        float h = r.H * zoom + 10f;
        _lyricHits[_lyricHitCount++] = new Rect(
            r.CenterX - w * 0.5f, r.CenterY - h * 0.5f, w, h);
    }

    private static bool HasAnyTranslation(LyricLine[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Translation is { Length: > 0 }) return true;
        return false;
    }

    private void DrawControls(ref Ui ui, PlayerState s, float w, float h)
    {
        // 命中和鼠标穿透判断用上一帧画完的区域：Update 在 Draw 之前跑
        float barH = SpicaKgTheme.DesktopLyric.BarHeight;
        float barY = h - barH - SpicaKgTheme.DesktopLyric.BarBottomMargin;
        float barW = _locked ? UnlockWidth : _settingsOpen ? StripWidth(ref ui) : PillWidth();
        var bar = new Rect((w - barW) * 0.5f, barY, barW, barH);
        _controls = bar.Inset(-4f, -4f, -4f, -4f);
        _unlockPill = new Rect((w - UnlockWidth) * 0.5f, barY, UnlockWidth, barH);
        _unlockHit = _unlockPill.Inset(-UnlockHitPad, -UnlockHitPad, -UnlockHitPad, -UnlockHitPad);

        float show = ui.AnimValue(IdHover, _hover ? 1f : 0f, SpicaKgTheme.DesktopLyric.HoverHalfLife);

        if (_locked)
        {
            if (_unlockArmed)
            {
                var unlock = ui.Action(IdUnlock, _unlockPill, focusable: false,
                    focusRadius: _unlockPill.H * 0.5f);
                if (unlock.Clicked || unlock.Activated) _store.SetDesktopLyricsLocked(false);
            }
            if (show < 0.02f) return;
            DrawUnlock(ref ui, show);
            return;
        }

        if (show < 0.02f) return;

        using (ui.PushOpacity(show))
        {
            DrawGlassBar(ref ui, bar);
            if (_settingsOpen) DrawSettings(ref ui, bar);
            else DrawTransport(ref ui, s, bar);
        }
    }

    private static float PillWidth()
        => PillPad * 2f + Big * 3f + CtrlGap * 2f + SepGap * 2f + SepW + Big + CtrlGap * 2f + Small * 2f;

    private static float StripWidth(ref Ui ui)
    {
        float labelW = ui.MeasureText("翻译", SpicaKgTheme.ScaleFor(TranslationLabelSize));
        float chipW = ChipPadLeft + labelW + ChipGap + SwitchW + ChipPadRight;
        return StripPad * 2f + StepW * 2f + StepGap * 2f + SliderW + 2f + SizeLabelW
            + SectionGap * 4f + SepW * 2f + chipW + Small;
    }

    private static void DrawGlassBar(ref Ui ui, in Rect r)
    {
        ui.Shadow(r, r.H * 0.5f, Color.Black.WithAlpha(0.38f), 10f, 4f);
        ui.Box(r, new BoxStyle
        {
            Fill = GlassTint.WithAlpha(0.58f),
            Border = Color.White.WithAlpha(0.13f),
            BorderWidth = 1f,
            Radius = r.H * 0.5f,
            Padding = 0f,
        });
    }

    private void DrawTransport(ref Ui ui, PlayerState s, in Rect bar)
    {
        float cy = bar.CenterY;
        float x = bar.X + PillPad;
        var prevR = new Rect(x, cy - Big * 0.5f, Big, Big);
        x += Big + CtrlGap;
        var playR = new Rect(x, cy - Big * 0.5f, Big, Big);
        x += Big + CtrlGap;
        var nextR = new Rect(x, cy - Big * 0.5f, Big, Big);
        x += Big + SepGap;
        float sepX = x;
        x += SepW + SepGap;
        var settingsR = new Rect(x, cy - Big * 0.5f, Big, Big);
        x += Big + CtrlGap;
        var lockR = new Rect(x, cy - Small * 0.5f, Small, Small);
        x += Small + CtrlGap;
        var closeR = new Rect(x, cy - Small * 0.5f, Small, Small);

        if (IconButton(ref ui, IdPrev, prevR, IconId.Previous, 22f)) _store.Prev();
        if (IconButton(ref ui, IdPlay, playR, s.IsPlaying ? IconId.Pause : IconId.Play, 22f)) _store.TogglePlay();
        if (IconButton(ref ui, IdNext, nextR, IconId.Next, 22f)) _store.Next();
        ui.Hairline(sepX, cy - 9f, 18f, vertical: true, Color.White.WithAlpha(0.14f));
        if (TextButton(ref ui, IdSettings, settingsR, "Aa", 13f, active: false))
        {
            _settingsOpen = true;
            _wheelAccum = 0f;
        }
        if (IconButton(ref ui, IdLock, lockR, IconId.Lock, 20f)) _store.SetDesktopLyricsLocked(true);
        if (IconButton(ref ui, IdClose, closeR, IconId.Close, 20f)) _store.SetDesktopLyrics(false);
    }

    private void DrawSettings(ref Ui ui, in Rect bar)
    {
        float cy = bar.CenterY;
        float translationLabelW = ui.MeasureText("翻译", SpicaKgTheme.ScaleFor(TranslationLabelSize));
        float chipW = ChipPadLeft + translationLabelW + ChipGap + SwitchW + ChipPadRight;
        float x = bar.X + StripPad;

        var minusR = new Rect(x, cy - StepH * 0.5f, StepW, StepH);
        x += StepW + StepGap;
        var trackR = new Rect(x, cy - SliderH * 0.5f, SliderW, SliderH);
        x += SliderW + StepGap;
        var plusR = new Rect(x, cy - StepH * 0.5f, StepW, StepH);
        x += StepW + 2f;
        var labelR = new Rect(x, cy - 10f, SizeLabelW, 20f);
        x += SizeLabelW + SectionGap;
        float sep1X = x;
        x += SepW + SectionGap;
        var chipR = new Rect(x, cy - 15f, chipW, 30f);
        x += chipW + SectionGap;
        float sep2X = x;
        x += SepW + SectionGap;
        var backR = new Rect(x, cy - Small * 0.5f, Small, Small);

        int index = DesktopLyricsFont.IndexOf(_store.DesktopLyricsFontSize);
        int last = DesktopLyricsFont.Sizes.Length - 1;
        bool dec = StepButton(ref ui, IdSizeDown, minusR, "A-", enabled: index > 0);
        bool inc = StepButton(ref ui, IdSizeUp, plusR, "A+", enabled: index < last);
        if (dec) _store.SetDesktopLyricsFontSize(DesktopLyricsFont.Step(_store.DesktopLyricsFontSize, -1));
        else if (inc) _store.SetDesktopLyricsFontSize(DesktopLyricsFont.Step(_store.DesktopLyricsFontSize, 1));

        DrawSizeSlider(ref ui, trackR);

        ui.Text(DesktopLyricsFont.Label(_store.DesktopLyricsFontSize), labelR,
            Kit.Txt(Color.White.WithAlpha(0.72f), 12f, bold: true, alignX: 0.5f));

        ui.Hairline(sep1X, cy - 9f, 18f, vertical: true, Color.White.WithAlpha(0.14f));
        DrawTranslationChip(ref ui, chipR, translationLabelW, cy);
        ui.Hairline(sep2X, cy - 9f, 18f, vertical: true, Color.White.WithAlpha(0.14f));

        if (TextButton(ref ui, IdBack, backR, "Aa", 13f, active: true)) _settingsOpen = false;
    }

    private static bool StepButton(ref Ui ui, int id, in Rect r, string label, bool enabled)
    {
        // 禁用态只做悬停占位，不触发手型光标和按下样式
        var st = enabled ? ui.Action(id, r, focusable: false, focusRadius: 9f) : ui.Hover(id, r);
        if (enabled && st.HoverT > 0.01f)
            ui.Box(r, Kit.Fill(Color.White.WithAlpha(0.13f * st.HoverT), 9f));
        float alpha = enabled ? 0.88f + 0.12f * st.HoverT : 0.28f;
        float inset = st.PressT * 0.8f;
        ui.Text(label, r.Offset(0f, inset), Kit.Txt(Color.White.WithAlpha(alpha), 12.5f, bold: true, alignX: 0.5f));
        return enabled && (st.Clicked || st.Activated);
    }

    private void DrawSizeSlider(ref Ui ui, in Rect r)
    {
        var st = ui.Action(IdSizeTrack, r, focusable: false, focusRadius: r.H * 0.5f);
        if (st.Hovered || st.Held) Interaction.SetCursor(ui.Context, CursorShape.ResizeH);
        int last = DesktopLyricsFont.Sizes.Length - 1;
        if (st.Held)
        {
            float t = Math.Clamp((ui.Context.Input.MouseX - (r.X + SliderInset)) / (SliderW - SliderInset * 2f), 0f, 1f);
            int picked = (int)MathF.Round(t * last);
            _store.SetDesktopLyricsFontSize(DesktopLyricsFont.Sizes[picked]);
        }

        int index = DesktopLyricsFont.IndexOf(_store.DesktopLyricsFontSize);
        float t01 = index / (float)last;
        float cy = r.CenterY;
        float trackX = r.X + 7f;
        float trackW = r.W - 14f;
        float trackY = cy - 1.5f;
        float fillX = r.X + SliderInset;
        float travel = r.W - SliderInset * 2f;
        float thumbX = fillX + travel * t01;

        ui.Box(new Rect(trackX, trackY, trackW, 3f), Kit.Fill(Color.White.WithAlpha(0.18f), 1.5f));
        if (index > 0)
        {
            float fillW = MathF.Max(0f, thumbX - trackX);
            if (fillW > 0.5f)
            {
                ui.Box(new Rect(trackX, trackY, fillW, 3f), new BoxStyle
                {
                    Gradient = Gradient.Horizontal(Accent, AccentTo),
                    Border = Color.Transparent,
                    BorderWidth = 0f,
                    Radius = 1.5f,
                    Padding = 0f,
                });
            }
        }

        for (int i = 0; i <= last; i++)
        {
            float tx = fillX + travel * (i / (float)last);
            ui.FillCircle(tx, cy, 2f, i <= index ? Color.White.WithAlpha(0.88f) : Color.White.WithAlpha(0.34f));
        }

        float radius = 7f * (1f + 0.12f * st.HoverT + 0.06f * st.PressT);
        ui.FillCircle(thumbX, cy + 1f, radius + 0.5f, Color.Black.WithAlpha(0.26f));
        ui.FillCircle(thumbX, cy, radius, Color.White);
    }

    private void DrawTranslationChip(ref Ui ui, in Rect chip, float labelW, float cy)
    {
        var st = ui.Action(IdTransChip, chip, focusable: false, focusRadius: 10f);
        if (st.HoverT > 0.01f)
            ui.Box(chip, Kit.Fill(Color.White.WithAlpha(0.08f * st.HoverT), 10f));

        ui.Text("翻译", new Rect(chip.X + ChipPadLeft, cy - 9f, labelW, 18f),
            Kit.Txt(Color.White.WithAlpha(0.88f), TranslationLabelSize, alignX: 0f));

        bool on = _store.DesktopLyricsTranslation;
        float onT = ui.AnimValue(IdTransSwitch, on ? 1f : 0f, 0.075f);
        var sw = new Rect(chip.Right - ChipPadRight - SwitchW, cy - SwitchH * 0.5f, SwitchW, SwitchH);
        var off = Color.White.WithAlpha(0.17f);
        Color from = Color.Lerp(off, Accent, onT);
        Color to = Color.Lerp(off, SwitchOnTo, onT);
        ui.Box(sw, new BoxStyle
        {
            Gradient = Gradient.Horizontal(from, to),
            Border = Color.White.WithAlpha(0.06f),
            BorderWidth = 1f,
            Radius = sw.H * 0.5f,
            Padding = 0f,
        });

        const float knobR = 7f;
        float knobX = sw.X + 2f + knobR + onT * (SwitchW - 4f - knobR * 2f);
        float knobY = sw.CenterY;
        ui.FillCircle(knobX, knobY + 1f, knobR, Color.Black.WithAlpha(0.30f));
        ui.FillCircle(knobX, knobY, knobR, Color.White);

        if (st.Clicked || st.Activated) _store.SetDesktopLyricsTranslation(!on);
    }

    private static bool IconButton(ref Ui ui, int id, in Rect r, IconId icon, float iconSize)
    {
        var st = ui.Action(id, r, focusable: false, focusRadius: r.H * 0.5f);
        if (st.HoverT > 0.01f)
            ui.FillCircle(r.CenterX, r.CenterY, r.W * 0.5f, Color.White.WithAlpha(0.14f * st.HoverT));
        float inset = st.PressT * 1.25f;
        ui.Icon(icon, r.Center(iconSize, iconSize).Offset(inset, inset),
            Color.White.WithAlpha(0.92f + 0.08f * st.HoverT));
        return st.Clicked || st.Activated;
    }

    private static bool TextButton(ref Ui ui, int id, in Rect r, string label, float size, bool active)
    {
        var st = ui.Action(id, r, focusable: false, focusRadius: r.H * 0.5f);
        if (active)
            ui.FillCircle(r.CenterX, r.CenterY, r.W * 0.5f, Color.White.WithAlpha(0.19f + 0.05f * st.HoverT));
        else if (st.HoverT > 0.01f)
            ui.FillCircle(r.CenterX, r.CenterY, r.W * 0.5f, Color.White.WithAlpha(0.14f * st.HoverT));
        float inset = st.PressT * 1.25f;
        var color = active ? Color.White : Color.White.WithAlpha(0.9f + 0.1f * st.HoverT);
        ui.Text(label, r.Offset(inset, inset), Kit.Txt(color, size, bold: true, alignX: 0.5f));
        return st.Clicked || st.Activated;
    }

    private void DrawUnlock(ref Ui ui, float show)
    {
        using (ui.PushOpacity(show))
        {
            var pill = _unlockPill;
            float cy = pill.CenterY;
            ui.Shadow(pill, pill.H * 0.5f, Color.Black.WithAlpha(0.38f), 10f, 4f);
            ui.Box(pill, new BoxStyle
            {
                Fill = GlassTint.WithAlpha(_unlockArmed ? 0.72f : 0.58f),
                Border = Color.White.WithAlpha(_unlockArmed ? 0.24f : 0.13f),
                BorderWidth = 1f,
                Radius = pill.H * 0.5f,
                Padding = 0f,
            });

            const float iconSize = 18f;
            const float gap = 6f;
            const float labelSize = 14f;
            float labelW = ui.MeasureText("解锁", SpicaKgTheme.ScaleFor(labelSize), bold: true);
            float contentW = iconSize + gap + labelW;
            float x = pill.CenterX - contentW * 0.5f;
            Color ink = Color.White.WithAlpha(_unlockArmed ? 1f : 0.9f);
            ui.Icon(IconId.Lock, new Rect(x, cy - iconSize * 0.5f, iconSize, iconSize), ink);
            ui.Text("解锁", new Rect(x + iconSize + gap, pill.Y, labelW + 4f, pill.H),
                Kit.Txt(ink, labelSize, bold: true));
        }
    }
}
