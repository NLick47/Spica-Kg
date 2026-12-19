using System;
using System.Collections.Generic;
using SpicaKg.Backend;

namespace SpicaKg.App;

public readonly record struct QueueEntrySnapshot(int Track, bool SuppressContextSlot);

public enum QueueAddResult { Added, AlreadyPlaying, InvalidTrack, Full }

public sealed record PlaybackSnapshot(
    Song[] Songs,
    int[] Source,
    int[] Cycle,
    QueueEntrySnapshot[] ManualQueue,
    int[] ContextQueue,
    int[] Back,
    int[] Forward,
    int Playing,
    PlayMode Mode,
    float Position,
    bool RefillEnabled)
{
    public string ContextLabel { get; init; } = "";
    public bool IsTemporary { get; init; }
    public int ResumeAnchor { get; init; } = -1;
}

internal sealed record PlaybackQueueStateSnapshot(
    int[] Source,
    int[] Cycle,
    QueueEntrySnapshot[] ManualQueue,
    int[] ContextQueue,
    int[] Back,
    int[] Forward,
    int Playing,
    PlayMode Mode,
    bool RefillEnabled,
    string ContextLabel,
    bool IsTemporary,
    int ResumeAnchor);

internal sealed class PlaybackQueueState
{
    private readonly record struct ManualEntry(int Track, bool SuppressContextSlot = false);

    private readonly List<ManualEntry> _manualQueue = new();
    private readonly List<int> _contextQueue = new();
    private readonly List<int> _back = new();
    private readonly List<int> _forward = new();
    private int[] _contextOriginal = [];
    private int[] _cycle = [];
    private string _contextLabel = "";
    private bool _refillEnabled;
    private bool _isTemporary;
    private int _resumeAnchor = -1;
    private const int MaxNavigationHistory = 256;
    internal const int MaxManualQueue = 500;

    public int Playing { get; internal set; } = -1;
    public PlayMode Mode { get; internal set; } = PlayMode.Loop;
    public bool IsTemporary => _isTemporary;

    public int QueueCount => _manualQueue.Count + _contextQueue.Count;
    public int ManualQueueCount => _manualQueue.Count;
    public int ContextQueueCount => _contextQueue.Count;
    public string ContextLabel => _contextLabel;
    public bool QueueCleared => QueueCount == 0 && !_refillEnabled && _contextOriginal.Length == 0;

    public int QueueAt(int index)
    {
        if ((uint)index < (uint)_manualQueue.Count) return _manualQueue[index].Track;
        index -= _manualQueue.Count;
        return (uint)index < (uint)_contextQueue.Count ? _contextQueue[index] : -1;
    }

    public void ResetPlayback()
    {
        Playing = -1;
        _contextOriginal = [];
        _cycle = [];
        _contextLabel = "";
        _manualQueue.Clear();
        _contextQueue.Clear();
        _back.Clear();
        _forward.Clear();
        _refillEnabled = false;
        ExitTemporary();
    }

    public void SetPlaying(int track, bool recordHistory = true)
    {
        if (recordHistory && Playing >= 0 && Playing != track) PushBack(Playing);
        Playing = track;
    }

    public void BeginContext(ReadOnlySpan<int> tracks, int index, string source)
    {
        ExitTemporary();
        _contextOriginal = tracks.ToArray();
        _back.Clear();
        _forward.Clear();
        _refillEnabled = true;
        _contextLabel = source ?? "";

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
        FillContextQueue(_cycle.AsSpan(1));
    }

    public void PlayTemporary(int track)
    {
        if (!_isTemporary)
        {
            _isTemporary = true;
            _resumeAnchor = Playing;
        }
        _forward.Clear();
        Playing = track;
    }

    public QueueAddResult PlayNext(int track)
    {
        if (track == Playing) return QueueAddResult.AlreadyPlaying;
        if (!ContainsManualQueueTrack(track) && _manualQueue.Count >= MaxManualQueue)
            return QueueAddResult.Full;
        _forward.Clear();
        bool inContext = IndexIn(_contextOriginal, track) >= 0;
        RemoveManualQueueTrack(track);
        if (inContext) RemoveContextQueueTrack(track);
        _manualQueue.Insert(0, new ManualEntry(track, inContext));
        return QueueAddResult.Added;
    }

    public void DropUnplayable(int track)
    {
        if (_isTemporary && track == Playing) return;
        RemoveTrackFromContext(track);
        RemoveContextQueueTrack(track);
        RemoveManualQueueTrack(track);
    }

