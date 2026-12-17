using System;
using Spica.Abstractions;
using Spica.Runtime;
using Spica.Widgets;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;



internal static class PlaylistCard
{
    internal const float GridGap = 14f;
    internal const float GridMinCard = 160f;
    internal const float ShelfCardW = 172f;

    internal static int GridColumns(float w) => GridLayout.FitColumns(w, GridMinCard, GridGap, 5);

    
    internal static float CardHeight(float w)
    {
        int cols = GridColumns(w);
        float cover = (w - GridGap * (cols - 1)) / cols - 24f;
        return 12f + cover + 10f + 20f + 18f + 6f;
    }

    internal static float GridHeight(int count, float w, float cardH)
    {
        int cols = GridColumns(w);
        return new GridLayout(new Rect(0f, 0f, w, 0f), cols, GridGap, cardH).ContentHeight(count);
    }

    internal static void DrawPlaceholder(ref Ui ui, in Rect r, Playlist playlist, float radius)
    {
        int seed = WidgetId.Hash(playlist.Id.Length > 0 ? playlist.Id : playlist.Name) & int.MaxValue;
        (Color from, Color to) = (seed % 4) switch
        {
            1 => (SpicaKgTheme.AccentAlt, SpicaKgTheme.Cyan),
            2 => (SpicaKgTheme.Gold, SpicaKgTheme.Accent),
            3 => (SpicaKgTheme.Cyan, SpicaKgTheme.AccentAlt),
            _ => (SpicaKgTheme.Accent, SpicaKgTheme.GradTo),
        };
        ui.Box(r, Grad(from, to, radius));
        float icon = MathF.Min(r.W, r.H) * 0.34f;
        ui.Icon(IconId.Music, r.Center(icon, icon), Color.White.WithAlpha(0.82f));
    }

    internal static void DrawCover(ref Ui ui, in ViewContext view, PlayerState state, in Rect r,
        Playlist playlist, bool large, float radius, bool includeOpen = false)
    {
        string cover = view.PlaylistCoverSource(state, playlist, includeOpen);
        if (cover.Length > 0)
        {
            var img = large ? view.LargeCover(cover) : view.SmallCover(cover);
            if (img is { } a)
            {
                ui.Image(a, r);
                return;
            }
        }
        DrawPlaceholder(ref ui, r, playlist, radius);
    }

    internal static void DrawGrid(ref Ui ui, in ViewContext view, PlayerState state, Playlist[] lists, in Rect area, int idBase)
    {
        var tok = ui.Theme.ResolvedTokens;
        int cols = GridColumns(area.W);
        var grid = new GridLayout(area, cols, GridGap, CardHeight(area.W));
        float cover = grid.CellWidth - 24f;

        for (int i = 0; i < lists.Length; i++)
        {
            var p = lists[i];
            var card = grid.Cell(i);
            if (!ui.IsVisible(card)) continue;
            var st = ui.Action(Interaction.Mix(idBase, i), card, focusRadius: 22f);
            var r = card.Offset(0f, -3f * st.HoverT);
            ui.Box(r, Outline(Color.Lerp(tok.Card.Background, tok.Nav.HoverBackground, st.HoverT), tok.Card.Border, 22f));
            DrawCover(ref ui, view, state, r.Inset(12f, 12f, 0f, 0f).Take(cover, cover), p, large: true, radius: SpicaKgTheme.Radius.Md);
            ui.TextFit(p.Name, r.Inset(14f, 12f + cover + 8f, 0f, 0f).Take(cover - 4f, 20f), Txt(tok.BodyStrong.Color, 13f, bold: true));
            
            var subRect = r.Inset(14f, 12f + cover + 28f, 0f, 0f).Take(cover - 4f, 18f);
            if (p.SongIds.Length > 0) ui.TextFit($"{p.SongIds.Length} 首 · {p.Owner}", subRect, Txt(tok.Table.SecondaryText, 12f));
            else ui.TextFit(p.Owner, subRect, Txt(tok.Table.SecondaryText, 12f));
            if (st.Clicked || st.Activated) view.Store.OpenPlaylist(p);
        }
    }
}
