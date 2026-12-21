using System;
using Spica.Abstractions;
using Spica.Runtime;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;


internal static class Skeleton
{
    internal static void Draw(ref Ui ui, PlayerState state, in Rect content)
    {
        var tok = ui.Theme.ResolvedTokens;
        bool animating = ui.Context.AnimationsEnabled;
        float pulse = animating ? 0.55f + 0.45f * MathF.Sin((float)(ui.Context.Now * 2.4)) : 0.75f;
        Color block = SpicaKgTheme.IsLight
            ? new Color(20, 28, 46, (byte)MathF.Round(27f + 20f * (1f - pulse)))
            : Color.Lerp(tok.Card.Background, SpicaKgTheme.Surface3, 0.35f + 0.45f * pulse);
        
        if (animating) ui.Context.RequestWakeAt(ui.Context.Now + 1.0 / 60.0);
        var col = content.Inset(24f, 18f, 24f, 12f);
        switch (state.Page)
        {
            case Page.Discover:
                DrawDiscover(ref ui, col, block);
                break;
            case Page.RecommendedPlaylists:
                DrawRecommendedGrid(ref ui, col, block);
                break;
            case Page.Playlists:
                DrawPlaylistGrid(ref ui, col, block);
                break;
            case Page.History:
                DrawSongList(ref ui, col, block, history: true);
                break;
            default:
                DrawSongList(ref ui, col, block, history: false);
                break;
        }
    }
    

    private static Color Soft(in Color block)
        => block.MultiplyAlpha(SpicaKgTheme.IsLight ? 0.72f : 0.65f);

