using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
namespace SpicaKg.Backend;



public interface ISessionStore
{
    Task<AuthSession?> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AuthSession session, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}

public sealed class FileSessionStore : ISessionStore
{
    
    private const int SchemaVersion = 4;
    private readonly string _path;

    public FileSessionStore(string? path = null)
        => _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".spica-kg", "session.json");

    public async Task<AuthSession?> LoadAsync(CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(_path)) return null;
            string json = await File.ReadAllTextAsync(_path, ct).ConfigureAwait(false);
            var stored = JsonSerializer.Deserialize(json, StoredSessionJsonContext.Default.StoredSession);
            if (stored is null || stored.Version != SchemaVersion)
            {
                ArchiveLegacy();
                return null;
            }
            return stored.Data;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Session] load failed: {ex.Message}");
            return null;
        }
    }

    public async Task SaveAsync(AuthSession session, CancellationToken ct = default)
    {
        string temp = _path + ".tmp";
        try
        {
            string? dir = Path.GetDirectoryName(_path);
            if (dir is not null) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(
                new StoredSession { Version = SchemaVersion, Data = session },
                StoredSessionJsonContext.Default.StoredSession);
            await File.WriteAllTextAsync(temp, json, ct).ConfigureAwait(false);
            File.Move(temp, _path, overwrite: true);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDelete(temp);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            Console.Error.WriteLine($"[Session] save failed: {ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch { }
    }

    private void ArchiveLegacy()
    {
        try { File.Move(_path, _path + ".legacy-v1", overwrite: true); }
        catch (Exception ex) { Console.Error.WriteLine($"[Session] archive legacy failed: {ex.Message}"); }
    }

    public Task ClearAsync(CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled(ct);
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Session] clear failed: {ex.Message}");
        }
        return Task.CompletedTask;
    }
}

[JsonSerializable(typeof(StoredSession))]
internal partial class StoredSessionJsonContext : JsonSerializerContext
{
}

internal sealed class StoredSession
{
    public int Version { get; set; }
    public AuthSession? Data { get; set; }
}
