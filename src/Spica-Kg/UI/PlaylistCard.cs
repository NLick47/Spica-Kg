using System;
using System.Collections.Generic;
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

    internal readonly record struct CardStyle(
        float CoverInset,
        float CoverSize,
        float TextInset,
        float TitleGap,
        bool ShowPlays,
        bool ShowTags,
        bool ShowSongCount,
        bool ShowQuickPlay,
        float HoverLift = -3f);

    private static readonly Dictionary<long, string> PlayLabels = new();

    private static string PlayLabel(long plays)
    {
        if (PlayLabels.TryGetValue(plays, out string? label)) return label;
        label = $"{SpicaKgView.FormatCount(plays)} 播放";
        if (PlayLabels.Count < 64) PlayLabels[plays] = label;
        return label;
    }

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
        var accent = ui.Theme.ResolvedTokens.Accent;
        int seed = WidgetId.Hash(playlist.Id.Length > 0 ? playlist.Id : playlist.Name) & int.MaxValue;
        (Color from, Color to) = (seed % 4) switch
        {
            1 => (accent.Alt, accent.Cool),
            2 => (accent.Gold, accent.Primary),
            3 => (accent.Cool, accent.Alt),
            _ => (accent.Primary, accent.GradientTo),
        };
        ui.Box(r, Grad(from, to, radius));
        float icon = MathF.Min(r.W, r.H) * 0.34f;
        ui.Icon(IconId.Music, r.Center(icon, icon), accent.OnPrimary.WithAlpha(0.82f));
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

    internal static void DrawCard(ref Ui ui, in ViewContext view, PlayerState state, Playlist p, in Rect card,
        int cardId, int quickPlayId, in CardStyle style)
    {
        var tok = ui.Theme.ResolvedTokens;
        var st = ui.Action(cardId, card, focusRadius: 22f);
        float hover = st.HoverT;
        var r = card.Offset(0f, style.HoverLift * hover);
        ui.Shadow(r, 22f, Color.Lerp(tok.Effect.CardShadow, tok.Effect.CardShadowHover, hover), 12f, 3f);
        ui.Box(r, Outline(Color.Lerp(tok.Card.Background, tok.Nav.HoverBackground, hover),
            Color.Lerp(tok.Card.Border, tok.Line.HairlineStrong, hover * 0.7f), 22f));

        var coverRect = new Rect(r.X + style.CoverInset, r.Y + style.CoverInset, style.CoverSize, style.CoverSize);
        DrawCover(ref ui, view, state, coverRect, p, CoverRole.Card, SpicaKgTheme.Radius.Md);

        if (style.ShowPlays && p.Plays > 0)
        {
            string plays = PlayLabel(p.Plays);
            float pw = ui.MeasureText(plays, SpicaKgTheme.ScaleFor(11f), 0f, bold: true) + 14f;
            var pill = new Rect(coverRect.X + 8f, coverRect.Bottom - 28f, pw, 20f);
            ui.Box(pill, Fill(Color.Black.WithAlpha(0.55f), 10f));
            ui.Text(plays, pill, Txt(Color.White, 11f, bold: true, alignX: 0.5f));
        }

        float titleY = coverRect.Bottom + style.TitleGap;
        float textW = MathF.Max(0f, r.W - style.TextInset - 10f);
        string title = Kit.SingleLine(p.Name);
        string owner = Kit.SingleLine(p.Owner);
        ui.TextFit(title, new Rect(r.X + style.TextInset, titleY, textW, 20f),
            Txt(tok.BodyStrong.Color, 13f, bold: true));
        var sub = new TextBuffer(ui.Context, owner.Length + 24);
        if (style.ShowTags && p.Tags.Length > 0)
        {
            sub.Append(owner);
            sub.Append(" · ");
            sub.Append(p.Tags[0]);
        }
        else if (style.ShowSongCount && p.SongIds.Length > 0)
        {
            sub.AppendFormatted(p.SongIds.Length);
            sub.Append(" 首 · ");
            sub.Append(owner);
        }
        else sub.Append(owner);
        ui.TextFit(sub.Text, new Rect(r.X + style.TextInset, titleY + 20f, textW, 18f),
            Txt(tok.Table.SecondaryText, 12f));

        bool quickPlay = false;
        if (style.ShowQuickPlay && hover > 0.01f)
        {
            var fab = new Rect(coverRect.Right - 44f, coverRect.Bottom - 44f, 36f, 36f);
            using var fabPriority = ui.PriorityOver(cardId);
            var fabSt = ui.Action(quickPlayId, fab, focusRadius: 18f);
            float alpha = MathF.Max(hover, fabSt.HoverT);
            float scale = 0.9f + 0.1f * alpha - 0.05f * fabSt.PressT + 0.06f * fabSt.HoverT;
            using (ui.PushTransform(fab, scale))
            {
                ui.Box(fab, Fill(tok.Accent.Primary.WithAlpha(alpha), 18f));
                ui.Icon(IconId.Play, fab.Center(15f, 15f), tok.Accent.OnPrimary.WithAlpha(alpha));
            }
            quickPlay = Pressed(fabSt);
        }
        if (quickPlay) view.Store.OpenPlaylist(p, play: true);
        else if (Pressed(st)) view.Store.OpenPlaylist(p);
    }

    internal static void DrawGrid(ref Ui ui, in ViewContext view, PlayerState state, Playlist[] lists, in Rect area,
        int idBase, int quickPlayIdBase, bool recommended = false)
    {
        int cols = GridColumns(area.W);
        var grid = new GridLayout(area, cols, GridGap, CardHeight(area.W));
        float cover = grid.CellWidth - 24f;
        var style = new CardStyle(12f, cover, 14f, 8f,
            ShowPlays: recommended, ShowTags: recommended, ShowSongCount: !recommended, ShowQuickPlay: true);
        for (int i = 0; i < lists.Length; i++)
        {
            var card = grid.Cell(i);
            if (!ui.IsVisible(card)) continue;
            DrawCard(ref ui, view, state, lists[i], card,
                Interaction.Mix(idBase, i), Interaction.Mix(quickPlayIdBase, i), style);
        }
    }
}