    private static void Block(ref Ui ui, float x, float y, float w, float h, float radius, in Color color)
    {
        if (w > 0f && h > 0f) ui.Box(new Rect(x, y, w, h), Fill(color, radius));
    }

    
    private static void DrawSongList(ref Ui ui, in Rect col, in Color block, bool history)
    {
        Color soft = Soft(block);
        Block(ref ui, col.X, col.Y + 2f, 118f, 22f, 7f, block);
        Block(ref ui, col.X, col.Y + 32f, 76f, 11f, 5f, soft);
        if (col.W > 280f)
            Block(ref ui, col.Right - 98f, col.Y + 8f, 98f, 32f, 16f, soft);
        float y = col.Y + 70f;
        if (history)
        {
            for (int i = 0; i < 4; i++)
                Block(ref ui, col.X + i * 66f, y, 58f, 24f, 12f, i == 0 ? block : soft);
            y += 38f;
        }
        Block(ref ui, col.X + 22f, y + 6f, 40f, 9f, 4f, soft);
        if (col.W >= 620f)
            Block(ref ui, col.X + col.W * 0.56f, y + 6f, 36f, 9f, 4f, soft);
        Block(ref ui, col.Right - 58f, y + 6f, 28f, 9f, 4f, soft);
        y += 28f;
        float titleW = Math.Clamp(col.W * 0.30f, 100f, 250f);
        float albumW = Math.Clamp(col.W * 0.22f, 80f, 180f);
        for (int i = 0; i < 12 && y + 58f <= col.Bottom; i++)
        {
            float t = 0.62f + ((i * 29) % 36) * 0.01f;
            Block(ref ui, col.X + 22f, y + 9f, 40f, 40f, 10f, block);
            Block(ref ui, col.X + 88f, y + 14f, titleW * t, 12f, 6f, block);
            Block(ref ui, col.X + 88f, y + 34f, 64f + ((i * 17) % 44), 9f, 4.5f, soft);
            if (col.W >= 620f)
                Block(ref ui, col.X + col.W * 0.56f, y + 23f, albumW * t, 10f, 5f, soft);
            Block(ref ui, col.Right - 58f, y + 23f, 26f, 10f, 5f, soft);
            y += 58f;
        }
    }

    
    private static void DrawDiscover(ref Ui ui, in Rect col, in Color block)
    {
        Color soft = Soft(block);
        float y = col.Y + 2f;
        Block(ref ui, col.X, y, 118f, 24f, 8f, block);
        Block(ref ui, col.Right - 76f, y + 2f, 76f, 22f, 11f, soft);
        y += 44f;

        const float TopH = 320f;
        const float TopGap = 16f;
        float rightW = Math.Clamp(col.W * 0.35f, 300f, 360f);
        bool stacked = col.W < rightW + 380f + TopGap;
        if (stacked)
        {
            DrawDiscoverHeroSkeleton(ref ui, new Rect(col.X, y, col.W, TopH), block, soft);
            y += TopH + TopGap;
            DrawDiscoverBlindSkeleton(ref ui, new Rect(col.X, y, col.W, TopH), block, soft, twoCols: true);
            y += TopH;
        }
        else
        {
            float heroW = col.W - rightW - TopGap;
            DrawDiscoverHeroSkeleton(ref ui, new Rect(col.X, y, heroW, TopH), block, soft);
            DrawDiscoverBlindSkeleton(ref ui, new Rect(col.X + heroW + TopGap, y, rightW, TopH), block, soft, twoCols: false);
            y += TopH;
        }

        y += 26f;
        Block(ref ui, col.X, y, 76f, 18f, 6f, block);
        float tabX = col.X + 94f;
        for (int i = 0; i < 4 && tabX + 56f < col.Right - 90f; i++)
        {
            float tw = i == 3 ? 86f : 54f;
            Block(ref ui, tabX, y - 3f, tw, 24f, 12f, i == 0 ? block : soft);
            tabX += tw + 6f;
        }
        y += 34f;
        bool wide = ui.Context.SizeClass == SizeClass.Wide;
        int newCols = wide ? 3 : 2;
        float colGap = 8f;
        float rowW = (col.W - colGap * (newCols - 1)) / newCols;
        for (int i = 0; i < 6; i++)
        {
            int c = i % newCols, r = i / newCols;
            float x = col.X + c * (rowW + colGap);
            float ry = y + r * 56f;
            if (ry + 54f > col.Bottom + 8f) continue;
            Block(ref ui, x, ry, rowW, 54f, 12f, soft);
            Block(ref ui, x + 8f, ry + 8f, 38f, 38f, 9f, block);
            Block(ref ui, x + 56f, ry + 12f, rowW * 0.56f, 12f, 6f, block);
            Block(ref ui, x + 56f, ry + 30f, rowW * 0.72f, 9f, 4.5f, soft);
        }
        y += 3 * 56f + 20f;

        int shelfCols = SpicaKgView.DiscoverShelfColumns(ui.Context.SizeClass);
        float cardW = (col.W - 16f * (shelfCols - 1)) / shelfCols;
        float shelfH = cardW + 44f;
        for (int section = 0; section < 2; section++)
        {
            if (y + shelfH + 40f > col.Bottom + 24f) return;
            Block(ref ui, col.X, y, section == 0 ? 76f : 92f, 18f, 6f, block);
            if (section == 0)
            {
                Block(ref ui, col.Right - 62f, y - 4f, 26f, 26f, 13f, soft);
                Block(ref ui, col.Right - 32f, y - 4f, 26f, 26f, 13f, soft);
            }
            y += 32f;
            for (int i = 0; i < shelfCols; i++)
            {
                float x = col.X + i * (cardW + 16f);
                Block(ref ui, x, y, cardW, cardW, 12f, block);
                Block(ref ui, x + 1f, y + cardW + 9f, cardW * 0.62f, 12f, 6f, block);
                Block(ref ui, x + 1f, y + cardW + 28f, cardW * 0.44f, 9f, 4.5f, soft);
            }
            y += shelfH + 26f;
        }

        if (y + 40f > col.Bottom) return;
        Block(ref ui, col.X, y, 76f, 18f, 6f, block);
        y += 34f;
        int rankCols = wide ? 3 : 2;
        float rankW = (col.W - 12f * (rankCols - 1)) / rankCols;
        for (int i = 0; i < 3; i++)
        {
            int c = i % rankCols, r = i / rankCols;
            float x = col.X + c * (rankW + 12f);
            float cy = y + r * (116f + 12f);
            if (cy + 116f > col.Bottom + 16f) continue;
            Block(ref ui, x + 12f, cy + 12f, 92f, 92f, 12f, block);
            Block(ref ui, x + 118f, cy + 16f, MathF.Min(96f, rankW - 150f), 13f, 6f, block);
            for (int k = 0; k < 3; k++)
                Block(ref ui, x + 118f, cy + 42f + k * 22f, MathF.Min(130f, rankW - 154f), 9f, 4.5f, soft);
        }
    }

    private static void DrawDiscoverHeroSkeleton(ref Ui ui, in Rect hero, in Color block, in Color soft)
    {
        Block(ref ui, hero.X, hero.Y, hero.W, hero.H, 22f, block);
        for (int i = 0; i < 4; i++)
            Block(ref ui, hero.X + 20f + i * 58f, hero.Y + 16f, i == 0 ? 72f : 52f, 24f, 12f, soft);
        Block(ref ui, hero.X + 20f, hero.Y + 56f, MathF.Min(160f, hero.W - 180f), 20f, 8f, soft);
        Block(ref ui, hero.Right - 104f, hero.Y + 52f, 84f, 28f, 14f, soft);
        float cover = MathF.Min(hero.H - 96f, 180f);
        Block(ref ui, hero.X + 20f, hero.Y + 96f + (hero.H - 96f - 16f - cover) * 0.5f, cover, cover, 14f, soft);
        float tx = hero.X + 40f + cover;
        float tw = MathF.Max(0f, hero.Right - 28f - tx);
        for (int i = 0; i < 5; i++)
        {
            float ry = hero.Y + 96f + i * 40f;
            Block(ref ui, tx, ry + 6f, 28f, 28f, 7f, soft);
            Block(ref ui, tx + 36f, ry + 12f, tw * 0.48f, 11f, 5f, soft);
            Block(ref ui, tx + 36f, ry + 24f, tw * 0.34f, 8f, 4f, soft);
        }
    }

