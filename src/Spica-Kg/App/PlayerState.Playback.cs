using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public sealed partial class PlayerState
{
    public const int MaxManualQueue = PlaybackQueueState.MaxManualQueue;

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

    public int QueueCount => _queue.QueueCount;
    public int ManualQueueCount => _queue.ManualQueueCount;
    public int ContextQueueCount => _queue.ContextQueueCount;
    public string ContextLabel => _queue.ContextLabel;
    public bool QueueCleared => _queue.QueueCleared;
    public bool IsTemporary => _queue.IsTemporary;

    public int QueueAt(int index) => _queue.QueueAt(index);

    public void SetPlaying(int track, bool recordHistory = true)
    {
        if ((uint)track >= (uint)_songs.Count) return;
        bool changed = Playing != track;
        _queue.SetPlaying(track, recordHistory);
        if (changed) LyricBias = 0f;
    }

    public int PlayAll(ReadOnlySpan<int> tracks, string source = "")
    {
        if (tracks.Length == 0) return -1;
        return PlayFrom(tracks, 0, source);
    }

    public int PlayFrom(ReadOnlySpan<int> tracks, int index, string source = "")
    {
        if (tracks.Length == 0 || (uint)index >= (uint)tracks.Length) return -1;
        int track = tracks[index];
        if ((uint)track >= (uint)_songs.Count) return -1;
        _queue.BeginContext(tracks, index, source);
        SetPlaying(track, recordHistory: false);
        return track;
    }

    public int PlayTemporary(int track)
    {
        if ((uint)track >= (uint)_songs.Count) return -1;
        _queue.PlayTemporary(track);
        LyricBias = 0f;
        return track;
    }

    public QueueAddResult PlayNext(int track)
    {
        if ((uint)track >= (uint)_songs.Count) return QueueAddResult.InvalidTrack;
        return _queue.PlayNext(track);
    }

    public void DropUnplayable(int track) => _queue.DropUnplayable(track);

    public QueueAddResult Enqueue(int track)
    {
        if ((uint)track >= (uint)_songs.Count) return QueueAddResult.InvalidTrack;
        return _queue.Enqueue(track);
    }

    public int TakeNext(bool manual = false, bool useForward = true)
        => _queue.TakeNext(manual, useForward);

    public int TakePrev() => _queue.TakePrev();

    public void CycleMode() => _queue.CycleMode();

    public void SetMode(PlayMode mode) => _queue.SetMode(mode);

    public bool RemoveQueueAt(int index) => _queue.RemoveQueueAt(index);

    public bool MoveQueue(int from, int to) => _queue.MoveQueue(from, to);

    public int TakeQueueAt(int index) => _queue.TakeQueueAt(index);

    public void ClearQueue() => _queue.ClearQueue();

    public void ClearManualQueue() => _queue.ClearManualQueue();

    public PlaybackSnapshot? ExportPlaybackSnapshot(float position)
    {
        var state = _queue.ExportState();
        bool hasPlaying = (uint)state.Playing < (uint)_songs.Count;
        if (!hasPlaying && state.ManualQueue.Length == 0 && state.ContextQueue.Length == 0) return null;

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

        int playingSlot = hasPlaying ? Map(state.Playing) : -1;
        int[] MapArray(ReadOnlySpan<int> tracks)
        {
            var slots = new int[tracks.Length];
            int count = 0;
            for (int i = 0; i < tracks.Length; i++)
            {
                int slot = Map(tracks[i]);
                if (slot >= 0) slots[count++] = slot;
            }
            if (count == slots.Length) return slots;
            Array.Resize(ref slots, count);
            return slots;
        }

        var manual = new QueueEntrySnapshot[state.ManualQueue.Length];
        for (int i = 0; i < manual.Length; i++)
        {
            var entry = state.ManualQueue[i];
            manual[i] = new QueueEntrySnapshot(Map(entry.Track), entry.SuppressContextSlot);
        }

        int[] sourceSlots = MapArray(state.Source);
        int[] cycleSlots = MapArray(state.Cycle);
        int[] contextSlots = MapArray(state.ContextQueue);
        int[] backSlots = MapArray(state.Back);
        int[] forwardSlots = MapArray(state.Forward);
        int resumeSlot = state.IsTemporary && (uint)state.ResumeAnchor < (uint)_songs.Count
            ? Map(state.ResumeAnchor)
            : -1;
        var songs = pool.ToArray();
        return new PlaybackSnapshot(
            songs,
            sourceSlots,
            cycleSlots,
            manual,
            contextSlots,
            backSlots,
            forwardSlots,
            playingSlot,
            state.Mode,
            hasPlaying ? MathF.Max(0f, position) : 0f,
            state.RefillEnabled)
        {
            ContextLabel = state.ContextLabel,
            IsTemporary = state.IsTemporary,
            ResumeAnchor = resumeSlot,
        };
    }

    private bool TryRestorePlayback(PlaybackSnapshot snapshot, out float position)
    {
        position = 0f;
        if (snapshot.Songs is null || snapshot.Songs.Length == 0) return false;
        bool hasPlaying = snapshot.Playing >= 0;
        if (hasPlaying && (uint)snapshot.Playing >= (uint)snapshot.Songs.Length)
            return false;

        var map = new int[snapshot.Songs.Length];
        for (int i = 0; i < map.Length; i++)
        {
            var song = snapshot.Songs[i];
            map[i] = song is null ? -1 : AddSong(song, refresh: false);
        }
        if (hasPlaying && map[snapshot.Playing] < 0) return false;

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

        var manual = new List<QueueEntrySnapshot>();
        if (snapshot.ManualQueue is not null)
        {
            for (int i = 0; i < snapshot.ManualQueue.Length; i++)
            {
                var entry = snapshot.ManualQueue[i];
                if ((uint)entry.Track >= (uint)map.Length || map[entry.Track] < 0) continue;
                manual.Add(new QueueEntrySnapshot(map[entry.Track], entry.SuppressContextSlot));
            }
        }
        var context = snapshot.ContextQueue is null ? [] : MapTracks(snapshot.ContextQueue);
        if (!hasPlaying && manual.Count == 0 && context.Length == 0) return false;

        int resumeAnchor = -1;
        if (snapshot.IsTemporary && (uint)snapshot.ResumeAnchor < (uint)map.Length
            && map[snapshot.ResumeAnchor] >= 0)
            resumeAnchor = map[snapshot.ResumeAnchor];

        _queue.RestoreState(new PlaybackQueueStateSnapshot(
            MapTracks(snapshot.Source),
            MapTracks(snapshot.Cycle),
            manual.ToArray(),
            context,
            MapTracks(snapshot.Back),
            MapTracks(snapshot.Forward),
            hasPlaying ? map[snapshot.Playing] : -1,
            snapshot.Mode,
            snapshot.RefillEnabled,
            snapshot.ContextLabel ?? "",
            snapshot.IsTemporary,
            resumeAnchor));
        position = hasPlaying ? snapshot.Position : 0f;
        return true;
    }
}
