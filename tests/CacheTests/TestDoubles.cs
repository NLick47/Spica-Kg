using System;
using Spica.Abstractions;

namespace SpicaKg.App
{
    public enum CoverSlot { Small, Large, Avatar }
}

internal sealed class DummyRenderBackend : IRenderBackend
{
    public BackendCaps Caps => BackendCaps.Standard;
    public string Name => "dummy";
    public string? LastError => null;
    public bool SupportsStencil => false;
    public bool SupportsShaderBlur => false;

    public TextureHandle CreateTexture(int width, int height, bool renderTarget = false) => new(1);
    public void DestroyTexture(TextureHandle texture) { }
    public void UpdateTexture(TextureHandle texture, int x, int y, int width, int height,
        ReadOnlySpan<byte> pixels, int pitch) { }
    public bool DrawGeometry(TextureHandle texture, ReadOnlySpan<Vertex> vertices,
        ReadOnlySpan<int> indices, Rect? clip) => true;
    public void BeginFrame(in Color clear) { }
    public void EndFrame() { }
    public bool ReadPixels(in Rect rect, Span<byte> pixels, out int width, out int height)
    {
        width = 0;
        height = 0;
        return false;
    }
    public bool Capture(string path, int width, int height) => false;
    public void Dispose() { }
}