    private static void DrawDiscoverBlindSkeleton(ref Ui ui, in Rect panel, in Color block, in Color soft, bool twoCols)
    {
        Block(ref ui, panel.X, panel.Y, panel.W, panel.H, 22f, block);
        Block(ref ui, panel.X + 18f, panel.Y + 17f, 86f, 18f, 7f, soft);
        float tx = panel.X + 18f;
        for (int i = 0; i < 4; i++)
        {
            float tw = i == 0 ? 58f : 72f;
            if (tx + tw > panel.Right - 16f) break;
            Block(ref ui, tx, panel.Y + 48f, tw, 24f, 12f, i == 0 ? soft : block);
            tx += tw + 6f;
        }
        int cols = twoCols ? 2 : 1;
        float colW = (panel.W - 32f - (cols - 1) * 14f) / cols;
        for (int i = 0; i < 4; i++)
        {
            int c = i % cols, r = i / cols;
            float x = panel.X + 16f + c * (colW + 14f);
            float ry = panel.Y + 92f + r * 40f;
            Block(ref ui, x, ry + 5f, 28f, 28f, 7f, soft);
            Block(ref ui, x + 36f, ry + 9f, colW * 0.55f, 11f, 5f, soft);
            Block(ref ui, x + 36f, ry + 23f, colW * 0.38f, 8f, 4f, soft);
        }
        Block(ref ui, panel.X + 18f, panel.Bottom - 16f - 38f, panel.W - 36f, 1f, 0f, soft);
        Block(ref ui, panel.X + 18f, panel.Bottom - 16f - 30f, panel.W - 36f, 30f, 15f, soft);
    }

    private static void DrawRecommendedGrid(ref Ui ui, in Rect col, in Color block)
    {
        Color soft = Soft(block);
        float y = col.Y + 6f;
        Block(ref ui, col.X, y, 118f, 24f, 8f, block);
        Block(ref ui, col.X, y + 30f, 220f, 10f, 5f, soft);
        y += 62f;
        Block(ref ui, col.X, y, MathF.Min(280f, MathF.Max(120f, col.W * 0.36f)), 36f, 18f, soft);
        Block(ref ui, col.Right - 210f, y + 4f, 210f, 28f, 14f, soft);
        y += 48f;
        for (int i = 0; i < 5; i++)
        {
            float pw = i == 0 ? 52f : 62f;
            if (col.X + i * 72f + pw > col.Right) break;
            Block(ref ui, col.X + i * 72f, y, pw, 28f, 14f, i == 0 ? block : soft);
        }
        y += 44f;
        DrawCardGridSkeleton(ref ui, col, block, soft, y);
    }

    private static void DrawCardGridSkeleton(ref Ui ui, in Rect col, in Color block, in Color soft, float y)
    {
        int cols = PlaylistCard.GridColumns(col.W);
        float gap = PlaylistCard.GridGap;
        float cellW = (col.W - (cols - 1) * gap) / cols;
        float cover = cellW - 24f;
        float cardH = PlaylistCard.CardHeight(col.W);
        for (int r = 0; r < 2; r++)
        {
            float cardY = y + r * (cardH + gap);
            if (cardY + cardH > col.Bottom + 24f) break;
            for (int c = 0; c < cols; c++)
            {
                float x = col.X + c * (cellW + gap);
                Block(ref ui, x + 12f, cardY + 12f, cover, cover, 12f, block);
                Block(ref ui, x + 14f, cardY + 12f + cover + 8f, cover * 0.72f, 12f, 6f, block);
                Block(ref ui, x + 14f, cardY + 12f + cover + 28f, cover * 0.44f, 9f, 4.5f, soft);
            }
        }
    }

    private static void DrawPlaylistGrid(ref Ui ui, in Rect col, in Color block)
    {
        Color soft = Soft(block);
        float y = col.Y + 18f;
        Block(ref ui, col.X, y, 118f, 24f, 8f, block);
        y += 58f;
        DrawCardGridSkeleton(ref ui, col, block, soft, y);
    }
}
