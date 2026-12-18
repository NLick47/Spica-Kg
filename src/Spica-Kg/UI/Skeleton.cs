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
        // 亮色背景下白色卡片混 Surface3 的对比太低，改用带透明度的深色叠层。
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
        Block(ref ui, col.Right - 58f, y + 5f, 52f, 14f, 5f, soft);
        y += 44f;

        const float HeroH = 292f;
        Block(ref ui, col.X, y, col.W, HeroH, 20f, block);
        Block(ref ui, col.X + 20f, y + (HeroH - 168f) * 0.5f, 168f, 168f, 16f, soft);
        Block(ref ui, col.X + 208f, y + 20f, MathF.Min(150f, col.W - 360f), 24f, 8f, soft);
        Block(ref ui, col.Right - 116f, y + 18f, 96f, 30f, 15f, soft);
        for (int i = 0; i < 4; i++)
        {
            float ry = y + 74f + i * 42f;
            Block(ref ui, col.X + 212f, ry + 14f, 20f, 9f, 4f, soft);
            Block(ref ui, col.X + 242f, ry + 13f, 120f + ((i * 23) % 84), 12f, 6f, soft);
            Block(ref ui, col.Right - 150f, ry + 14f, 90f, 9f, 4f, soft);
            Block(ref ui, col.Right - 50f, ry + 14f, 28f, 9f, 4f, soft);
        }
        y += HeroH + 22f;

        
        Block(ref ui, col.X, y, 72f, 14f, 5f, block);
        Block(ref ui, col.Right - 134f, y - 3f, 40f, 20f, 5f, soft);
        Block(ref ui, col.Right - 88f, y - 8f, 30f, 30f, 15f, soft);
        Block(ref ui, col.Right - 52f, y - 8f, 30f, 30f, 15f, soft);
        y += 28f;
        const float CardW = 160f, Gap = 14f;
        int cards = Math.Clamp((int)((col.W + Gap) / (CardW + Gap)), 1, 6);
        for (int i = 0; i < cards; i++)
        {
            float x = col.X + i * (CardW + Gap);
            Block(ref ui, x, y, CardW, CardW, 16f, block);
            Block(ref ui, x + 2f, y + CardW + 10f, CardW * (0.62f + ((i * 7) % 22) * 0.01f), 11f, 5f, block);
            Block(ref ui, x + 2f, y + CardW + 27f, CardW * 0.42f, 9f, 4.5f, soft);
        }
        y += CardW + 46f + 22f;

        
        if (y + 40f > col.Bottom) return;
        Block(ref ui, col.X, y, 72f, 14f, 5f, block);
        y += 24f;
        int cols = col.W >= 760f ? 3 : 2;
        float cellW = (col.W - (cols - 1) * 14f) / cols;
        for (int i = 0; i < 3; i++)
        {
            int c = i % cols, r = i / cols;
            float x = col.X + c * (cellW + 14f), cy = y + r * (184f + 14f);
            if (cy + 184f > col.Bottom) continue;
            Block(ref ui, x, cy, cellW, 184f, 18f, soft);
            Block(ref ui, x + 14f, cy + 14f, 78f, 78f, 14f, block);
            Block(ref ui, x + 104f, cy + 14f, MathF.Min(84f, cellW - 116f), 18f, 6f, block);
            for (int k = 0; k < 3; k++)
            {
                Block(ref ui, x + 104f, cy + 44f + k * 32f, MathF.Min(110f, cellW - 120f), 10f, 5f, soft);
                Block(ref ui, x + 104f, cy + 57f + k * 32f, MathF.Min(72f, cellW - 130f), 8f, 4f, soft);
            }
        }
        y += (3 + cols - 1) / cols * (184f + 14f) + 8f;

        
        if (y + 40f > col.Bottom) return;
        Block(ref ui, col.X, y, 72f, 14f, 5f, block);
        y += 24f;
        float rankW = (col.W - (cols - 1) * 12f) / cols;
        for (int i = 0; i < 3 && y + 96f <= col.Bottom; i++)
        {
            int c = i % cols, r = i / cols;
            float x = col.X + c * (rankW + 12f), cy = y + r * 108f;
            Block(ref ui, x, cy, rankW, 96f, 16f, soft);
            Block(ref ui, x + 12f, cy + 12f, 72f, 72f, 12f, block);
            Block(ref ui, x + 96f, cy + 16f, MathF.Min(96f, rankW - 108f), 12f, 6f, block);
            for (int k = 0; k < 3; k++)
                Block(ref ui, x + 96f, cy + 42f + k * 15f, MathF.Min(120f, rankW - 112f), 8f, 4f, soft);
        }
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
}