    public QueueAddResult Enqueue(int track)
    {
        if (track == Playing) return QueueAddResult.AlreadyPlaying;
        if (_manualQueue.Count >= MaxManualQueue) return QueueAddResult.Full;
        _forward.Clear();
        bool inContext = IndexIn(_contextOriginal, track) >= 0;
        if (inContext) RemoveContextQueueTrack(track);
        _manualQueue.Add(new ManualEntry(track, inContext));
        return QueueAddResult.Added;
    }

    public int TakeNext(bool manual = false, bool useForward = true)
    {
        if (Playing < 0) return -1;
        if (!useForward) _forward.Clear();

        if (_isTemporary)
        {
            int anchor = _resumeAnchor;
            ExitTemporary();
            Playing = anchor;
            if (Mode == PlayMode.Single && !manual && anchor >= 0) return anchor;
            return TakeNextFromQueues(anchor, useForward);
        }

        if (Mode == PlayMode.Single && !manual) return Playing;
        return TakeNextFromQueues(Playing, useForward);
    }

    private int TakeNextFromQueues(int anchor, bool useForward)
    {
        if (useForward && _forward.Count > 0)
        {
            int forward = _forward[^1];
            _forward.RemoveAt(_forward.Count - 1);
            return forward;
        }

        if (_manualQueue.Count > 0)
        {
            int song = _manualQueue[0].Track;
            _manualQueue.RemoveAt(0);
            return song;
        }

        if (_contextQueue.Count > 0)
        {
            int song = _contextQueue[0];
            _contextQueue.RemoveAt(0);
            return song;
        }

        return RefillContextNext(anchor);
    }

