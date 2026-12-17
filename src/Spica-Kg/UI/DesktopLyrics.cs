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

    private const float Pad = 24f;
    private const float Big = 40f;      
    private const float Small = 34f;    
    private const float Gap = 4f;
    private const float PillPad = 6f;

    private readonly AppStore _store;
    private readonly string? _shotPath;
    private readonly bool _forceHover;
    private SatelliteWindow? _window;

    private int _song = -1;
    private int _active = -1;
    private bool _locked;
    private bool _hover;
    private bool _settled;
    private int _settledFrames;
    private int _lastX = int.MinValue, _lastY;

    
    private bool _controlsLive;
    private Rect _controls;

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

        
        if (_store.DesktopLyricsX < 0)
        {
            var bounds = window.UsableBounds;
            if (bounds.W > 0f)
                window.SetPosition(
                    (int)(bounds.X + (bounds.W - SpicaKgTheme.DesktopLyric.Width) * 0.5f),
                    (int)(bounds.Bottom - SpicaKgTheme.DesktopLyric.Height - 48f));
        }
    }

    private WindowHit Hit(int x, int y)
        => _controlsLive && _controls.Contains(x, y) ? WindowHit.Normal : WindowHit.Draggable;

    
    
    public FontSession BuildFonts(in FontRecipeContext recipe)
    {
        float uiScale = recipe.Dpi <= 0f ? 1f : recipe.Dpi;

        var baker = new FontBaker(recipe.Atlas, recipe.FontPath, 14f * uiScale, 65536, recipe.PhaseCount);
        baker.EnableOnDemand();

        var bakery = new FontBakery(recipe.Atlas, recipe.FontPath, recipe.Text, 65536, recipe.PhaseCount);
        var fonts = new FontSet(baker.Table);
        fonts.SetFactory(size => bakery.Bake(size, bakeCharset: false));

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
                    
                    var normal = bakery.Bake(size, bakeCharset: false);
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

        if (_locked != _store.DesktopLyricsLocked)
        {
            _locked = _store.DesktopLyricsLocked;
            window.SetClickThrough(_locked);
            
            window.SetHitTest(_locked ? null : Hit);
        }

        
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
        _hover = window.PointerInside || _forceHover;

        
        if (_shotPath is not null && window.Visible && _settled && ++_settledFrames == 3) window.Capture(_shotPath);
    }

    public void Draw(ref Ui ui)
    {
        var s = _store.Player;
        if (s is null || s.Playing < 0) return;

        var lines = s.LyricsOf(s.Playing);
        int n = lines.Length;
        if (n == 0) return;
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
        bool translated = _store.LyricsTranslation && HasAnyTranslation(lines);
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
        float show = ui.AnimValue(IdHover, _hover && !_locked ? 1f : 0f, SpicaKgTheme.DesktopLyric.HoverHalfLife);
        float pillW = Big * 3f + Small * 2f + Gap * 4f + PillPad * 2f;
        float pillY = MathF.Min(h - Big - 8f, SpicaKgTheme.DesktopLyric.Anchor + lineH + 20f);
        var pill = new Rect((w - pillW) * 0.5f, pillY, pillW, Big);
        _controls = pill.Inset(-4f, -4f, -4f, -4f);
        _controlsLive = show > 0.5f;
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
