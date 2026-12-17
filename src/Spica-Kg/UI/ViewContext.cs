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

    
    public AtlasRect? AvatarCover(string avatar)
    {
        if (avatar.Length == 0) return null;
        var rect = Assets.Avatar(avatar);
        if (rect is null) Store.RequestCover(avatar, CoverSlot.Avatar);
        return rect;
    }

    public AtlasRect? SmallCover(string cover)
    {
        if (cover.Length == 0) return null;
        var rect = Assets.CoverSm(cover);
        if (rect is null) Store.RequestCover(cover, CoverSlot.Small);
        return rect;
    }

    public AtlasRect? LargeCover(string cover)
    {
        if (cover.Length == 0) return null;
        var rect = Assets.CoverLg(cover);
        if (rect is null) Store.RequestCover(cover, CoverSlot.Large);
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