    public int TakePrev()
    {
        if (Playing < 0) return -1;
        if (_isTemporary)
        {
            int anchor = _resumeAnchor;
            ExitTemporary();
            Playing = anchor;
            return anchor;
        }

        if (_back.Count > 0)
        {
            int previous = _back[^1];
            _back.RemoveAt(_back.Count - 1);
            if (IndexIn(_cycle, previous) >= 0)
            {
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
        RebuildContextUpcoming(track);
        return track;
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
        _contextQueue.Clear();
        if (!_refillEnabled || _contextOriginal.Length == 0) return;

        int current = _isTemporary && _resumeAnchor >= 0 ? _resumeAnchor : Playing;
        int sourceIndex = IndexIn(_contextOriginal, current);
        if (Mode == PlayMode.Shuffle)
        {
            _cycle = BuildShuffledOrder(_contextOriginal, current);
            FillContextQueue(_cycle.AsSpan(1));
            return;
        }
        if (Mode == PlayMode.Sequential)
        {
            if (sourceIndex >= 0)
            {
                _cycle = new int[_contextOriginal.Length - sourceIndex];
                Array.Copy(_contextOriginal, sourceIndex, _cycle, 0, _cycle.Length);
                FillContextQueue(_cycle.AsSpan(1));
            }
            else
            {
                _cycle = [];
            }
            return;
        }
        if (sourceIndex >= 0)
        {
            _cycle = Rotate(_contextOriginal, sourceIndex);
            FillContextQueue(_cycle.AsSpan(1));
        }
        else
        {
            _cycle = (int[])_contextOriginal.Clone();
            FillContextQueue(_cycle);
        }
    }

    public bool RemoveQueueAt(int index)
    {
        if ((uint)index >= (uint)QueueCount) return false;
        _forward.Clear();
        if (index < _manualQueue.Count)
        {
            _manualQueue.RemoveAt(index);
            return true;
        }
        int contextIndex = index - _manualQueue.Count;
        int track = _contextQueue[contextIndex];
        _contextQueue.RemoveAt(contextIndex);
        RemoveTrackFromContext(track);
        return true;
    }

    public bool MoveQueue(int from, int to)
    {
        if ((uint)from >= (uint)QueueCount || (uint)to >= (uint)QueueCount || from == to) return false;
        bool fromManual = from < _manualQueue.Count;
        bool toManual = to < _manualQueue.Count;
        if (fromManual != toManual) return false;
        _forward.Clear();
        if (fromManual)
        {
            var entry = _manualQueue[from];
            _manualQueue.RemoveAt(from);
            _manualQueue.Insert(to, entry);
            return true;
        }

        int contextFrom = from - _manualQueue.Count;
        int contextTo = to - _manualQueue.Count;
        int track = _contextQueue[contextFrom];
        _contextQueue.RemoveAt(contextFrom);
        _contextQueue.Insert(contextTo, track);
        SyncCycleWithQueueOrder();
        return true;
    }

    public int TakeQueueAt(int index)
    {
        if ((uint)index >= (uint)QueueCount) return -1;
        if (_isTemporary)
        {
            int anchor = _resumeAnchor;
            ExitTemporary();
            Playing = anchor;
        }
        _forward.Clear();
        int manualCount = _manualQueue.Count;
        if (index < manualCount)
        {
            int manualTrack = _manualQueue[index].Track;
            _manualQueue.RemoveRange(0, index + 1);
            return manualTrack;
        }

        _manualQueue.Clear();
        int contextIndex = index - manualCount;
        if (contextIndex > 0)
        {
            var skipped = new HashSet<int>();
            for (int i = 0; i < contextIndex; i++) skipped.Add(_contextQueue[i]);
            _contextOriginal = RemoveTracks(_contextOriginal, skipped);
            _cycle = RemoveTracks(_cycle, skipped);
        }
        int track = _contextQueue[contextIndex];
        _contextQueue.RemoveRange(0, contextIndex + 1);
        return track;
    }

    public void ClearQueue()
    {
        _manualQueue.Clear();
        _contextQueue.Clear();
        _contextOriginal = [];
        _cycle = [];
        _contextLabel = "";
        _refillEnabled = false;
        _forward.Clear();
        ExitTemporary();
    }

    public void ClearManualQueue()
    {
        if (_manualQueue.Count == 0) return;
        _manualQueue.Clear();
        _forward.Clear();
    }

    public PlaybackQueueStateSnapshot ExportState()
    {
        var manual = new QueueEntrySnapshot[_manualQueue.Count];
        for (int i = 0; i < _manualQueue.Count; i++)
        {
            var entry = _manualQueue[i];
            manual[i] = new QueueEntrySnapshot(entry.Track, entry.SuppressContextSlot);
        }

        return new PlaybackQueueStateSnapshot(
            _contextOriginal,
            _cycle,
            manual,
            _contextQueue.ToArray(),
            _back.ToArray(),
            _forward.ToArray(),
            Playing,
            Mode,
            _refillEnabled,
            _contextLabel,
            _isTemporary,
            _resumeAnchor);
    }

    public void RestoreState(PlaybackQueueStateSnapshot state)
    {
        _contextOriginal = state.Source ?? [];
        _cycle = state.Cycle ?? [];
        _contextLabel = state.ContextLabel ?? "";
        _isTemporary = state.IsTemporary;
        _resumeAnchor = state.IsTemporary ? state.ResumeAnchor : -1;
        _manualQueue.Clear();
        _contextQueue.Clear();
        if (state.ManualQueue is not null)
        {
            int count = Math.Min(state.ManualQueue.Length, MaxManualQueue);
            for (int i = 0; i < count; i++)
            {
                var entry = state.ManualQueue[i];
                _manualQueue.Add(new ManualEntry(entry.Track, entry.SuppressContextSlot));
            }
        }
        if (state.ContextQueue is not null) _contextQueue.AddRange(state.ContextQueue);
        _back.Clear();
        if (state.Back is not null) _back.AddRange(state.Back);
        _forward.Clear();
        if (state.Forward is not null) _forward.AddRange(state.Forward);
        _refillEnabled = state.RefillEnabled;
        if (Enum.IsDefined(state.Mode)) Mode = state.Mode;
        Playing = state.Playing;
    }

    private void FillContextQueue(ReadOnlySpan<int> tracks)
    {
        _contextQueue.Clear();
        var suppressed = CollectSuppressedContextTracks();
        for (int i = 0; i < tracks.Length; i++)
        {
            int track = tracks[i];
            if (suppressed is null || !suppressed.Contains(track)) _contextQueue.Add(track);
        }
    }

    private HashSet<int>? CollectSuppressedContextTracks()
    {
        HashSet<int>? suppressed = null;
        for (int i = 0; i < _manualQueue.Count; i++)
        {
            var entry = _manualQueue[i];
            if (!entry.SuppressContextSlot) continue;
            suppressed ??= new HashSet<int>();
            suppressed.Add(entry.Track);
        }
        return suppressed;
    }

    private int RefillContextNext(int current)
    {
        if (!_refillEnabled || _contextOriginal.Length == 0) return -1;
        if (Mode == PlayMode.Sequential) return -1;

        if (Mode == PlayMode.Shuffle)
        {
            int shuffleCurrent = IndexIn(_contextOriginal, current) >= 0
                ? current
                : (_contextOriginal.Length > 0 ? _contextOriginal[0] : -1);
            _cycle = BuildShuffledOrder(_contextOriginal, shuffleCurrent);
            if (_cycle.Length <= 1) return _cycle.Length == 1 ? _cycle[0] : -1;
            FillContextQueue(_cycle.AsSpan(1));
            if (_contextQueue.Count == 0) return -1;
            int next = _contextQueue[0];
            _contextQueue.RemoveAt(0);
            return next;
        }

        if (_cycle.Length == 0) return -1;
        if (_cycle.Length == 1) return _cycle[0];
        FillContextQueue(_cycle.AsSpan(1));
        return _cycle[0];
    }

    private void ExitTemporary()
    {
        _isTemporary = false;
        _resumeAnchor = -1;
    }

    private void RebuildContextUpcoming(int current)
    {
        _contextQueue.Clear();
        int at = IndexIn(_cycle, current);
        if (at < 0 || _cycle.Length == 0) return;
        var suppressed = CollectSuppressedContextTracks();

        if (Mode == PlayMode.Loop || Mode == PlayMode.Single)
        {
            for (int i = at + 1; i < _cycle.Length; i++)
                AddContextQueueTrack(_cycle[i], suppressed);
            for (int i = 0; i < at; i++)
                AddContextQueueTrack(_cycle[i], suppressed);
        }
        else
        {
            for (int i = at + 1; i < _cycle.Length; i++)
                AddContextQueueTrack(_cycle[i], suppressed);
        }
    }

    private void AddContextQueueTrack(int track, HashSet<int>? suppressed)
    {
        if (suppressed is not null && suppressed.Contains(track)) return;
        _contextQueue.Add(track);
    }

    private void SyncCycleWithQueueOrder()
    {
        if (_cycle.Length == 0) return;
        var cycleSet = new HashSet<int>(_cycle);
        var remaining = new HashSet<int>();
        var remainingOrder = new List<int>(_contextQueue.Count);
        for (int i = 0; i < _contextQueue.Count; i++)
        {
            int track = _contextQueue[i];
            if (!cycleSet.Contains(track)) return;
            if (!remaining.Add(track)) return;
            remainingOrder.Add(track);
        }

        var next = new int[_cycle.Length];
        int at = 0;
        for (int i = 0; i < _cycle.Length; i++)
            if (!remaining.Contains(_cycle[i])) next[at++] = _cycle[i];
        for (int i = 0; i < remainingOrder.Count; i++) next[at++] = remainingOrder[i];
        if (at != _cycle.Length) return;
        _cycle = next;
    }

    private bool ContainsManualQueueTrack(int track)
    {
        for (int i = _manualQueue.Count - 1; i >= 0; i--)
            if (_manualQueue[i].Track == track) return true;
        return false;
    }

    private void RemoveManualQueueTrack(int track)
    {
        for (int i = _manualQueue.Count - 1; i >= 0; i--)
            if (_manualQueue[i].Track == track) _manualQueue.RemoveAt(i);
    }

    private void RemoveContextQueueTrack(int track)
    {
        for (int i = _contextQueue.Count - 1; i >= 0; i--)
            if (_contextQueue[i] == track) _contextQueue.RemoveAt(i);
    }

    private void RemoveTrackFromContext(int track)
    {
        _contextOriginal = RemoveTrack(_contextOriginal, track);
        _cycle = RemoveTrack(_cycle, track);
    }

    private static int[] RemoveTracks(int[] tracks, HashSet<int> remove)
    {
        int matches = 0;
        for (int i = 0; i < tracks.Length; i++)
            if (remove.Contains(tracks[i])) matches++;
        if (matches == 0) return tracks;
        var next = new int[tracks.Length - matches];
        int at = 0;
        for (int i = 0; i < tracks.Length; i++)
        {
            int track = tracks[i];
            if (!remove.Contains(track)) next[at++] = track;
        }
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
        for (int i = order.Length - 1; i > 1; i--)
        {
            int j = Random.Shared.Next(1, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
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

    private static int IndexIn(ReadOnlySpan<int> tracks, int track)
    {
        for (int i = 0; i < tracks.Length; i++)
            if (tracks[i] == track) return i;
        return -1;
    }
}
