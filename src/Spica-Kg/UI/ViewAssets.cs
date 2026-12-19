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
    // 列表卡片只按实际显示尺寸解码，避免大尺寸封面占满图集预算导致反复回收/解码闪烁
    private const int MdTarget = 320;
    private const int SmTarget = 128;
    private const int AvatarTarget = 96;

    private readonly ImageStore _store;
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

    // 隐藏主窗口时释放最近一帧没有用到的封面句柄：只留当前屏幕热集合，路径缓存保留，下次出现时再按需解码。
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

    // 按显示角色解析封面，返回绘制用的图集矩形；pathKnown 表示对应档位的文件路径是否已就绪
    public AtlasRect? ResolveCover(string key, CoverRole role, out bool pathKnown)
    {
        pathKnown = false;
        if (key.Length == 0) return null;
        switch (role)
        {
            case CoverRole.Avatar:
                pathKnown = _pathAvatar.ContainsKey(key);
                return Avatar(key);
            case CoverRole.Thumb:
                pathKnown = _pathSm.ContainsKey(key);
                return CoverSm(key);
            case CoverRole.Card:
                pathKnown = _pathMd.ContainsKey(key);
                return CoverMd(key);
            case CoverRole.Hero:
                pathKnown = _pathLg.ContainsKey(key);
                return CoverLg(key);
            default:
                return null;
        }
    }

    private AtlasRect? CoverLg(string key)
        => Cover(key, _lg, _pathLg, "-lg", LgTarget, LgTarget, LgCornerRatio);

    private AtlasRect? CoverMd(string key)
        => Cover(key, _md, _pathMd, "-md", MdTarget, MdTarget, LgCornerRatio);

    private AtlasRect? CoverSm(string key)
        => Cover(key, _sm, _pathSm, "-sm", SmTarget, SmTarget, SmCornerRatio);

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

    public float CoverLgCornerRatio(string key)
    {
        if (key.Length > 0 && _lg.TryGetValue(key, out var handle)) return _store.CornerRatio(handle);
        return LgCornerRatio;
    }

    private AtlasRect? Avatar(string key)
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
        // 已有解码句柄时直接复用它的调色板，不再另外申请大尺寸解码
        bool hasHandle = false;
        if (TryPalette(_lg, key, out var palette)) return palette;
        hasHandle |= _lg.ContainsKey(key);
        if (TryPalette(_md, key, out palette)) return palette;
        hasHandle |= _md.ContainsKey(key);
        if (TryPalette(_sm, key, out palette)) return palette;
        hasHandle |= _sm.ContainsKey(key);
        if (hasHandle) return null;

        // 首次取色按最小可用档位解码，避免只为取色就占用一张 512 封面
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
