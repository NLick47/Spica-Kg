using Spica.Abstractions;
using SpicaKg.App;
using SpicaKg.Backend;

namespace SpicaKg.UI;



internal readonly struct ViewContext
{
    public AppStore Store { get; }
    public ViewAssets Assets { get; }

    public ViewContext(AppStore store, ViewAssets assets)
    {
        Store = store;
        Assets = assets;
    }

    
    // 统一封面入口：按显示角色决定解码档位和下载档位，避免页面直接请求大图。
    // 列表/网格循环必须先确认区域可见（ui.IsVisible），屏幕外不要触发取图与请求。
    public AtlasRect? Cover(string cover, CoverRole role)
    {
        if (cover.Length == 0) return null;
        var rect = Assets.ResolveCover(cover, role, out bool pathKnown);
        if (rect is null && !pathKnown)
        {
            Store.RequestCover(cover, role switch
            {
                CoverRole.Avatar => CoverSlot.Avatar,
                CoverRole.Thumb => CoverSlot.Small,
                _ => CoverSlot.Large,
            });
        }
        return rect;
    }

    
    public string PlaylistCoverSource(PlayerState state, Playlist playlist, bool includeOpen = false)
    {
        if (playlist.Covers.Length > 0) return playlist.Covers[0];
        for (int i = 0; i < playlist.SongIds.Length; i++)
        {
            int at = state.IndexOf(playlist.SongIds[i]);
            if (at >= 0 && state[at].Cover.Length > 0) return state[at].Cover;
        }
        if (includeOpen && state.OpenPlaylist?.Id == playlist.Id)
        {
            var tracks = state.PlaylistSongs.Tracks;
            for (int i = 0; i < tracks.Length; i++)
                if (state[tracks[i]].Cover.Length > 0) return state[tracks[i]].Cover;
        }
        
        Store.RequestPlaylistCover(playlist);
        return "";
    }
}
