using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public enum QueueOrigin : byte
{
    Context,
    ManualFront,
    ManualTail,
}

public readonly record struct QueueEntrySnapshot(int Track, QueueOrigin Origin);

public sealed record PlaybackSnapshot(
    Song[] Songs,
    int[] Source,
    int[] Cycle,
    QueueEntrySnapshot[] Upcoming,
    int[] Back,
    int[] Forward,
    int Playing,
    PlayMode Mode,
    float Position,
    bool RefillEnabled);

public sealed partial class PlayerState
{
    private readonly record struct QueueEntry(int Track, QueueOrigin Origin);

    private readonly List<QueueEntry> _queue = new();
    private readonly List<int> _back = new();
    private readonly List<int> _forward = new();
    private int[] _contextOriginal = [];
    private int[] _cycle = [];
    private bool _refillEnabled;
    private const int MaxNavigationHistory = 256;

    public int QueueCount => _queue.Count;

    public int QueueAt(int index) => _queue[index].Track;

    public QueueOrigin QueueOriginAt(int index) => _queue[index].Origin;

    public bool QueueCleared => !_refillEnabled && _contextOriginal.Length == 0;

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
        if (recordHistory && Playing >= 0 && Playing != track) PushBack(Playing);
        Playing = track;
        RemoveFromQueueTrack(track);
        LyricBias = 0f;
    }

    public int PlayAll(ReadOnlySpan<int> tracks)
    {
        if (tracks.Length == 0) return -1;
        return PlayFrom(tracks, 0);
    }

    public int PlayFrom(ReadOnlySpan<int> tracks, int index)
    {
        if (tracks.Length == 0 || (uint)index >= (uint)tracks.Length) return -1;
        int track = tracks[index];
        if ((uint)track >= (uint)_songs.Count) return -1;
        BeginContext(tracks, index);
        SetPlaying(track, recordHistory: false);
        return track;
    }

    private void BeginContext(ReadOnlySpan<int> tracks, int index)
    {
        _contextOriginal = tracks.ToArray();
        _queue.Clear();
        _back.Clear();
        _forward.Clear();
        _refillEnabled = true;

        int current = tracks[index];
        if (Mode == PlayMode.Shuffle)
        {
            _cycle = BuildShuffledOrder(_contextOriginal, current);
        }
        else if (Mode == PlayMode.Sequential)
        {
            _cycle = new int[_contextOriginal.Length - index];
            for (int i = 0; i < _cycle.Length; i++) _cycle[i] = _contextOriginal[index + i];
        }
        else
        {
            _cycle = Rotate(_contextOriginal, index);
        }

        for (int i = 1; i < _cycle.Length; i++)
            _queue.Add(new QueueEntry(_cycle[i], QueueOrigin.Context));
    }

    private static int[] Rotate(int[] source, int start)
    {
        if (source.Length == 0) return [];
        start = ((start % source.Length) + source.Length) % source.Length;
        var rotated = new int[source.Length];
        for (int i = 0; i < source.Length; i++) rotated[i] = source[(start + i) % source.Length];
        return rotated;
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
        _forward.Clear();
        RemoveTrackFromContext(track);
        RemoveFromQueueTrack(track);
        _queue.Insert(0, new QueueEntry(track, QueueOrigin.ManualFront));
    }

    public bool Enqueue(int track)
    {
        if ((uint)track >= (uint)_songs.Count || track == Playing) return false;
        if (IndexIn(_contextOriginal, track) >= 0) return false;
        for (int i = 0; i < _queue.Count; i++)
            if (_queue[i].Track == track) return false;
        _forward.Clear();
        _queue.Add(new QueueEntry(track, QueueOrigin.ManualTail));
        return true;
    }

    public int TakeNext(bool manual = false, bool useForward = true)
    {
        if (_songs.Count == 0 || Playing < 0) return -1;
        if (Mode == PlayMode.Single && !manual) return Playing;
        if (!useForward) _forward.Clear();

        if (useForward && _forward.Count > 0)
        {
            int forward = _forward[^1];
            _forward.RemoveAt(_forward.Count - 1);
            return forward;
        }

        if (_queue.Count > 0)
        {
            int song = _queue[0].Track;
            _queue.RemoveAt(0);
            return song;
        }

        if (!_refillEnabled || _contextOriginal.Length == 0) return -1;
        if (Mode == PlayMode.Sequential) return -1;

        if (Mode == PlayMode.Shuffle)
        {
            _cycle = BuildShuffledOrder(_contextOriginal, Playing);
            if (_cycle.Length <= 1) return _cycle.Length == 1 ? _cycle[0] : -1;
            for (int i = 1; i < _cycle.Length; i++)
                _queue.Add(new QueueEntry(_cycle[i], QueueOrigin.Context));
            int next = _queue[0].Track;
            _queue.RemoveAt(0);
            return next;
        }

        if (_cycle.Length == 0) return -1;
        if (_cycle.Length == 1) return _cycle[0];
        for (int i = 1; i < _cycle.Length; i++)
            _queue.Add(new QueueEntry(_cycle[i], QueueOrigin.Context));
        return _cycle[0];
    }

    public int TakePrev()
    {
        if (_songs.Count == 0 || Playing < 0) return -1;

        if (_back.Count > 0)
        {
            int previous = _back[^1];
            _back.RemoveAt(_back.Count - 1);
            if (IndexIn(_cycle, previous) >= 0)
            {
                // 回到上下文内的曲目时重建后续队列，避免与当前待播队列重复/遗漏
                if (Mode == PlayMode.Loop || Mode == PlayMode.Single)
                {
                    int pos = IndexIn(_cycle, previous);
                    if (pos > 0) _cycle = Rotate(_cycle, pos);
                }
                _forward.Clear();
                RebuildContextUpcoming(previous);
                return previous;
            }
            if (previous != Playing) PushForward(Playing);
            return previous;
        }

        if (_cycle.Length == 0 || _contextOriginal.Length == 0) return -1;

        int at = IndexIn(_cycle, Playing);
        int track;
        if (Mode == PlayMode.Sequential)
        {
            if (at <= 0) return -1;
            track = _cycle[at - 1];
        }
        else
        {
            if (at > 0) track = _cycle[at - 1];
            else track = _cycle[^1];
        }

        _forward.Clear();
        if (Mode == PlayMode.Loop || Mode == PlayMode.Single)
        {
            int pos = IndexIn(_cycle, track);
            if (pos > 0) _cycle = Rotate(_cycle, pos);
        }
        // 上下文内回退后由 RebuildContextUpcoming 接管后续顺序；
        // 非上下文曲目（手动队列等）才走 Forward 前进历史。
        RebuildContextUpcoming(track);
        return track;
    }

    private void RebuildContextUpcoming(int current)
    {
        var front = new List<QueueEntry>();
        var tail = new List<QueueEntry>();
        for (int i = 0; i < _queue.Count; i++)
        {
            var entry = _queue[i];
            if (entry.Origin == QueueOrigin.ManualFront) front.Add(entry);
            else if (entry.Origin == QueueOrigin.ManualTail) tail.Add(entry);
        }

        _queue.Clear();
        _queue.AddRange(front);

        int at = IndexIn(_cycle, current);
        if (at >= 0 && _cycle.Length > 0)
        {
            if (Mode == PlayMode.Loop || Mode == PlayMode.Single)
            {
                for (int i = at + 1; i < _cycle.Length; i++)
                    _queue.Add(new QueueEntry(_cycle[i], QueueOrigin.Context));
                for (int i = 0; i < at; i++)
                    _queue.Add(new QueueEntry(_cycle[i], QueueOrigin.Context));
            }
            else
            {
                // Sequential 与 Shuffle 当前轮不回绕；Shuffle 在队尾后再开新一轮
                for (int i = at + 1; i < _cycle.Length; i++)
                    _queue.Add(new QueueEntry(_cycle[i], QueueOrigin.Context));
            }
        }
        _queue.AddRange(tail);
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
        Mode = mode;
        _forward.Clear();
        if (!_refillEnabled || _contextOriginal.Length == 0) return;

        var front = new List<QueueEntry>();
        var tail = new List<QueueEntry>();
        for (int i = 0; i < _queue.Count; i++)
        {
            var entry = _queue[i];
            if (entry.Origin == QueueOrigin.ManualFront) front.Add(entry);
            else if (entry.Origin == QueueOrigin.ManualTail) tail.Add(entry);
        }

        int current = Playing;
        int sourceIndex = IndexIn(_contextOriginal, current);
        if (Mode == PlayMode.Shuffle)
        {
            _cycle = BuildShuffledOrder(_contextOriginal, current);
            RebuildQueueForMode(front, _cycle.AsSpan(1), tail);
            return;
        }
        if (Mode == PlayMode.Sequential)
        {
            if (sourceIndex >= 0)
            {
                _cycle = _contextOriginal[sourceIndex..];
                RebuildQueueForMode(front, _cycle.AsSpan(1), tail);
            }
            else
            {
                _cycle = [];
                RebuildQueueForMode(front, [], tail);
            }
            return;
        }

        if (sourceIndex >= 0)
        {
            _cycle = Rotate(_contextOriginal, sourceIndex);
            RebuildQueueForMode(front, _cycle.AsSpan(1), tail);
        }
        else
        {
            _cycle = (int[])_contextOriginal.Clone();
            RebuildQueueForMode(front, _cycle, tail);
        }
    }

    private void RebuildQueueForMode(List<QueueEntry> front, ReadOnlySpan<int> contextTracks, List<QueueEntry> tail)
    {
        _queue.Clear();
        _queue.AddRange(front);
        for (int i = 0; i < contextTracks.Length; i++)
            _queue.Add(new QueueEntry(contextTracks[i], QueueOrigin.Context));
        _queue.AddRange(tail);
    }

    public bool RemoveQueueAt(int index)
    {
        if ((uint)index >= (uint)_queue.Count) return false;
        var entry = _queue[index];
        _queue.RemoveAt(index);
        _forward.Clear();
        if (entry.Origin == QueueOrigin.Context) RemoveTrackFromContext(entry.Track);
        return true;
    }

    public bool MoveQueue(int from, int to)
    {
        if ((uint)from >= (uint)_queue.Count || (uint)to >= (uint)_queue.Count || from == to) return false;
        var entry = _queue[from];
        _queue.RemoveAt(from);
        _queue.Insert(to, entry);
        _forward.Clear();
        SyncCycleWithQueueOrder();
        return true;
    }

    // 移动队列时把上下文项的当前顺序同步回本轮 Cycle：
    // 保证本轮后续、上一曲/下一曲和下一轮循环都按用户调整后的顺序走。
    private void SyncCycleWithQueueOrder()
    {
        if (_cycle.Length == 0) return;
        var contextTracks = new List<int>(_cycle.Length);
        for (int i = 0; i < _queue.Count; i++)
            if (_queue[i].Origin == QueueOrigin.Context) contextTracks.Add(_queue[i].Track);

        int prefix = _cycle.Length - contextTracks.Count;
        if (prefix < 0) return;
        for (int i = 0; i < contextTracks.Count; i++)
        {
            if (IndexIn(_cycle.AsSpan(prefix), contextTracks[i]) < 0) return;
        }

        var next = new int[_cycle.Length];
        for (int i = 0; i < prefix; i++) next[i] = _cycle[i];
        for (int i = 0; i < contextTracks.Count; i++) next[prefix + i] = contextTracks[i];
        _cycle = next;
    }

    public int TakeQueueAt(int index)
    {
        if ((uint)index >= (uint)_queue.Count) return -1;
        for (int i = 0; i < index; i++)
        {
            if (_queue[i].Origin == QueueOrigin.Context) RemoveTrackFromContext(_queue[i].Track);
        }
        int track = _queue[index].Track;
        _queue.RemoveRange(0, index + 1);
        _forward.Clear();
        return track;
    }

    public void ClearQueue()
    {
        _queue.Clear();
        _contextOriginal = [];
        _cycle = [];
        _refillEnabled = false;
        _forward.Clear();
    }

    private void RemoveFromQueueTrack(int track)
    {
        for (int i = _queue.Count - 1; i >= 0; i--)
            if (_queue[i].Track == track) _queue.RemoveAt(i);
    }

    private void RemoveTrackFromContext(int track)
    {
        _contextOriginal = RemoveTrack(_contextOriginal, track);
        _cycle = RemoveTrack(_cycle, track);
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

    private void PushBack(int track)
    {
        if (_back.Count == MaxNavigationHistory) _back.RemoveAt(0);
        _back.Add(track);
    }

    private void PushForward(int track)
    {
        if (_forward.Count == MaxNavigationHistory) _forward.RemoveAt(0);
        _forward.Add(track);
    }

    private static int IndexIn(ReadOnlySpan<int> tracks, int track)
    {
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] == track) return i;
        return -1;
    }

    public PlaybackSnapshot? ExportPlaybackSnapshot(float position)
    {
        if (Playing < 0 || (uint)Playing >= (uint)_songs.Count) return null;

        var pool = new List<Song>();
        var map = new Dictionary<int, int>();
        int Map(int track)
        {
            if ((uint)track >= (uint)_songs.Count) return -1;
            if (map.TryGetValue(track, out int existing)) return existing;
            int slot = pool.Count;
            pool.Add(_songs[track]);
            map[track] = slot;
            return slot;
        }

        int playingSlot = Map(Playing);
        int[] MapArray(ReadOnlySpan<int> tracks)
        {
            var list = new List<int>(tracks.Length);
            for (int i = 0; i < tracks.Length; i++)
            {
                int slot = Map(tracks[i]);
                if (slot >= 0) list.Add(slot);
            }
            return list.ToArray();
        }

        var upcoming = new QueueEntrySnapshot[_queue.Count];
        for (int i = 0; i < upcoming.Length; i++)
        {
            int slot = Map(_queue[i].Track);
            upcoming[i] = new QueueEntrySnapshot(slot, _queue[i].Origin);
        }

        int[] sourceSlots = MapArray(_contextOriginal);
        int[] cycleSlots = MapArray(_cycle);
        int[] backSlots = MapArray(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_back));
        int[] forwardSlots = MapArray(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_forward));
        return new PlaybackSnapshot(
            pool.ToArray(),
            sourceSlots,
            cycleSlots,
            upcoming,
            backSlots,
            forwardSlots,
            playingSlot,
            Mode,
            MathF.Max(0f, position),
            _refillEnabled);
    }

    private bool TryRestorePlayback(PlaybackSnapshot snapshot, out float position)
    {
        position = 0f;
        if (snapshot.Songs.Length == 0 || (uint)snapshot.Playing >= (uint)snapshot.Songs.Length)
            return false;

        var map = new int[snapshot.Songs.Length];
        for (int i = 0; i < map.Length; i++)
        {
            var song = snapshot.Songs[i];
            map[i] = song is null ? -1 : AddSong(song);
        }
        if (map[snapshot.Playing] < 0) return false;

        int[] MapTracks(int[]? source)
        {
            if (source is null || source.Length == 0) return [];
            var list = new List<int>(source.Length);
            for (int i = 0; i < source.Length; i++)
            {
                int at = source[i];
                if ((uint)at < (uint)map.Length && map[at] >= 0) list.Add(map[at]);
            }
            return list.ToArray();
        }

        _contextOriginal = MapTracks(snapshot.Source);
        _cycle = MapTracks(snapshot.Cycle);
        _queue.Clear();
        if (snapshot.Upcoming is not null)
        {
            for (int i = 0; i < snapshot.Upcoming.Length; i++)
            {
                var entry = snapshot.Upcoming[i];
                if ((uint)entry.Track >= (uint)map.Length || map[entry.Track] < 0) continue;
                _queue.Add(new QueueEntry(map[entry.Track], entry.Origin));
            }
        }
        _back.Clear();
        var back = MapTracks(snapshot.Back);
        for (int i = 0; i < back.Length; i++) _back.Add(back[i]);
        _forward.Clear();
        var forward = MapTracks(snapshot.Forward);
        for (int i = 0; i < forward.Length; i++) _forward.Add(forward[i]);

        _refillEnabled = snapshot.RefillEnabled;
        if (Enum.IsDefined(snapshot.Mode)) Mode = snapshot.Mode;
        Playing = map[snapshot.Playing];
        position = snapshot.Position;
        return true;
    }
}
