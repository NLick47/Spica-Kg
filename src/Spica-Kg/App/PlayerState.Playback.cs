using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public sealed partial class PlayerState
{
    

    // 只保存当前播放曲目的歌词：切歌后旧歌词自然被替换，不随播放历史无限累积
    public bool HasLyrics(int song)
        => (uint)song < (uint)_songs.Count && _lyricsLines is { Length: > 0 }
           && string.Equals(_lyricsSongId, _songs[song].Id, StringComparison.Ordinal);

    public void SetLyrics(int song, LyricLine[] lines)
    {
        if ((uint)song >= (uint)_songs.Count || lines is null || song != Playing) return;
        _lyricsSongId = _songs[song].Id;
        _lyricsLines = lines;
    }

    public LyricLine[] LyricsOf(int song)
    {
        if ((uint)song < (uint)_songs.Count && _lyricsLines is { Length: > 0 }
            && string.Equals(_lyricsSongId, _songs[song].Id, StringComparison.Ordinal))
            return _lyricsLines;
        
        if (_fallback is null || _fallbackSong != song)
        {
            _fallback = FallbackLyrics(_songs[song]);
            _fallbackSong = song;
        }
        return _fallback;
    }

    private LyricLine[]? _fallback;
    private int _fallbackSong = -1;

    private static LyricLine[] FallbackLyrics(Song song)
    {
        var lines = new LyricLine[3];
        lines[0] = new LyricLine(0, song.Title);
        lines[1] = new LyricLine(10, "（暂无歌词）");
        lines[2] = new LyricLine(10.01, "♪");
        return lines;
    }

    public int LyricIndex()
    {
        if (Playing < 0) return 0;
        var lines = LyricsOf(Playing);
        if (lines.Length == 0) return 0;
        // 歌词行按时间升序排列：二分找最后一条已开始的歌词，主界面和桌面歌词每帧都要调用
        double pos = Position;
        int lo = 0, hi = lines.Length - 1, k = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (lines[mid].Time <= pos)
            {
                k = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return k;
    }

    
    public float LyricCursor(int index)
    {
        var lines = LyricsOf(Playing);
        var line = lines[index];
        double pos = Position;
        if (line.Words is { Length: > 0 } words)
        {
            float cursor = 0f;
            for (int i = 0; i < words.Length; i++)
            {
                ref readonly var word = ref words[i];
                if (pos <= word.Start) break;
                double end = word.Start + word.Duration;
                if (pos < end) return word.Index + word.Length * (float)((pos - word.Start) / word.Duration);
                cursor = word.Index + word.Length;
            }
            return cursor;
        }

        double start = line.Time;
        double stop = index + 1 < lines.Length ? lines[index + 1].Time : Current.Duration;
        if (stop <= start) return line.Text.Length;
        return (float)Math.Clamp((pos - start) / (stop - start), 0.0, 1.0) * line.Text.Length;
    }

    

    
    public void SetPlaying(int track)
    {
        if ((uint)track >= (uint)_songs.Count) return;
        if (Playing >= 0 && Playing != track) PushPlayed(Playing);
        Playing = track;
        RemoveFromQueue(track);
        LyricBias = 0f;
    }

    
    public int PlayAll(ReadOnlySpan<int> tracks)
    {
        if (tracks.Length == 0) return -1;
        SetPlaying(tracks[0]);
        QueueCount = 0;
        for (int i = 1; i < tracks.Length && QueueCount < Queue.Length; i++)
            Queue[QueueCount++] = tracks[i];
        return tracks[0];
    }

    
    public int PlayFrom(ReadOnlySpan<int> tracks, int index)
    {
        if (tracks.Length == 0 || (uint)index >= (uint)tracks.Length) return -1;
        SetPlaying(tracks[index]);
        QueueCount = 0;
        for (int i = 0; i < tracks.Length && QueueCount < Queue.Length; i++)
            if (i != index) Queue[QueueCount++] = tracks[i];
        return tracks[index];
    }

    
    public void PlayNext(int track)
    {
        if ((uint)track >= (uint)_songs.Count) return;
        RemoveFromQueue(track);
        int n = Math.Min(QueueCount, Queue.Length - 1);
        for (int i = n; i > 0; i--) Queue[i] = Queue[i - 1];
        Queue[0] = track;
        QueueCount = n + 1;
    }

    
    public bool Enqueue(int track)
    {
        if ((uint)track >= (uint)_songs.Count || track == Playing || QueueCount >= Queue.Length) return false;
        if (Array.IndexOf(Queue, track, 0, QueueCount) >= 0) return false;
        Queue[QueueCount++] = track;
        return true;
    }

    
    
    public int TakeNext(bool manual = false)
    {
        if (_songs.Count == 0 || Playing < 0) return -1;
        if (Mode == PlayMode.Single && !manual) return Playing;
        if (QueueCount > 0)
        {
            int song = Queue[0];
            for (int i = 1; i < QueueCount; i++) Queue[i - 1] = Queue[i];
            QueueCount--;
            return song;
        }

        var context = ContextOf(Playing);
        int at = IndexIn(context, Playing);
        if (at < 0)
        {
            if (Mode != PlayMode.Sequential) return (Playing + 1) % _songs.Count;
            return Playing + 1 < _songs.Count ? Playing + 1 : -1;
        }
        if (Mode == PlayMode.Shuffle && context.Length > 1)
        {
            int pick;
            do
            {
                pick = context[Random.Shared.Next(context.Length)];
            } while (pick == Playing);
            return pick;
        }
        if (at + 1 < context.Length) return context[at + 1];
        return Mode == PlayMode.Sequential ? -1 : context[0];
    }

    
    public int TakePrev()
    {
        if (_songs.Count == 0 || Playing < 0) return -1;
        if (_playedCount > 0) return _played[--_playedCount];

        var context = ContextOf(Playing);
        int at = IndexIn(context, Playing);
        if (at < 0) return (Playing - 1 + _songs.Count) % _songs.Count;
        if (Mode == PlayMode.Sequential && at == 0) return -1;
        return context[(at - 1 + context.Length) % context.Length];
    }

    public void CycleMode() => Mode = Mode switch
    {
        PlayMode.Loop => PlayMode.Single,
        PlayMode.Single => PlayMode.Shuffle,
        PlayMode.Shuffle => PlayMode.Sequential,
        _ => PlayMode.Loop,
    };

    

    public bool RemoveQueueAt(int index)
    {
        if ((uint)index >= (uint)QueueCount) return false;
        for (int i = index + 1; i < QueueCount; i++) Queue[i - 1] = Queue[i];
        QueueCount--;
        return true;
    }

    public bool MoveQueue(int from, int to)
    {
        if ((uint)from >= (uint)QueueCount || (uint)to >= (uint)QueueCount || from == to) return false;
        int track = Queue[from];
        if (from < to) for (int i = from; i < to; i++) Queue[i] = Queue[i + 1];
        else for (int i = from; i > to; i--) Queue[i] = Queue[i - 1];
        Queue[to] = track;
        return true;
    }

    public int TakeQueueAt(int index)
    {
        if ((uint)index >= (uint)QueueCount) return -1;
        int track = Queue[index];
        RemoveQueueAt(index);
        return track;
    }

    public void ClearQueue() => QueueCount = 0;

    
    private ReadOnlySpan<int> ContextOf(int track)
    {
        if (FmSongs.IndexOf(track) >= 0) return FmSongs.Tracks;
        if (ArtistSongs.IndexOf(track) >= 0) return ArtistSongs.Tracks;
        if (AlbumSongs.IndexOf(track) >= 0) return AlbumSongs.Tracks;
        if (PlaylistFilter.Trim().Length > 0 && PlaylistView.IndexOf(track) >= 0) return PlaylistView.Tracks;
        if (PlaylistSongs.IndexOf(track) >= 0) return PlaylistSongs.Tracks;
        if (SearchResults.IndexOf(track) >= 0) return SearchResults.Tracks;
        if (Array.IndexOf(_daily, track) >= 0) return _daily;
        if (History.IndexOf(track) >= 0) return History.Tracks;
        return default;
    }

    private static int IndexIn(ReadOnlySpan<int> tracks, int track)
    {
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] == track) return i;
        return -1;
    }

    private void PushPlayed(int track)
    {
        if (_playedCount == _played.Length) Array.Copy(_played, 1, _played, 0, _played.Length - 1);
        else _playedCount++;
        _played[_playedCount - 1] = track;
    }

    private void RemoveFromQueue(int song)
    {
        int w = 0;
        for (int i = 0; i < QueueCount; i++)
            if (Queue[i] != song) Queue[w++] = Queue[i];
        QueueCount = w;
    }

}
