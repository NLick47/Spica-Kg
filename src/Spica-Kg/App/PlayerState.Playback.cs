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

    

    
    public void SetPlaying(int track, bool recordHistory = true)
    {
        if ((uint)track >= (uint)_songs.Count) return;
        if (recordHistory && Playing >= 0 && Playing != track) PushPlayed(Playing);
        Playing = track;
        RemoveFromQueue(track);
        LyricBias = 0f;
    }

    
    public int PlayAll(ReadOnlySpan<int> tracks)
    {
        if (tracks.Length == 0 || (uint)tracks[0] >= (uint)_songs.Count) return -1;
        int first = tracks[0];
        SetPlaying(first);
        BeginContext(tracks, 0);
        return first;
    }

    
    public int PlayFrom(ReadOnlySpan<int> tracks, int index)
    {
        if (tracks.Length == 0 || (uint)index >= (uint)tracks.Length) return -1;
        int track = tracks[index];
        if ((uint)track >= (uint)_songs.Count) return -1;
        SetPlaying(track);
        BeginContext(tracks, index);
        return track;
    }

    // 保存本次播放的上下文快照：列表页排序/过滤、搜索结果替换或打开别的歌单都不应影响正在播放的上下文。
    // 随机模式下当前歌固定排在新一轮首位，其余歌曲洗牌后顺序写入上下文和待播队列。
    private void BeginContext(ReadOnlySpan<int> tracks, int currentIndex)
    {
        _contextOriginal = tracks.ToArray();
        _context = Mode == PlayMode.Shuffle
            ? BuildShuffledOrder(_contextOriginal, tracks[currentIndex])
            : (int[])_contextOriginal.Clone();
        RefillQueueFromContext();
    }

    private void RefillQueueFromContext()
    {
        QueueCount = 0;
        int at = IndexIn(_context, Playing);
        if (at < 0) return;
        if (Mode == PlayMode.Sequential)
        {
            // 顺序播放不预排回绕到列表开头的歌曲，播到最后一首后停住
            for (int i = at + 1; i < _context.Length && QueueCount < Queue.Length; i++)
                Queue[QueueCount++] = _context[i];
            return;
        }
        for (int step = 1; step < _context.Length && QueueCount < Queue.Length; step++)
            Queue[QueueCount++] = _context[(at + step) % _context.Length];
    }

    private static int[] BuildShuffledOrder(ReadOnlySpan<int> tracks, int current)
    {
        int others = 0;
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] != current) others++;
        var order = new int[others + 1];
        order[0] = current;
        int at = 1;
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] != current) order[at++] = tracks[i];
        // 当前歌固定在首位，其余歌曲做 Fisher-Yates 洗牌
        for (int i = order.Length - 1; i > 1; i--)
        {
            int j = Random.Shared.Next(1, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
    }

    
    public void PlayNext(int track)
    {
        if ((uint)track >= (uint)_songs.Count || track == Playing) return;
        RemoveFromQueue(track);
        RemoveFromContext(track);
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

        var context = _context;
        if (context.Length == 0) return -1;
        int at = IndexIn(context, Playing);
        if (at >= 0)
        {
            if (at + 1 < context.Length) return context[at + 1];
            if (Mode == PlayMode.Sequential) return -1;
            if (Mode == PlayMode.Shuffle)
            {
                // 一轮随机播完：以当前歌为界重新洗牌下一轮
                _context = BuildShuffledOrder(_contextOriginal, Playing);
                RefillQueueFromContext();
                if (QueueCount > 0)
                {
                    int song = Queue[0];
                    for (int i = 1; i < QueueCount; i++) Queue[i - 1] = Queue[i];
                    QueueCount--;
                    return song;
                }
                return Playing;
            }
            return context[0];
        }
        // 当前歌来自手动插队且不在上下文里：不跨到全局曲库顺序
        return Mode == PlayMode.Sequential ? -1 : context[0];
    }

    
    public int TakePrev()
    {
        if (_songs.Count == 0 || Playing < 0) return -1;
        if (_playedCount > 0) return _played[--_playedCount];

        var context = _context;
        if (context.Length == 0) return -1;
        int at = IndexIn(context, Playing);
        if (at < 0) return Mode == PlayMode.Sequential ? -1 : context[^1];
        if (at == 0) return Mode == PlayMode.Sequential ? -1 : context[^1];
        return context[at - 1];
    }

    public void CycleMode() => SetMode(Mode switch
    {
        PlayMode.Loop => PlayMode.Single,
        PlayMode.Single => PlayMode.Shuffle,
        PlayMode.Shuffle => PlayMode.Sequential,
        _ => PlayMode.Loop,
    });

    public void SetMode(PlayMode mode)
    {
        if (Mode == mode) return;
        bool shuffleChanged = (Mode == PlayMode.Shuffle) != (mode == PlayMode.Shuffle);
        Mode = mode;
        if (!shuffleChanged || Playing < 0 || _contextOriginal.Length == 0
            || IndexIn(_contextOriginal, Playing) < 0) return;
        _context = Mode == PlayMode.Shuffle
            ? BuildShuffledOrder(_contextOriginal, Playing)
            : (int[])_contextOriginal.Clone();
        RefillQueueFromContext();
    }

    

    public bool RemoveQueueAt(int index)
    {
        if ((uint)index >= (uint)QueueCount) return false;
        int track = Queue[index];
        RemoveQueueEntryAt(index);
        RemoveFromContext(track);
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
        RemoveQueueEntryAt(index);
        return track;
    }

    private void RemoveQueueEntryAt(int index)
    {
        for (int i = index + 1; i < QueueCount; i++) Queue[i - 1] = Queue[i];
        QueueCount--;
    }

    private void RemoveFromContext(int track)
    {
        _context = RemoveTrack(_context, track);
        _contextOriginal = RemoveTrack(_contextOriginal, track);
    }

    private static int[] RemoveTrack(int[] tracks, int track)
    {
        int matches = 0;
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] == track) matches++;
        if (matches == 0) return tracks;
        var next = new int[tracks.Length - matches];
        int at = 0;
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] != track) next[at++] = tracks[i];
        return next;
    }

    public void ClearQueue() => QueueCount = 0;

    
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
