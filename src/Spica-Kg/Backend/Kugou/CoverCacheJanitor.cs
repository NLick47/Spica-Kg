using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SpicaKg.Backend.Kugou;



public sealed class CoverCacheJanitor
{
    private const long BytesPerMB = 1024L * 1024L;
    private const int CheckEveryNewFiles = 25;

    private readonly string _dir;
    private readonly string _legacyDir;
    private readonly CoverCacheOptions config;
    private readonly bool _cleanupLegacy;
    private readonly object _gate = new();
    private int _newFilesSinceCheck;
    private DateTimeOffset _lastCheck;

    public CoverCacheJanitor(string cacheDir, CoverCacheOptions? options = null, bool cleanupLegacy = true)
    {
        _dir = Path.GetFullPath(cacheDir);
        _legacyDir = Path.Combine(Path.GetDirectoryName(_dir) ?? _dir, "covers.legacy-v1");
        config = options ?? CoverCacheOptions.Load();
        _cleanupLegacy = cleanupLegacy;
    }

    public CoverCacheOptions Options => config;

    public void CleanupOnStartup() => Cleanup(force: true);

    public void UpdateUserSettings(bool enabled, int maxMB)
    {
        lock (_gate)
        {
            config.Enabled = enabled;
            config.ApplyLimit(maxMB);
        }
    }

    
    public void NoteNewFile()
    {
        if (!config.Enabled || !config.IncrementalEnabled) return;
        if (++_newFilesSinceCheck < CheckEveryNewFiles) return;
        _newFilesSinceCheck = 0;
        Cleanup(force: false);
    }

    private void Cleanup(bool force)
    {
        if (!config.Enabled || !config.CleanupEnabled) return;
        lock (_gate)
        {
            try
            {
                if (!force && DateTimeOffset.UtcNow - _lastCheck < TimeSpan.FromMinutes(5)) return;
                _lastCheck = DateTimeOffset.UtcNow;

                DeleteTempFiles();
                if (config.RemoveLegacy && _cleanupLegacy) DeleteLegacy();
                if (!Directory.Exists(_dir)) return;

                var files = Directory.EnumerateFiles(_dir, "*.png", SearchOption.TopDirectoryOnly)
                    .Where(path => CoverCacheLocation.IsManagedCoverFile(Path.GetFileName(path)))
                    .Select(CreateEntry)
                    .Where(e => e is not null)
                    .Select(e => e!)
                    .ToList();

                long bytes = files.Sum(f => f.Bytes);
                int deleted = DeleteExpired(files, out long ttlBytes);
                bytes -= ttlBytes;

                if (bytes > config.MaxMB * BytesPerMB || files.Count > config.MaxFiles)
                {
                    var protectedUntil = DateTimeOffset.UtcNow.AddDays(-config.RecentProtectDays);
                    deleted += TrimToWatermark(files, protectedUntil, ref bytes);
                    if (bytes > config.MaxMB * BytesPerMB || files.Count > config.MaxFiles)
                        deleted += TrimToWatermark(files, DateTimeOffset.MaxValue, ref bytes);
                }

                if (config.Verbose && deleted > 0)
                    Console.WriteLine($"[CoverCache] removed {deleted}; now {files.Count} files / {bytes / BytesPerMB} MB");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[CoverCache] cleanup failed: {ex.Message}");
            }
        }
    }

    private static Entry? CreateEntry(string path)
    {
        try
        {
            var info = new FileInfo(path);
            info.Refresh();
            if (!info.Exists) return null;
            return new Entry(path, info.Length, info.LastAccessTimeUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void DeleteTempFiles()
    {
        if (!Directory.Exists(_dir)) return;
        var cutoff = DateTime.UtcNow.AddMinutes(-10);
        foreach (string path in Directory.EnumerateFiles(_dir, "*.tmp", SearchOption.TopDirectoryOnly))
        {
            if (!CoverCacheLocation.IsManagedTempFile(Path.GetFileName(path))) continue;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.LastWriteTimeUtc > cutoff) continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            TryDelete(path);
        }
    }

    private void DeleteLegacy()
    {
        try
        {
            if (Directory.Exists(_legacyDir)) Directory.Delete(_legacyDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[CoverCache] legacy cleanup failed: {ex.Message}");
        }
    }

    private int DeleteExpired(List<Entry> files, out long deletedBytes)
    {
        deletedBytes = 0;
        if (config.TtlDays <= 0) return 0;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-config.TtlDays);
        int count = 0;
        for (int i = files.Count - 1; i >= 0; i--)
        {
            var file = files[i];
            if (new DateTimeOffset(file.LastAccessUtc, TimeSpan.Zero) >= cutoff) continue;
            if (!TryDelete(file.Path)) continue;
            files.RemoveAt(i);
            deletedBytes += file.Bytes;
            count++;
        }
        return count;
    }

    private int TrimToWatermark(List<Entry> files, DateTimeOffset newestAllowed, ref long bytes)
    {
        int count = 0;
        long targetBytes = config.KeepMB * BytesPerMB;
        foreach (var file in files.OrderBy(f => f.LastAccessUtc).ToArray())
        {
            if (bytes <= targetBytes && files.Count <= config.KeepFiles) break;
            if (new DateTimeOffset(file.LastAccessUtc, TimeSpan.Zero) >= newestAllowed) continue;
            if (!TryDelete(file.Path)) continue;
            bytes -= file.Bytes;
            files.Remove(file);
            count++;
        }
        return count;
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed record Entry(string Path, long Bytes, DateTime LastAccessUtc);
}
