using System;
using System.Collections.Generic;
using System.IO;
using Spica.Abstractions;
using Spica.Render;
using SpicaKg.App;

namespace SpicaKg.UI;

internal sealed class ViewAssets
{
    private const float LgCornerRatio = 59f / 512f;
    private const float SmCornerRatio = 36.5f / 128f;
    private const int LgTarget = 512;
    private const int SmTarget = 128;
    private const int AvatarTarget = 96;

    private readonly ImageStore _store;
    private readonly Dictionary<string, string> _pathLg = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pathSm = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pathAvatar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageHandle> _lg = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageHandle> _sm = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageHandle> _avatar = new(StringComparer.Ordinal);

    private ViewAssets(ImageStore store)
    {
        _store = store;
    }

    public int LoadedCovers => _lg.Count + _sm.Count;

    public AtlasRect? CoverLg(string key)
        => Cover(key, _lg, _pathLg, "-lg", LgTarget, LgTarget, LgCornerRatio);

    public bool TryGetSmallPath(string key, out string path)
    {
        if (key.Length > 0 && _pathSm.TryGetValue(key, out string? found))
        {
            path = found;
            return true;
        }
        path = "";
        return false;
    }

    public bool TryGetLargePath(string key, out string path)
    {
        if (key.Length > 0 && _pathLg.TryGetValue(key, out string? found))
        {
            path = found;
            return true;
        }
        path = "";
        return false;
    }

    public AtlasRect? CoverSm(string key)
        => Cover(key, _sm, _pathSm, "-sm", SmTarget, SmTarget, SmCornerRatio);

    public float CoverLgCornerRatio(string key)
    {
        if (key.Length > 0 && _lg.TryGetValue(key, out var handle)) return _store.CornerRatio(handle);
        return LgCornerRatio;
    }

    public AtlasRect? Avatar(string key)
    {
        if (key.Length == 0) return null;
        if (!EnsureHandle(key, _avatar, _pathAvatar, "-av", AvatarTarget, AvatarTarget, 0f, out var handle))
            return null;
        return _store.TryGet(handle, out var rect) ? rect : null;
    }

    public void Register(string key, string path, CoverSlot slot)
    {
        switch (slot)
        {
            case CoverSlot.Small: SetPath(key, path, _pathSm, _sm); break;
            case CoverSlot.Large: SetPath(key, path, _pathLg, _lg); break;
            case CoverSlot.Avatar: SetPath(key, path, _pathAvatar, _avatar); break;
        }
    }

    
    public (Color Top, Color Bottom)? Palette(string key)
    {
        if (key.Length == 0) return null;
        if (EnsureHandle(key, _lg, _pathLg, "-lg", LgTarget, LgTarget, LgCornerRatio, out var large)
            && _store.TryGetPalette(large, out var top, out var bottom))
            return (top, bottom);
        if (EnsureHandle(key, _sm, _pathSm, "-sm", SmTarget, SmTarget, SmCornerRatio, out var small)
            && _store.TryGetPalette(small, out top, out bottom))
            return (top, bottom);
        return null;
    }

    private AtlasRect? Cover(string key, Dictionary<string, ImageHandle> handles, Dictionary<string, string> paths,
        string suffix, int targetW, int targetH, float cornerRatio)
    {
        if (key.Length == 0) return null;
        if (!EnsureHandle(key, handles, paths, suffix, targetW, targetH, cornerRatio, out var handle))
            return null;
        return _store.TryGet(handle, out var rect) ? rect : null;
    }

    private bool EnsureHandle(string key, Dictionary<string, ImageHandle> handles, Dictionary<string, string> paths,
        string suffix, int targetW, int targetH, float cornerRatio, out ImageHandle handle)
    {
        if (handles.TryGetValue(key, out handle)) return true;
        if (!paths.TryGetValue(key, out var path))
        {
            handle = default;
            return false;
        }
        handle = _store.Request(key + suffix, path, targetW, targetH, ImageFit.Cover, cornerRatio);
        if (!handle.IsValid)
        {
            handle = default;
            return false;
        }
        handles[key] = handle;
        return true;
    }

    private void SetPath(string key, string path, Dictionary<string, string> paths,
        Dictionary<string, ImageHandle> handles)
    {
        if (handles.TryGetValue(key, out var oldHandle))
        {
            if (paths.TryGetValue(key, out var oldPath) && oldPath == path) return;
            _store.Release(oldHandle);
            handles.Remove(key);
        }
        paths[key] = path;
    }

    public static ViewAssets Load(ImageStore store)
        => new(store);
}
