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
    private const int MdTarget = 320;
    private const int SmTarget = 128;
    private const int AvatarTarget = 96;

    private ImageStore _store;
    private readonly Dictionary<string, string> _pathLg = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pathMd = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pathSm = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pathAvatar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageHandle> _lg = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageHandle> _md = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageHandle> _sm = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageHandle> _avatar = new(StringComparer.Ordinal);

    private ViewAssets(ImageStore store)
    {
        _store = store;
    }

    public int LoadedCovers => _lg.Count + _md.Count + _sm.Count + _avatar.Count;

    public void ReleaseAllCovers()
    {
        ReleaseHandles();
        _pathLg.Clear();
        _pathMd.Clear();
        _pathSm.Clear();
        _pathAvatar.Clear();
    }

    public void ReleaseHandles()
    {
        ReleaseAll(_lg);
        ReleaseAll(_md);
        ReleaseAll(_sm);
        ReleaseAll(_avatar);
    }

    public void Rebind(ImageStore store) => _store = store;

    private void ReleaseAll(Dictionary<string, ImageHandle> handles)
    {
        foreach (var handle in handles.Values) _store.Release(handle);
        handles.Clear();
    }

    public int TrimUnusedSince(long minFrame)
    {
        int released = TrimUnused(_lg, minFrame);
        released += TrimUnused(_md, minFrame);
        released += TrimUnused(_sm, minFrame);
        released += TrimUnused(_avatar, minFrame);
        return released;
    }

    private int TrimUnused(Dictionary<string, ImageHandle> handles, long minFrame)
    {
        if (handles.Count == 0) return 0;
        List<string>? stale = null;
        foreach (var pair in handles)
        {
            if (_store.LastUsedFrame(pair.Value) >= minFrame) continue;
            (stale ??= new List<string>()).Add(pair.Key);
        }
        if (stale is null) return 0;
        for (int i = 0; i < stale.Count; i++)
        {
            string key = stale[i];
            if (handles.Remove(key, out var handle)) _store.Release(handle);
        }
        return stale.Count;
    }

    public AtlasRect? ResolveCover(string key, CoverRole role, out bool pathKnown)
    {
        pathKnown = false;
        if (key.Length == 0) return null;
        AtlasRect? rect = null;
        switch (role)
        {
            case CoverRole.Avatar:
                rect = Avatar(key);
                pathKnown = _pathAvatar.ContainsKey(key);
                break;
            case CoverRole.Thumb:
                rect = CoverSm(key);
                pathKnown = _pathSm.ContainsKey(key);
                break;
            case CoverRole.Card:
                rect = CoverMd(key);
                pathKnown = _pathMd.ContainsKey(key);
                break;
            case CoverRole.Hero:
                rect = CoverLg(key);
                pathKnown = _pathLg.ContainsKey(key);
                break;
        }
        return rect;
    }

    private AtlasRect? CoverLg(string key)
        => Cover(key, _lg, _pathLg, "-lg", LgTarget, LgTarget, LgCornerRatio);

    private AtlasRect? CoverMd(string key)
        => Cover(key, _md, _pathMd, "-md", MdTarget, MdTarget, LgCornerRatio);

    private AtlasRect? CoverSm(string key)
        => Cover(key, _sm, _pathSm, "-sm", SmTarget, SmTarget, SmCornerRatio);

    public bool TryGetSmallPath(string key, out string path)
        => TryGetExistingPath(key, _pathSm, out path);

    public bool TryGetLargePath(string key, out string path)
        => TryGetExistingPath(key, _pathLg, out path);

    private static bool TryGetExistingPath(string key, Dictionary<string, string> paths, out string path)
    {
        if (key.Length > 0 && paths.TryGetValue(key, out string? found))
        {
            if (File.Exists(found))
            {
                path = found;
                return true;
            }
            paths.Remove(key);
        }
        path = "";
        return false;
    }

    public float CoverLgCornerRatio(string key)
    {
        if (key.Length > 0 && _lg.TryGetValue(key, out var handle)) return _store.CornerRatio(handle);
        return LgCornerRatio;
    }

    private AtlasRect? Avatar(string key)
        => Cover(key, _avatar, _pathAvatar, "-av", AvatarTarget, AvatarTarget, 0f);

    public void Register(string key, string path, CoverSlot slot)
    {
        switch (slot)
        {
            case CoverSlot.Small: SetPath(key, path, _pathSm, _sm); break;
            case CoverSlot.Large:
                SetPath(key, path, _pathLg, _lg);
                SetPath(key, path, _pathMd, _md);
                break;
            case CoverSlot.Avatar: SetPath(key, path, _pathAvatar, _avatar); break;
        }
    }

    
    public (Color Top, Color Bottom)? Palette(string key)
    {
        if (key.Length == 0) return null;
        bool hasHandle = false;
        if (TryPalette(_lg, key, out var palette)) return palette;
        hasHandle |= _lg.ContainsKey(key);
        if (TryPalette(_md, key, out palette)) return palette;
        hasHandle |= _md.ContainsKey(key);
        if (TryPalette(_sm, key, out palette)) return palette;
        hasHandle |= _sm.ContainsKey(key);
        if (hasHandle) return null;

        if (EnsureHandle(key, _md, _pathMd, "-md", MdTarget, MdTarget, LgCornerRatio, out var handle)
            || EnsureHandle(key, _sm, _pathSm, "-sm", SmTarget, SmTarget, SmCornerRatio, out handle)
            || EnsureHandle(key, _lg, _pathLg, "-lg", LgTarget, LgTarget, LgCornerRatio, out handle))
            return _store.TryGetPalette(handle, out var top, out var bottom) ? (top, bottom) : null;
        return null;
    }

    private bool TryPalette(Dictionary<string, ImageHandle> handles, string key,
        out (Color Top, Color Bottom)? palette)
    {
        if (handles.TryGetValue(key, out var handle)
            && _store.TryGetPalette(handle, out var top, out var bottom))
        {
            palette = (top, bottom);
            return true;
        }
        palette = null;
        return false;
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
        if (handles.TryGetValue(key, out handle))
        {
            if (_store.State(handle) == ImageState.Failed
                && paths.TryGetValue(key, out string? mapped)
                && !File.Exists(mapped))
            {
                _store.Release(handle);
                handles.Remove(key);
                paths.Remove(key);
                handle = default;
                return false;
            }
            return true;
        }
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
