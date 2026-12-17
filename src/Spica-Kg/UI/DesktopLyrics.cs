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

    private const float Pad = 24f;
    private const float Big = 40f;
    private const float Small = 34f;
    private const float Gap = 4f;
    private const float PillPad = 6f;

    // 锁定后悬浮解锁胶囊的尺寸固定，Update 里轮询鼠标时也要用同一份区域
    private const float UnlockWidth = 96f;
    private const float UnlockHitPad = 6f;
    private const float PillBottomMargin = 8f;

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
    private bool _settled;
    private int _settledFrames;
    private int _lastX = int.MinValue, _lastY;

    private LyricLine[]? _lyricLines;
    private bool _linesTranslated;
    private Rect _controls;
    private Rect _unlockPill;
    private Rect _unlockHit;

    public DesktopLyrics(AppStore store)
    {
        _store = store;
        _shotPath = Environment.GetEnvironmentVariable("SPICA_KG_LYRIC_SHOT");
        _forceHover = Environment.GetEnvironmentVariable("SPICA_KG_LYRIC_HOVER") is not null;
    }

    public void Attach(SatelliteWindow window)
    {
        _window = window;
        window.SetHitTest(Hit);

        var bounds = window.UsableBounds;
        if (bounds.W <= 0f || bounds.H <= 0f) return;

        // 窗口位置/屏幕边界是物理像素，尺寸和边距要按窗口坐标倍率换算
        float scale = window.CoordinateScale > 0f ? window.CoordinateScale : 1f;
        int width = (int)MathF.Round(SpicaKgTheme.DesktopLyric.Width * scale);
        int height = (int)MathF.Round(SpicaKgTheme.DesktopLyric.Height * scale);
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

    private WindowHit Hit(int x, int y)
    {
        // 锁定时整窗鼠标穿透；只有指针移到解锁胶囊上时会临时解除穿透，此时不需要拖动
        if (_locked) return WindowHit.Normal;
        return _controls.Contains(x, y) ? WindowHit.Normal : WindowHit.Draggable;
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

        // 全局轮询：即使窗口开着鼠标穿透也能知道指针位置
        float px = 0f, py = 0f;
        bool inside = show && window.TryGetPointer(out px, out py);
        bool overUnlock = _locked && inside && _unlockHit.W > 0f && _unlockHit.Contains(px, py);
        if (!_locked || !show) _unlockArmed = false;
        else if (overUnlock) _unlockArmed = true;
        // 按住解锁按钮拖出范围时保持可交互，松开后再恢复穿透
        else if (_unlockArmed && !frame.Context.Input.LeftDown) _unlockArmed = false;

        bool wantClickThrough = _locked && !_unlockArmed;
        if (_clickThrough != wantClickThrough)
        {
            _clickThrough = wantClickThrough;
            window.SetClickThrough(wantClickThrough);
        }

        _hover = show && (inside || _forceHover);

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

    public void Draw(ref Ui ui)
    {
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
        float textW = w - Pad * 2f;
        float size = SpicaKgTheme.DesktopLyric.Size;
        bool translated = _store.LyricsTranslation && _linesTranslated;
        float lineH = translated ? SpicaKgTheme.DesktopLyric.TranslatedLineHeight : SpicaKgTheme.DesktopLyric.LineHeight;

        int from = Math.Max(0, active - 1), to = Math.Min(n - 1, active + 2);
        for (int i = from; i <= to; i++)
        {
            float d = Math.Clamp(i - scroll, -1f, 2f);
            float alpha = d <= 0f ? 1f + d
                : d <= 1f ? 1f + (SpicaKgTheme.DesktopLyric.NextAlpha - 1f) * d
                : SpicaKgTheme.DesktopLyric.NextAlpha * (2f - d);
            if (alpha < 0.01f) continue;

            float zoom = 1f + (SpicaKgTheme.DesktopLyric.NextScale - 1f) * MathF.Min(MathF.Abs(d), 1f);
            float centerY = SpicaKgTheme.DesktopLyric.Anchor + d * lineH;
            var r = translated
                ? new Rect(Pad, centerY - (SpicaKgTheme.DesktopLyric.TranslationRowHeight + SpicaKgTheme.DesktopLyric.TranslationGap) * 0.5f * zoom - SpicaKgTheme.DesktopLyric.OriginalRowHeight * 0.5f, textW, SpicaKgTheme.DesktopLyric.OriginalRowHeight)
                : new Rect(Pad, centerY - lineH * 0.5f, textW, lineH);
            string text = lines[i].Text;
            int len = ui.FitLength(text, textW / zoom, SpicaKgTheme.ScaleFor(size), 0f, bold: true);
            if (len == 0) continue;
            var span = text.AsSpan(0, len);
            var outline = new TextStyle
            {
                OutlineColor = Color.Black.WithAlpha(0.62f * alpha),
                OutlineWidth = SpicaKgTheme.DesktopLyric.Stroke,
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
                    cursor + SpicaKgTheme.DesktopLyric.SoftEdge - 1f,
                    Color.White.WithAlpha(alpha),
                    soft: SpicaKgTheme.DesktopLyric.SoftEdge);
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
                SpicaKgTheme.ScaleFor(SpicaKgTheme.DesktopLyric.TranslationSize), 0f, bold: false);
            if (tlen == 0) continue;
            float transCenterY = centerY + (SpicaKgTheme.DesktopLyric.OriginalRowHeight + SpicaKgTheme.DesktopLyric.TranslationGap) * 0.5f * zoom;
            var tr = new Rect(Pad, transCenterY - SpicaKgTheme.DesktopLyric.TranslationRowHeight * 0.5f, textW, SpicaKgTheme.DesktopLyric.TranslationRowHeight);
            ui.Text(translation.AsSpan(0, tlen), tr,
                Kit.Txt(Color.White.WithAlpha(alpha * SpicaKgTheme.DesktopLyric.TranslationAlpha),
                    SpicaKgTheme.DesktopLyric.TranslationSize, alignX: 0.5f) with
                {
                    Zoom = zoom,
                    OutlineColor = outline.OutlineColor,
                    OutlineWidth = outline.OutlineWidth,
                });
        }

        DrawControls(ref ui, s, w, h, lineH);
    }

    private static bool HasAnyTranslation(LyricLine[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Translation is { Length: > 0 }) return true;
        return false;
    }

    private void DrawControls(ref Ui ui, PlayerState s, float w, float h, float lineH)
    {
        // 命中和鼠标穿透判断用上一帧画完的区域：Update 在 Draw 之前跑
        float pillY = MathF.Min(h - Big - PillBottomMargin, SpicaKgTheme.DesktopLyric.Anchor + lineH + 20f);
        float pillW = Big * 3f + Small * 2f + Gap * 4f + PillPad * 2f;
        var pill = new Rect((w - pillW) * 0.5f, pillY, pillW, Big);
        _controls = pill.Inset(-4f, -4f, -4f, -4f);
        _unlockPill = new Rect((w - UnlockWidth) * 0.5f, pillY, UnlockWidth, Big);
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

        ui.Box(pill, Kit.Fill(Color.Black.WithAlpha(0.55f * show), pill.H * 0.5f));

        float x = pill.X + PillPad;
        float cy = pill.CenterY;
        if (Button(ref ui, IdBase + 10, IconId.Previous, new Rect(x, cy - Big * 0.5f, Big, Big), show, 22f)) _store.Prev();
        x += Big + Gap;
        if (Button(ref ui, IdBase + 11, s.IsPlaying ? IconId.Pause : IconId.Play, new Rect(x, cy - Big * 0.5f, Big, Big), show, 22f))
            _store.TogglePlay();
        x += Big + Gap;
        if (Button(ref ui, IdBase + 12, IconId.Next, new Rect(x, cy - Big * 0.5f, Big, Big), show, 22f)) _store.Next();
        x += Big + Gap;
        if (Button(ref ui, IdBase + 13, IconId.Lock, new Rect(x, cy - Small * 0.5f, Small, Small), show, 20f))
            _store.SetDesktopLyricsLocked(true);
        x += Small + Gap;
        if (Button(ref ui, IdBase + 14, IconId.Close, new Rect(x, cy - Small * 0.5f, Small, Small), show, 20f))
            _store.SetDesktopLyrics(false);
    }

    private void DrawUnlock(ref Ui ui, float show)
    {
        var pill = _unlockPill;
        float fill = (_unlockArmed ? 0.78f : 0.55f) * show;
        if (_unlockArmed)
        {
            ui.Box(pill, Kit.Outline(Color.Black.WithAlpha(fill), Color.White.WithAlpha(0.22f * show),
                pill.H * 0.5f));
        }
        else
        {
            ui.Box(pill, Kit.Fill(Color.Black.WithAlpha(fill), pill.H * 0.5f));
        }

        const float iconSize = 18f;
        const float gap = 6f;
        const float labelSize = 14f;
        float labelW = ui.MeasureText("解锁", SpicaKgTheme.ScaleFor(labelSize), bold: true);
        float contentW = iconSize + gap + labelW;
        float x = pill.CenterX - contentW * 0.5f;
        float cy = pill.CenterY;
        Color ink = Color.White.WithAlpha((_unlockArmed ? 1f : 0.9f) * show);
        ui.Icon(IconId.Lock, new Rect(x, cy - iconSize * 0.5f, iconSize, iconSize), ink);
        ui.Text("解锁", new Rect(x + iconSize + gap, pill.Y, labelW + 4f, pill.H),
            Kit.Txt(ink, labelSize, bold: true));
    }

    private static bool Button(ref Ui ui, int id, IconId icon, in Rect r, float show, float iconSize)
    {
        var st = ui.Action(id, r, focusable: false, focusRadius: r.H * 0.5f);
        if (st.HoverT > 0.01f)
            ui.FillCircle(r.CenterX, r.CenterY, r.W * 0.5f, Color.White.WithAlpha(0.16f * st.HoverT * show));
        float inset = st.PressT * 1.25f;
        ui.Icon(icon, r.Center(iconSize, iconSize).Offset(inset, inset), Color.White.WithAlpha(0.92f * show));
        return st.Clicked || st.Activated;
    }
}
