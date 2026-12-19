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
        Playlist playlist, CoverRole role, float radius, bool includeOpen = false)
    {
        string cover = view.PlaylistCoverSource(state, playlist, includeOpen);
        if (cover.Length > 0)
        {
            var img = view.Cover(cover, role);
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
            if (st.HoverT > 0.01f)
                ui.Shadow(r, 22f, tok.Card.Shadow.MultiplyAlpha(0.45f * st.HoverT));
            ui.Box(r, Outline(Color.Lerp(tok.Card.Background, tok.Nav.HoverBackground, st.HoverT),
                Color.Lerp(tok.Card.Border, SpicaKgTheme.LineStrong, st.HoverT * 0.7f), 22f));
            DrawCover(ref ui, view, state, r.Inset(12f, 12f, 0f, 0f).Take(cover, cover), p, CoverRole.Card, SpicaKgTheme.Radius.Md);
            string title = p.Name.Replace('\n', ' ').Replace('\r', ' ');
            string owner = p.Owner.Replace('\n', ' ').Replace('\r', ' ');
            ui.TextFit(title, r.Inset(14f, 12f + cover + 8f, 0f, 0f).Take(cover - 4f, 20f), Txt(tok.BodyStrong.Color, 13f, bold: true));
            
            var subRect = r.Inset(14f, 12f + cover + 28f, 0f, 0f).Take(cover - 4f, 18f);
            if (p.SongIds.Length > 0) ui.TextFit($"{p.SongIds.Length} 首 · {owner}", subRect, Txt(tok.Table.SecondaryText, 12f));
            else ui.TextFit(owner, subRect, Txt(tok.Table.SecondaryText, 12f));
            if (st.Clicked || st.Activated) view.Store.OpenPlaylist(p);
        }
    }

    
    internal static void DrawRecommendedGrid(ref Ui ui, in ViewContext view, PlayerState state,
        Playlist[] lists, in Rect area, int idBase, int quickPlayIdBase)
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

            int cardId = Interaction.Mix(idBase, i);
            var st = ui.Action(cardId, card, focusRadius: 22f);
            float hover = st.HoverT;
            var r = card.Offset(0f, -3f * hover);
            if (hover > 0.01f)
                ui.Shadow(r, 22f, tok.Card.Shadow.MultiplyAlpha(0.45f * hover));
            ui.Box(r, Outline(
                Color.Lerp(tok.Card.Background, tok.Nav.HoverBackground, hover),
                Color.Lerp(tok.Card.Border, SpicaKgTheme.LineStrong, hover * 0.7f), 22f));

            var coverRect = r.Inset(12f, 12f, 0f, 0f).Take(cover, cover);
            DrawCover(ref ui, view, state, coverRect, p, CoverRole.Card, SpicaKgTheme.Radius.Md);
            if (p.Plays > 0)
            {
                string plays = $"{SpicaKgView.FormatCount(p.Plays)} 播放";
                float pw = ui.MeasureText(plays, SpicaKgTheme.ScaleFor(11f), 0f, bold: true) + 14f;
                var pill = new Rect(coverRect.X + 8f, coverRect.Bottom - 28f, pw, 20f);
                ui.Box(pill, Fill(Color.Black.WithAlpha(0.55f), 10f));
                ui.Text(plays, pill, Txt(Color.White, 11f, bold: true, alignX: 0.5f));
            }

            float titleY = 12f + cover + 8f;
            string title = p.Name.Replace('\n', ' ').Replace('\r', ' ');
            string owner = p.Owner.Replace('\n', ' ').Replace('\r', ' ');
            ui.TextFit(title, r.Inset(14f, titleY, 0f, 0f).Take(cover - 4f, 20f),
                Txt(tok.BodyStrong.Color, 13f, bold: true));
            string sub = p.Tags.Length > 0 ? $"{owner} · {p.Tags[0]}" : owner;
            ui.TextFit(sub, r.Inset(14f, titleY + 20f, 0f, 0f).Take(cover - 4f, 18f),
                Txt(tok.Table.SecondaryText, 12f));

            bool showQuickPlay = hover > 0.01f;
            bool quickPlay = false;
            if (showQuickPlay)
            {
                var fab = new Rect(coverRect.Right - 44f, coverRect.Bottom - 44f, 36f, 36f);
                using var fabPriority = ui.PriorityOver(cardId);
                var fabSt = ui.Action(Interaction.Mix(quickPlayIdBase, i), fab, focusRadius: 18f);
                float alpha = MathF.Max(hover, fabSt.HoverT);
                float scale = 0.9f + 0.1f * alpha - 0.05f * fabSt.PressT + 0.06f * fabSt.HoverT;
                using (ui.PushTransform(fab, scale))
                {
                    ui.Box(fab, Fill(SpicaKgTheme.Accent.WithAlpha(alpha), 18f));
                    ui.Icon(IconId.Play, fab.Center(15f, 15f), Color.White.WithAlpha(alpha));
                }
                quickPlay = Pressed(fabSt);
            }
            if (quickPlay) view.Store.OpenPlaylist(p, play: true);
            else if (Pressed(st)) view.Store.OpenPlaylist(p);
        }
    }
}
