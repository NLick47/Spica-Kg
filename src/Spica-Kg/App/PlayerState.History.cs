using System;
using System.Collections.Generic;
using SpicaKg.Backend;
using SpicaKg.Playback;

namespace SpicaKg.App;

public sealed partial class PlayerState
{
    

    private static readonly string[] Weekdays = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];

    
    public void AddHistory(Song song, DateTimeOffset playedAt)
    {
        InsertHistory(song, playedAt);
        _topArtists = null;
        SyncHistory();
    }

    private void InsertHistory(Song song, DateTimeOffset playedAt, bool refresh = true)
    {
        int track = AddSong(song, refresh);
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            if (!string.Equals(_history[i].Song.Id, song.Id, StringComparison.Ordinal)) continue;
            _history.RemoveAt(i);
        }
        _history.Insert(0, new HistoryEntry(_songs[track], playedAt));
        if (_history.Count > MaxHistory) _history.RemoveRange(MaxHistory, _history.Count - MaxHistory);
    }

    public void ClearHistory()
    {
        _history.Clear();
        _topArtists = null;
        SyncHistory();
    }

    public HistoryEntry[] HistoryEntries => _history.ToArray();

    public int HistoryTotal => _history.Count;

    public int[] FullHistoryTracks()
    {
        var tracks = new int[_history.Count];
        for (int i = 0; i < _history.Count; i++) tracks[i] = IndexOf(_history[i].Song.Id);
        return tracks;
    }

    
    public int HistoryGroupOf(int row)
    {
        int lo = 0, hi = _historyGroupCount - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (_historyGroups[mid] <= row) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    public int HistoryGroupCount => _historyGroupCount;
    public int HistoryGroupRow(int group) => _historyGroups[group];
    public string HistoryGroupLabel(int group) => _historyLabels[group];
    public int HistoryGroupSize(int group)
        => (group + 1 < _historyGroupCount ? _historyGroups[group + 1] : History.Count) - _historyGroups[group];
    public string HistoryTime(int row) => _historyTimes[row];

    public void SetHistoryRange(int range)
    {
        range = Math.Clamp(range, 0, 5);
        if (HistoryRange == range) return;
        HistoryRange = range;
        SyncHistory();
    }

    public void SetHistoryFilter(string filter)
    {
        filter ??= "";
        if (string.Equals(HistoryFilter, filter, StringComparison.Ordinal)) return;
        HistoryFilter = filter;
        SyncHistory();
    }

    
    
    private void SyncHistory()
    {
        var today = DateTime.Now.Date;
        string keyword = HistoryFilter.Trim();
        int total = _history.Count;

        var rows = new List<int>(total);
        var times = new List<string>(total);
        var groups = new List<int>();
        var labels = new List<string>();
        long seconds = 0;
        DateTime lastDay = default;
        foreach (var entry in _history)
        {
            var played = entry.PlayedAt.ToLocalTime();
            if (!InHistoryRange(played, today)) continue;
            var song = entry.Song;
            if (keyword.Length > 0
                && song.Title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && song.Artist.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && song.Album.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            if (rows.Count == 0 || played.Date != lastDay)
            {
                groups.Add(rows.Count);
                labels.Add(FormatDay(played, today));
                lastDay = played.Date;
            }
            rows.Add(IndexOf(song.Id));
            times.Add($"{played.Hour}:{played.Minute:D2}");
            seconds += song.Duration;
        }

        _historyTimes = times.ToArray();
        _historyGroups = groups.ToArray();
        _historyLabels = labels.ToArray();
        _historyGroupCount = groups.Count;
        History.Set(rows.ToArray());
        HistorySummary = FormatHistorySummary(rows.Count, total, seconds);
    }

    
    private bool InHistoryRange(DateTimeOffset played, DateTime today)
    {
        int days = (today - played.Date).Days;
        return HistoryRange switch
        {
            1 => days == 0,
            2 => days == 1,
            3 => days < 7,
            4 => days < 30,
            5 => days >= 30,
            _ => true,
        };
    }

    
    private static string FormatDay(DateTimeOffset played, DateTime today)
    {
        int days = (today - played.Date).Days;
        if (days == 0) return "今天";
        if (days == 1) return "昨天";
        string date = played.Year == today.Year
            ? $"{played.Month}月{played.Day}日"
            : $"{played.Year}年{played.Month}月{played.Day}日";
        return $"{date} {Weekdays[(int)played.DayOfWeek]}";
    }

    private static string FormatHistorySummary(int shown, int total, long seconds)
    {
        string count = shown == total ? $"共 {total} 首" : $"筛选出 {shown} / {total} 首";
        return $"{count} · 累计 {FormatSpan(seconds)}";
    }

    
    public static string FormatSpan(long seconds)
    {
        int hours = (int)(seconds / 3600);
        int minutes = (int)(seconds % 3600 / 60);
        return hours > 0 ? $"{hours} 小时 {minutes} 分" : $"{minutes} 分钟";
    }

}
