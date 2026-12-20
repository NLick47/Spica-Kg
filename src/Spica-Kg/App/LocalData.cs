using System;
using System.Diagnostics;
using System.IO;
using SpicaKg.Backend;

namespace SpicaKg.App;

public readonly record struct CoverCacheUsage(long Bytes, int Files);

public static class LocalData
{
    public static string DataDirectory => CoverCacheLocation.BaseDirectory;

    public static CoverCacheUsage MeasureCoverCache()
    {
        string directory = CoverCacheLocation.DefaultDirectory;
        if (!Directory.Exists(directory)) return default;
        long bytes = 0;
        int files = 0;
        try
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*.png", SearchOption.TopDirectoryOnly))
            {
                if (!CoverCacheLocation.IsManagedCoverFile(Path.GetFileName(path))) continue;
                try
                {
                    var info = new FileInfo(path);
                    info.Refresh();
                    if (!info.Exists) continue;
                    bytes += info.Length;
                    files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return new CoverCacheUsage(bytes, files);
    }

    public static int ClearCoverCache()
        => CoverCacheLocation.ClearManagedFiles(CoverCacheLocation.DefaultDirectory);

    public static string? OpenDataDirectory()
    {
        string dir = DataDirectory;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return "无法打开数据目录：" + ex.Message;
        }
    }
}
