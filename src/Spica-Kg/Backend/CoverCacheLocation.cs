using System;
using System.IO;

namespace SpicaKg.Backend;

public static class CoverCacheLocation
{
    public const string FolderName = "covers";

    public static string BaseDirectory
    {
        get
        {
            string? stateDir = Environment.GetEnvironmentVariable("SPICA_KG_STATE_DIR");
            return string.IsNullOrEmpty(stateDir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".spica-kg")
                : stateDir;
        }
    }

    public static string DefaultDirectory => Path.Combine(BaseDirectory, FolderName);

    public static bool IsManagedCoverFile(string fileName)
    {
        if (fileName.Length != 20) return false;
        if (fileName[16] != '.' || fileName[17] != 'p' || fileName[18] != 'n' || fileName[19] != 'g') return false;
        return IsHash(fileName.AsSpan(0, 16));
    }

    public static bool IsManagedTempFile(string fileName)
    {
        if (fileName.Length < 26) return false;
        if (fileName[16] != '.' || fileName[17] != 'p' || fileName[18] != 'n' || fileName[19] != 'g'
            || fileName[20] != '.') return false;
        if (!fileName.EndsWith(".tmp", StringComparison.Ordinal)) return false;
        if (!IsHash(fileName.AsSpan(0, 16))) return false;
        ReadOnlySpan<char> digits = fileName.AsSpan(21, fileName.Length - 25);
        for (int i = 0; i < digits.Length; i++)
            if (digits[i] < '0' || digits[i] > '9') return false;
        return true;
    }

    public static int ClearManagedFiles(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        int removed = 0;
        try
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(path);
                if (!IsManagedCoverFile(name) && !IsManagedTempFile(name)) continue;
                try
                {
                    File.Delete(path);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return removed;
    }

    private static bool IsHash(ReadOnlySpan<char> chars)
    {
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if ((c < '0' || c > '9') && (c < 'a' || c > 'f')) return false;
        }
        return true;
    }
}
