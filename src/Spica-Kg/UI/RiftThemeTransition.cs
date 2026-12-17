using System;
using Spica.Abstractions;
using Spica.Render;
using Spica.Runtime;

namespace SpicaKg.UI;

// 主题切换撕裂过渡：从点击位置起裂，一道锯齿光缝把旧画面撕开露出新主题，随后扩张成冲击波吞没全屏
internal sealed class RiftThemeTransition : IFrameTransition
{
    // 三个阶段：起裂（细缝冲出）、撕开（裂口变宽、分叉闪现）、冲击波吞没；结束后残留闪电再慢慢消散
    internal const float CrackEnd = 0.20f;
    internal const float TearEnd = 0.62f;
    internal const float LingerRatio = 1.25f;
    internal const int Slices = 128;
    internal const int BranchCount = 5;
    internal const int BranchSegments = 10;
    internal const int MaxBolts = 64;
    private const int BurstSegments = 32;
    private const int MaxBoltPoints = 10;
    private const int MaxBoltPaths = 160;
    private const int MaxBoltStorage = 768;
    private const int HeroCount = 4;
    private const int MicroCount = 28;
    private const int SparkCount = 16;

    private const int MaxLightVerts = Slices * 8 + BranchCount * (BranchSegments + 1) * 5
        + BurstSegments + 1 + MaxBolts * MaxBoltPoints * 5;
    private const int MaxLightIndices = Slices * 24 + BranchCount * BranchSegments * 18
        + BurstSegments * 3 + MaxBolts * MaxBoltPoints * 18;

    private static readonly int[] BranchSlice = { 8, 18, 28, 100, 110 };
    private static readonly float[] BranchTurn = { 0.38f, -0.30f, 0.48f, -0.42f, 0.28f };
    private static readonly float[] BranchLength = { 0.140f, 0.100f, 0.120f, 0.095f, 0.085f };
    private static readonly float[] BranchZig = { 4.5f, 5.5f, 4f, 5f, 3.5f };
    private static readonly float[] BranchCurve = { 0.10f, -0.12f, 0.08f, -0.10f, 0.12f };
    private static readonly float[] HeroAlong = { 0.22f, 0.46f, 0.66f, 0.36f };
    private static readonly float[] HeroSide = { 0.08f, 0.26f, 0.16f, 0.38f };
    private static readonly float[] HeroAngle = { 0.20f, -0.38f, 0.45f, -0.12f };
    private static readonly float[] HeroLength = { 0.26f, 0.22f, 0.18f, 0.15f };

    private struct WipeLight
    {
        public float InnerWidth;
        public float InnerAlpha;
        public float OuterWidth;
        public float OuterAlpha;
        public float CoreHalf;
        public float CoreAlpha;
        public float CoreMix;
        public float JagAmp;
        public float RingGap;
        public float RingWidth;
        public float RingAlpha;
        public float RingMix;
        public float BurstRadius;
        public float BurstAlpha;
        public float BranchAlpha;
    }

    private readonly FrameSnapshot _snapshot = new();
    private float _viewportW;
    private float _viewportH;
    private float _originX;
    private float _originY;
    private float _axisX;
    private float _axisY;
    private float _requestDirX;
    private float _requestDirY;
    private double _startAt;
    private float _duration;
    private bool _active;

    private readonly float[] _bx = new float[Slices];
    private readonly float[] _by = new float[Slices];
    private readonly float[] _nx = new float[Slices];
    private readonly float[] _ny = new float[Slices];
    private readonly float[] _px = new float[Slices];
    private readonly float[] _py = new float[Slices];
    private readonly Vertex[] _snapshotVerts = new Vertex[Slices * 2];
    private readonly int[] _snapshotIndices = new int[Slices * 6];
    private readonly Vertex[] _lightVerts = new Vertex[MaxLightVerts];
    private readonly int[] _lightIndices = new int[MaxLightIndices];
    private readonly float[] _boltX = new float[MaxBoltStorage];
    private readonly float[] _boltY = new float[MaxBoltStorage];
    private readonly int[] _pathStart = new int[MaxBoltPaths];
    private readonly int[] _pathCount = new int[MaxBoltPaths];
    private readonly int[] _boltPathBase = new int[MaxBolts];
    private readonly int[] _boltVariants = new int[MaxBolts];
    private readonly int[] _boltKind = new int[MaxBolts];
    private readonly int[] _boltHero = new int[MaxBolts];
    private readonly float[] _boltWeight = new float[MaxBolts];
    private readonly float[] _boltPhase = new float[MaxBolts];
    private readonly float[] _boltDelay = new float[MaxBolts];
    private int _bolts;
    private int _paths;
    private int _points;
    private bool _targetDark;

    public RiftThemeTransition(float duration, float originX, float originY,
        float directionX = 0f, float directionY = 0f, bool targetDark = true)
    {
        _duration = duration;
        _originX = originX;
        _originY = originY;
        _requestDirX = directionX;
        _requestDirY = directionY;
        _targetDark = targetDark;
    }

    public bool Active => _active;

    public double EndAt => _startAt + _duration * (1f + LingerRatio);

    public bool Capture(IRenderBackend backend, in Rect viewport, int pixelWidth, int pixelHeight, double now)
    {
        if (backend is null || viewport.W <= 0f || viewport.H <= 0f || _duration <= 0f) return false;
        if (!_snapshot.Capture(backend, viewport, pixelWidth, pixelHeight))
        {
            _active = false;
            return false;
        }
        _viewportW = viewport.W;
        _viewportH = viewport.H;
        if (_originX < 0f || _originY < 0f)
        {
            _originX = viewport.W * 0.5f;
            _originY = viewport.H * 0.5f;
        }
        float dirLen = MathF.Sqrt(_requestDirX * _requestDirX + _requestDirY * _requestDirY);
        if (dirLen > 0.0001f)
        {
            _axisX = _requestDirX / dirLen;
            _axisY = _requestDirY / dirLen;
        }
        else
        {
            // 未指定方向时默认朝视口中心撕开
            float dx = viewport.W * 0.5f - _originX;
            float dy = viewport.H * 0.5f - _originY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.001f)
            {
                _axisX = 0.70710678f;
                _axisY = 0.70710678f;
            }
            else
            {
                _axisX = dx / len;
                _axisY = dy / len;
            }
        }
        _startAt = now;
        BuildBolts(viewport.W, viewport.H);
        _active = true;
        return true;
    }

    public void Draw(GeometryRenderer renderer, float viewportW, float viewportH, in Color accent, double now)
    {
        if (!_active) return;
        if (MathF.Abs(viewportW - _viewportW) > 0.5f || MathF.Abs(viewportH - _viewportH) > 0.5f)
        {
            Stop();
            return;
        }
        double elapsed = now - _startAt;
        float tailSeconds = _duration * LingerRatio;
        float tailT = tailSeconds <= 0f ? 1f : (float)((elapsed - _duration) / tailSeconds);
        if (tailT >= 1f)
        {
            Stop();
            return;
        }
        if (elapsed < 0) elapsed = 0;
        float t = _duration <= 0f ? 1f : (float)(elapsed / _duration);
        bool mainDone = t >= 1f;
        if (mainDone)
        {
            // 主撕裂结束即可释放旧画面快照，只留残电层继续消散
            if (_snapshot.Valid) _snapshot.Release();
            t = 1f;
        }
        else if (!_snapshot.Valid) return;

        float extent = 0f;
        bool hasShape = false;
        WipeLight light = default;
        if (!mainDone)
        {
            extent = Extent(viewportW, viewportH);
            Shape(t, extent, out float halfLength, out float halfWidth, out float exponent);
            light = Light(t);
            hasShape = halfLength > 0.02f && halfWidth > 0.02f;
            if (hasShape) BuildBoundary(halfLength, halfWidth, exponent, light.JagAmp);
            DrawOldScene(renderer, viewportW, viewportH, hasShape, Zoom(t));
        }
        DrawLights(renderer, t, tailT, elapsed, extent, accent, light, hasShape, mainDone);
    }

    // 裂口半长、半宽与超椭圆指数：先拉成细长尖梭，再撕宽，最后撑圆
    internal static void Shape(float t, float extent,
        out float halfLength, out float halfWidth, out float exponent)
    {
        if (t <= 0f)
        {
            halfLength = 0f;
            halfWidth = 0f;
            exponent = 1.42f;
            return;
        }
        if (t >= 1f)
        {
            halfLength = extent * 1.02f;
            halfWidth = extent * 1.02f;
            exponent = 2f;
            return;
        }
        if (t < CrackEnd)
        {
            float u = t / CrackEnd;
            halfLength = extent * 0.55f * Ease.OutCubic(u);
            halfWidth = 1.2f + 1.6f * u;
            exponent = 1.42f;
            return;
        }
        if (t < TearEnd)
        {
            float v = (t - CrackEnd) / (TearEnd - CrackEnd);
            float wide = Ease.OutQuad(v);
            halfLength = extent * (0.55f + 0.23f * wide);
            halfWidth = 2.8f + (extent * 0.42f - 2.8f) * wide;
            exponent = 1.42f + 0.48f * v;
            return;
        }
        float s = (t - TearEnd) / (1f - TearEnd);
        float wave = Ease.InCubic(s);
        halfLength = extent * (0.78f + 0.24f * wave);
        halfWidth = extent * (0.42f + 0.60f * wave);
        exponent = 1.90f + 0.10f * s;
    }

    // 起手瞬间旧画面被压进 1.5% 再回弹，只缩快照不动布局
    internal static float Zoom(float t)
    {
        const float PulseEnd = 0.24f;
        if (t <= 0f) return 1.015f;
        if (t >= PulseEnd) return 1f;
        return 1f + 0.015f * (1f - Ease.OutCubic(t / PulseEnd));
    }

    private static float BranchEnvelope(float t)
    {
        if (t <= 0.12f || t >= 0.38f) return 0f;
        float appear = Ease.SmoothStep(MathF.Min(1f, (t - 0.12f) / 0.04f));
        float fade = 1f - Ease.SmoothStep(Clamp01((t - 0.27f) / 0.10f));
        return appear * fade;
    }

    private static WipeLight Light(float t)
    {
        if (t < CrackEnd)
        {
            float u = t / CrackEnd;
            return new WipeLight
            {
                InnerWidth = 16f + 18f * u,
                InnerAlpha = 0.24f + 0.12f * u,
                OuterWidth = 14f + 18f * u,
                OuterAlpha = 0.45f + 0.18f * u,
                CoreHalf = 1.25f + 0.85f * u,
                CoreAlpha = 1f,
                CoreMix = 0.90f,
                JagAmp = 3f + 5f * u,
                BurstRadius = 20f + 84f * u,
                BurstAlpha = 0.95f * MathF.Pow(1f - u, 1.4f),
                BranchAlpha = BranchEnvelope(t),
            };
        }
        if (t < TearEnd)
        {
            float v = (t - CrackEnd) / (TearEnd - CrackEnd);
            return new WipeLight
            {
                InnerWidth = 34f + 44f * v,
                InnerAlpha = 0.36f + 0.10f * v,
                OuterWidth = 32f + 30f * v,
                OuterAlpha = 0.63f + 0.05f * v,
                CoreHalf = 2.1f + 0.25f * v,
                CoreAlpha = 1f,
                CoreMix = 0.90f,
                JagAmp = 8f + 15f * v,
                RingGap = 46f + 26f * v,
                RingWidth = 8f + 4f * v,
                RingAlpha = 0.40f * v,
                RingMix = 0.72f,
                BranchAlpha = BranchEnvelope(t),
            };
        }
        float s = (t - TearEnd) / (1f - TearEnd);
        float rest = 1f - s;
        return new WipeLight
        {
            InnerWidth = 78f - 46f * s,
            InnerAlpha = 0.46f * (1f - 0.35f * s),
            OuterWidth = 62f + 18f * s,
            OuterAlpha = 0.68f * (1f - 0.45f * s),
            CoreHalf = 2.35f - 0.30f * s,
            CoreAlpha = 1f - 0.04f * s,
            CoreMix = 0.90f,
            JagAmp = 23f - 14f * s,
            RingGap = 72f + 46f * s,
            RingWidth = 12f - 4f * s,
            RingAlpha = 0.40f * rest * MathF.Sqrt(rest),
            RingMix = 0.72f,
        };
    }

    private float Extent(float w, float h)
    {
        float max = 0f;
        float d = _originX * _originX + _originY * _originY;
        if (d > max) max = d;
        d = (w - _originX) * (w - _originX) + _originY * _originY;
        if (d > max) max = d;
        d = _originX * _originX + (h - _originY) * (h - _originY);
        if (d > max) max = d;
        d = (w - _originX) * (w - _originX) + (h - _originY) * (h - _originY);
        if (d > max) max = d;
        return MathF.Sqrt(max);
    }

    private static float Clamp01(float t) => t < 0f ? 0f : (t > 1f ? 1f : t);

    private void BuildBoundary(float a, float b, float exponent, float jagAmp)
    {
        float ex = 2f / exponent;
        const float Tau = MathF.PI * 2f;
        for (int i = 0; i < Slices; i++)
        {
            float psi = i * (Tau / Slices);
            float c = MathF.Cos(psi);
            float s = MathF.Sin(psi);
            float u = a * MathF.Sign(c) * MathF.Pow(MathF.Abs(c), ex);
            float v = b * MathF.Sign(s) * MathF.Pow(MathF.Abs(s), ex);
            _bx[i] = _originX + _axisX * u - _axisY * v;
            _by[i] = _originY + _axisY * u + _axisX * v;
        }
        for (int i = 0; i < Slices; i++)
        {
            int prev = i == 0 ? Slices - 1 : i - 1;
            int next = i == Slices - 1 ? 0 : i + 1;
            float tx = _bx[next] - _bx[prev];
            float ty = _by[next] - _by[prev];
            float len = MathF.Sqrt(tx * tx + ty * ty);
            float nx, ny;
            if (len < 0.0001f)
            {
                float rx = _bx[i] - _originX;
                float ry = _by[i] - _originY;
                float rl = MathF.Sqrt(rx * rx + ry * ry);
                if (rl < 0.0001f)
                {
                    nx = 1f;
                    ny = 0f;
                }
                else
                {
                    nx = rx / rl;
                    ny = ry / rl;
                }
            }
            else
            {
                nx = -ty / len;
                ny = tx / len;
                float rx = _bx[i] - _originX;
                float ry = _by[i] - _originY;
                if (nx * rx + ny * ry < 0f)
                {
                    nx = -nx;
                    ny = -ny;
                }
            }
            _nx[i] = nx;
            _ny[i] = ny;
        }
        // 沿外法线只向外拉毛刺，裂口不会自交；靠近触点时按半径限幅
        for (int i = 0; i < Slices; i++)
        {
            float rx = _bx[i] - _originX;
            float ry = _by[i] - _originY;
            float r = MathF.Sqrt(rx * rx + ry * ry);
            float jag = jagAmp * BoundaryNoise(i);
            float lim = r * 0.45f;
            if (jag > lim) jag = lim;
            _px[i] = _bx[i] + _nx[i] * jag;
            _py[i] = _by[i] + _ny[i] * jag;
        }
    }

    private static float BoundaryNoise(int i)
    {
        float a = Hash01(i, 17);
        float b = Hash01((i >> 1) + 31, 53);
        float raw = 0.62f * a + 0.38f * b;
        return raw * raw;
    }

    private static float Hash01(int i, int salt)
    {
        unchecked
        {
            uint h = (uint)(i * 374761393 + salt * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 1023u) * (1f / 1023f);
        }
    }

    private void DrawOldScene(GeometryRenderer renderer, float w, float h, bool hasShape, float zoom)
    {
        bool flipU = renderer.Caps.FlipU;
        bool flipV = renderer.Caps.FlipV;
        float u0 = 0.5f / _snapshot.Width, u1 = 1f - 0.5f / _snapshot.Width;
        float v0 = 0.5f / _snapshot.Height, v1 = 1f - 0.5f / _snapshot.Height;
        if (flipU) (u0, u1) = (u1, u0);
        if (flipV) (v0, v1) = (v1, v0);

        float cx = w * 0.5f, cy = h * 0.5f;

        if (!hasShape)
        {
            Span<Vertex> input = stackalloc Vertex[4];
            input[0] = SnapshotVertex(0f, 0f, w, h, u0, u1, v0, v1, zoom, cx, cy);
            input[1] = SnapshotVertex(w, 0f, w, h, u0, u1, v0, v1, zoom, cx, cy);
            input[2] = SnapshotVertex(w, h, w, h, u0, u1, v0, v1, zoom, cx, cy);
            input[3] = SnapshotVertex(0f, h, w, h, u0, u1, v0, v1, zoom, cx, cy);
            Span<int> indices = stackalloc int[6];
            indices[0] = 0;
            indices[1] = 1;
            indices[2] = 2;
            indices[3] = 0;
            indices[4] = 2;
            indices[5] = 3;
            renderer.SubmitOverlay(_snapshot.Texture, input, indices);
            return;
        }

        // 旧画面只画裂口外侧：边界点与沿径向推远的外圈点连成扇环，盖住整个视口
        float outerSpan = w + h + 2f;
        int vc = 0, ic = 0;
        for (int i = 0; i < Slices; i++)
        {
            float px = _px[i];
            float py = _py[i];
            AppendSnapshotPoint(ref vc, px, py, w, h, u0, u1, v0, v1, zoom, cx, cy);
            float rx = px - _originX;
            float ry = py - _originY;
            float r = MathF.Sqrt(rx * rx + ry * ry);
            float dx = r > 0.0001f ? rx / r : 1f;
            float dy = r > 0.0001f ? ry / r : 0f;
            AppendSnapshotPoint(ref vc, px + dx * outerSpan, py + dy * outerSpan,
                w, h, u0, u1, v0, v1, zoom, cx, cy);
        }
        for (int i = 0; i < Slices; i++)
        {
            int next = i == Slices - 1 ? 0 : i + 1;
            int a = i * 2;
            int b = a + 1;
            int c = next * 2 + 1;
            int d = next * 2;
            _snapshotIndices[ic++] = a;
            _snapshotIndices[ic++] = b;
            _snapshotIndices[ic++] = c;
            _snapshotIndices[ic++] = a;
            _snapshotIndices[ic++] = c;
            _snapshotIndices[ic++] = d;
        }
        renderer.SubmitOverlay(_snapshot.Texture, _snapshotVerts.AsSpan(0, vc), _snapshotIndices.AsSpan(0, ic));
    }

    private void AppendSnapshotPoint(ref int vc, float x, float y, float w, float h,
        float u0, float u1, float v0, float v1, float zoom, float cx, float cy)
    {
        _snapshotVerts[vc++] = SnapshotVertex(x, y, w, h, u0, u1, v0, v1, zoom, cx, cy);
    }

    private static Vertex SnapshotVertex(float x, float y, float w, float h,
        float u0, float u1, float v0, float v1, float zoom, float cx, float cy)
    {
        float u = u0 + (u1 - u0) * (x / w);
        float v = v0 + (v1 - v0) * (y / h);
        return new Vertex
        {
            X = cx + (x - cx) * zoom,
            Y = cy + (y - cy) * zoom,
            R = 1f, G = 1f, B = 1f, A = 1f,
            U = u, V = v,
        };
    }

    private void DrawLights(GeometryRenderer renderer, float t, float tailT, double elapsed, float extent,
        in Color accent, in WipeLight light, bool hasShape, bool mainDone)
    {
        int vc = 0, ic = 0;
        float u = renderer.WhiteU;
        float v = renderer.WhiteV;

        if (!mainDone && hasShape)
        {
            var inner = Color.Lerp(accent, Color.White, 0.18f);
            var glow = accent;
            var core = Color.Lerp(accent, Color.White, light.CoreMix);
            var ring = Color.Lerp(accent, Color.White, light.RingMix);

            AppendBoundaryBand(0f, light.OuterWidth,
                glow.WithAlpha(light.OuterAlpha), glow.WithAlpha(0f), u, v, ref vc, ref ic);
            AppendBoundaryBand(-light.InnerWidth, 0f,
                inner.WithAlpha(0f), inner.WithAlpha(light.InnerAlpha), u, v, ref vc, ref ic);
            if (light.RingAlpha > 0.002f)
            {
                AppendBoundaryBand(light.RingGap, light.RingGap + light.RingWidth,
                    ring.WithAlpha(light.RingAlpha), ring.WithAlpha(0f), u, v, ref vc, ref ic);
            }
            AppendBoundaryBand(-light.CoreHalf, light.CoreHalf,
                core.WithAlpha(light.CoreAlpha), core.WithAlpha(light.CoreAlpha), u, v, ref vc, ref ic);

            if (light.BranchAlpha > 0.002f)
                AppendBranches(t, extent, accent, light, u, v, ref vc, ref ic);
        }

        if (!mainDone && light.BurstAlpha > 0.002f)
            AppendBurst(accent, light, u, v, ref vc, ref ic);

        AppendResidual(t, tailT, elapsed, accent, mainDone, u, v, ref vc, ref ic);

        if (vc > 0)
            renderer.SubmitOverlay(renderer.Atlas.Texture, _lightVerts.AsSpan(0, vc), _lightIndices.AsSpan(0, ic));
    }

    private void AppendBoundaryBand(float d0, float d1, in Color c0, in Color c1,
        float u, float v, ref int vc, ref int ic)
    {
        c0.ToFloats(out float r0, out float g0, out float b0, out float a0);
        c1.ToFloats(out float r1, out float g1, out float b1, out float a1);
        int baseV = vc;
        for (int i = 0; i < Slices; i++)
        {
            float nx = _nx[i], ny = _ny[i], px = _px[i], py = _py[i];
            _lightVerts[vc++] = new Vertex
            {
                X = px + nx * d0, Y = py + ny * d0,
                R = r0, G = g0, B = b0, A = a0, U = u, V = v,
            };
            _lightVerts[vc++] = new Vertex
            {
                X = px + nx * d1, Y = py + ny * d1,
                R = r1, G = g1, B = b1, A = a1, U = u, V = v,
            };
        }
        for (int i = 0; i < Slices; i++)
        {
            int a = baseV + i * 2;
            int b = baseV + (i == Slices - 1 ? 0 : (i + 1) * 2);
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = b + 1;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = b + 1;
            _lightIndices[ic++] = b;
        }
    }

    private void AppendBranches(float t, float extent, in Color accent,
        in WipeLight light, float u, float v, ref int vc, ref int ic)
    {
        Span<float> xs = stackalloc float[BranchSegments + 1];
        Span<float> ys = stackalloc float[BranchSegments + 1];
        var branchGlow = accent.WithAlpha(0.36f * light.BranchAlpha);
        var branchCore = Color.Lerp(accent, Color.White, 0.92f).WithAlpha(0.92f * light.BranchAlpha);
        for (int k = 0; k < BranchCount; k++)
        {
            float grow = Ease.OutCubic(Clamp01((t - 0.125f - k * 0.012f) / 0.07f));
            if (grow <= 0.01f) continue;

            int slice = BranchSlice[k];
            float nx = _nx[slice], ny = _ny[slice];
            float turn = BranchTurn[k];
            float ca = MathF.Cos(turn), sa = MathF.Sin(turn);
            float dx = nx * ca - ny * sa;
            float dy = ny * ca + nx * sa;
            float qx = -dy, qy = dx;
            float sx = _px[slice] + nx * 1.5f;
            float sy = _py[slice] + ny * 1.5f;
            float full = BranchLength[k] * extent * grow;
            float zigAmp = BranchZig[k] * (0.45f + 0.55f * grow);
            for (int j = 0; j <= BranchSegments; j++)
            {
                float f = j / (float)BranchSegments;
                float dist = full * f;
                float curve = BranchCurve[k] * full * f * f;
                float zig = 0f;
                if (j > 0 && j < BranchSegments)
                    zig = (Hash01(k * 37 + j * 11, 97) - 0.5f) * 2f * zigAmp * MathF.Sqrt(f);
                xs[j] = sx + dx * dist + qx * (curve + zig);
                ys[j] = sy + dy * dist + qy * (curve + zig);
            }
            AppendBranchGlow(xs, ys, 5f + 3f * grow, branchGlow, u, v, ref vc, ref ic);
            AppendBranchCore(xs, ys, 0.8f + 0.25f * grow, branchCore, u, v, ref vc, ref ic);
        }
    }

    private void AppendBranchGlow(ReadOnlySpan<float> xs, ReadOnlySpan<float> ys, float width,
        in Color color, float u, float v, ref int vc, ref int ic)
    {
        int count = xs.Length;
        int baseV = vc;
        var edge = color.WithAlpha(0f);
        color.ToFloats(out float cr, out float cg, out float cb, out float ca);
        edge.ToFloats(out float er, out float eg, out float eb, out float ea);
        float nx = 0f, ny = 1f;
        for (int j = 0; j < count; j++)
        {
            int prev = j == 0 ? 0 : j - 1;
            int next = j == count - 1 ? j : j + 1;
            float tx = xs[next] - xs[prev];
            float ty = ys[next] - ys[prev];
            float len = MathF.Sqrt(tx * tx + ty * ty);
            if (len > 0.0001f)
            {
                nx = -ty / len;
                ny = tx / len;
            }
            float px = xs[j], py = ys[j];
            _lightVerts[vc++] = new Vertex
            {
                X = px - nx * width, Y = py - ny * width,
                R = er, G = eg, B = eb, A = ea, U = u, V = v,
            };
            _lightVerts[vc++] = new Vertex
            {
                X = px, Y = py, R = cr, G = cg, B = cb, A = ca, U = u, V = v,
            };
            _lightVerts[vc++] = new Vertex
            {
                X = px + nx * width, Y = py + ny * width,
                R = er, G = eg, B = eb, A = ea, U = u, V = v,
            };
        }
        for (int j = 0; j < count - 1; j++)
        {
            int a = baseV + j * 3;
            int b = a + 3;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = b + 1;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = b + 1;
            _lightIndices[ic++] = b;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = a + 2;
            _lightIndices[ic++] = b + 2;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = b + 2;
            _lightIndices[ic++] = b + 1;
        }
    }

    private void AppendBranchCore(ReadOnlySpan<float> xs, ReadOnlySpan<float> ys, float half,
        in Color color, float u, float v, ref int vc, ref int ic)
    {
        int count = xs.Length;
        int baseV = vc;
        color.ToFloats(out float cr, out float cg, out float cb, out float ca);
        float nx = 0f, ny = 1f;
        for (int j = 0; j < count; j++)
        {
            int prev = j == 0 ? 0 : j - 1;
            int next = j == count - 1 ? j : j + 1;
            float tx = xs[next] - xs[prev];
            float ty = ys[next] - ys[prev];
            float len = MathF.Sqrt(tx * tx + ty * ty);
            if (len > 0.0001f)
            {
                nx = -ty / len;
                ny = tx / len;
            }
            float px = xs[j], py = ys[j];
            _lightVerts[vc++] = new Vertex
            {
                X = px - nx * half, Y = py - ny * half,
                R = cr, G = cg, B = cb, A = ca, U = u, V = v,
            };
            _lightVerts[vc++] = new Vertex
            {
                X = px + nx * half, Y = py + ny * half,
                R = cr, G = cg, B = cb, A = ca, U = u, V = v,
            };
        }
        for (int j = 0; j < count - 1; j++)
        {
            int a = baseV + j * 2;
            int b = a + 2;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = b + 1;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = b + 1;
            _lightIndices[ic++] = b;
        }
    }

    private void AppendBurst(in Color accent, in WipeLight light, float u, float v, ref int vc, ref int ic)
    {
        const float Tau = MathF.PI * 2f;
        int center = vc;
        var hot = Color.Lerp(accent, Color.White, 0.55f);
        hot.ToFloats(out float hr, out float hg, out float hb, out _);
        _lightVerts[vc++] = new Vertex
        {
            X = _originX, Y = _originY,
            R = hr, G = hg, B = hb, A = light.BurstAlpha, U = u, V = v,
        };
        int ringStart = vc;
        var edge = hot.WithAlpha(0f);
        edge.ToFloats(out float er, out float eg, out float eb, out float ea);
        float radius = light.BurstRadius;
        for (int i = 0; i < BurstSegments; i++)
        {
            float ang = i * (Tau / BurstSegments);
            _lightVerts[vc++] = new Vertex
            {
                X = _originX + MathF.Cos(ang) * radius,
                Y = _originY + MathF.Sin(ang) * radius,
                R = er, G = eg, B = eb, A = ea, U = u, V = v,
            };
        }
        for (int i = 0; i < BurstSegments; i++)
        {
            int a = ringStart + i;
            int b = ringStart + (i + 1) % BurstSegments;
            _lightIndices[ic++] = center;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = b;
        }
    }

    private float RayExit(float w, float h)
    {
        float t = float.MaxValue;
        if (_axisX > 0.0001f) t = MathF.Min(t, (w - _originX) / _axisX);
        else if (_axisX < -0.0001f) t = MathF.Min(t, -_originX / _axisX);
        if (_axisY > 0.0001f) t = MathF.Min(t, (h - _originY) / _axisY);
        else if (_axisY < -0.0001f) t = MathF.Min(t, -_originY / _axisY);
        return t == float.MaxValue ? 0f : MathF.Max(0f, t);
    }

    private static void Rotate(float x, float y, float angle, out float rx, out float ry)
    {
        float c = MathF.Cos(angle);
        float s = MathF.Sin(angle);
        rx = x * c - y * s;
        ry = y * c + x * s;
    }

    private static float StrikeFlash(float x)
    {
        if (x <= 0f) return 0f;
        const float Attack = 0.010f;
        if (x < Attack) return x / Attack;
        return MathF.Exp(-(x - Attack) * 34f);
    }

    // 残电层：几道带分叉的主角闪电 + 一片细小电弧和火星；主角闪电会复闪并带电流脉冲，消散时从末梢烧尽、主干碎裂
    private void BuildBolts(float w, float h)
    {
        _bolts = 0;
        _paths = 0;
        _points = 0;
        float minDim = MathF.Min(w, h);
        if (minDim < 40f) return;
        float exit = RayExit(w, h);
        float perpX = -_axisY;
        float perpY = _axisX;

        for (int hi = 0; hi < HeroCount; hi++)
        {
            float sx = _originX + _axisX * (exit * HeroAlong[hi]) + perpX * (minDim * HeroSide[hi]);
            float sy = _originY + _axisY * (exit * HeroAlong[hi]) + perpY * (minDim * HeroSide[hi]);
            sx = Math.Clamp(sx, w * 0.10f, w * 0.90f);
            sy = Math.Clamp(sy, h * 0.12f, h * 0.88f);
            Rotate(_axisX, _axisY, HeroAngle[hi], out float dx, out float dy);
            float len = minDim * HeroLength[hi];

            int mainPaths = _paths;
            for (int v = 0; v < 3; v++)
            {
                int seed = 1000 + hi * 97 + v * 37;
                AddBoltPath(sx, sy, dx, dy, len * (v == 1 ? 1.04f : 1f), 10, len * 0.070f, seed);
            }
            AddBoltGroup(0, hi, mainPaths, 3, 1f, Hash01(hi * 17 + 5, 947), 0f);

            for (int fi = 0; fi < 2; fi++)
            {
                int attach = fi == 0 ? 3 : 6;
                float forkLen = len * (fi == 0 ? 0.46f : 0.36f);
                int forkPaths = _paths;
                for (int v = 0; v < 3; v++)
                {
                    float turn = (fi == 0 ? 1f : -1f) * (0.56f + 0.16f * Hash01(hi * 31 + fi * 7 + v * 13, 967));
                    Rotate(dx, dy, turn + (v - 1) * 0.08f, out float fdx, out float fdy);
                    int parent = mainPaths + v;
                    int parentStart = _pathStart[parent];
                    float rootX = _boltX[parentStart + attach];
                    float rootY = _boltY[parentStart + attach];
                    int seed = 2000 + hi * 131 + fi * 53 + v * 29;
                    AddBoltPath(rootX, rootY, fdx, fdy, forkLen * (v == 1 ? 1.08f : 1f), 5,
                        forkLen * 0.14f, seed);
                }
                float delay = 0.018f + (attach / 9f) * 0.05f;
                AddBoltGroup(1, hi, forkPaths, 3, fi == 0 ? 0.60f : 0.52f,
                    Hash01(hi * 41 + fi * 23, 977), delay);
            }
        }

        const int Cols = 5;
        const int Rows = 6;
        float cellW = w / Cols;
        float cellH = h / Rows;
        int made = 0;
        for (int cell = 0; cell < Cols * Rows && made < MicroCount; cell++)
        {
            if (cell == 9 || cell == 23) continue;
            int col = cell % Cols;
            int row = cell / Cols;
            float jx = Hash01(cell * 13 + 3, 307);
            float jy = Hash01(cell * 29 + 7, 331);
            float angle = Hash01(cell * 17 + 9, 353) * MathF.PI * 2f;
            float lenRnd = Hash01(cell * 11 + 5, 379);
            float countRnd = Hash01(cell * 19 + 1, 401);
            float weightRnd = Hash01(cell * 23 + 13, 419);
            float ampRnd = Hash01(cell * 31 + 2, 433);
            float x = (col + 0.12f + 0.76f * jx) * cellW;
            float y = (row + 0.12f + 0.76f * jy) * cellH;
            float dx = MathF.Cos(angle);
            float dy = MathF.Sin(angle);
            float length = minDim * (0.025f + 0.042f * lenRnd);
            int count = 4 + (countRnd > 0.55f ? 1 : 0);
            float amp = length * (0.28f + 0.18f * ampRnd);
            float weight = 0.36f + 0.22f * weightRnd;
            int pathBase = _paths;
            for (int v = 0; v < 2; v++)
            {
                int seed = 3000 + cell * 59 + v * 31;
                AddBoltPath(x, y, dx, dy, length * (v == 1 ? 0.94f : 1f), count, amp, seed);
            }
            AddBoltGroup(2, -1, pathBase, 2, weight, Hash01(cell * 43 + 3, 983), 0f);
            made++;
        }

        for (int cell = 0; cell < SparkCount; cell++)
        {
            int col = cell % 4;
            int row = cell / 4;
            float jx = Hash01(cell * 11 + 7, 431);
            float jy = Hash01(cell * 19 + 5, 443);
            float angle = Hash01(cell * 23 + 3, 457) * MathF.PI * 2f;
            float lenRnd = Hash01(cell * 29 + 1, 461);
            float weightRnd = Hash01(cell * 31 + 9, 463);
            float x = (col + 0.15f + 0.70f * jx) * (w * 0.25f);
            float y = (row + 0.15f + 0.70f * jy) * (h * 0.25f);
            float length = minDim * (0.007f + 0.012f * lenRnd);
            int pathBase = _paths;
            for (int v = 0; v < 2; v++)
            {
                float a = angle + (v - 0.5f) * 0.5f;
                AddBoltPath(x, y, MathF.Cos(a), MathF.Sin(a), length, 2, 0f, 4000 + cell * 47 + v * 19);
            }
            AddBoltGroup(3, -1, pathBase, 2, 0.40f + 0.18f * weightRnd, Hash01(cell * 37 + 5, 467), 0f);
        }
    }

    private void AddBoltPath(float startX, float startY, float dirX, float dirY, float length,
        int count, float amp, int seed)
    {
        if (_paths >= MaxBoltPaths || _points + count > MaxBoltStorage) return;
        int path = _paths++;
        _pathStart[path] = _points;
        _pathCount[path] = count;
        float nx = -dirY;
        float ny = dirX;
        for (int j = 0; j < count; j++)
        {
            float f = count <= 1 ? 0f : j / (float)(count - 1);
            float env = j == 0 ? 0f : MathF.Min(1f, j / 2f);
            float off = (Hash01(seed + j * 17, 211) - 0.5f) * 2f * amp * env;
            _boltX[_points + j] = startX + dirX * (length * f) + nx * off;
            _boltY[_points + j] = startY + dirY * (length * f) + ny * off;
        }
        _points += count;
    }

    private void AddBoltGroup(int kind, int hero, int pathBase, int variants,
        float weight, float phase, float delay)
    {
        if (_bolts >= MaxBolts) return;
        int b = _bolts++;
        _boltKind[b] = kind;
        _boltHero[b] = hero;
        _boltPathBase[b] = pathBase;
        _boltVariants[b] = variants;
        _boltWeight[b] = weight;
        _boltPhase[b] = phase;
        _boltDelay[b] = delay;
    }

    private void AppendResidual(float t, float tailT, double now, in Color accent, bool mainDone,
        float u, float v, ref int vc, ref int ic)
    {
        if (_bolts == 0) return;
        if (!mainDone && t <= 0.68f) return;
        float tailP = Clamp01(tailT);
        float tailSeconds = _duration * LingerRatio;
        float elapsedSec = (float)(now - _startAt);

        var coreCol = Color.Lerp(accent, Color.White, _targetDark ? 0.94f : 0.28f);
        var glowCol = _targetDark
            ? Color.Lerp(accent, Color.White, 0.16f)
            : Color.Lerp(accent, new Color(8, 32, 150), 0.28f);
        var haloCol = _targetDark
            ? Color.Lerp(accent, Color.White, 0.08f)
            : Color.Lerp(accent, new Color(14, 42, 175), 0.38f);
        coreCol.ToFloats(out float cr, out float cg, out float cb, out _);
        glowCol.ToFloats(out float gr, out float gg, out float gb, out _);
        haloCol.ToFloats(out float hr, out float hg, out float hb, out _);
        float haloWidthBase = _targetDark ? 26f : 19f;
        float glowWidthBase = _targetDark ? 10f : 8.2f;
        float coreWidthBase = _targetDark ? 1.55f : 1.75f;

        Span<float> xs = stackalloc float[MaxBoltPoints];
        Span<float> ys = stackalloc float[MaxBoltPoints];
        Span<float> haloW = stackalloc float[MaxBoltPoints];
        Span<float> haloA = stackalloc float[MaxBoltPoints];
        Span<float> glowW = stackalloc float[MaxBoltPoints];
        Span<float> glowA = stackalloc float[MaxBoltPoints];
        Span<float> coreW = stackalloc float[MaxBoltPoints];
        Span<float> coreA = stackalloc float[MaxBoltPoints];

        for (int b = 0; b < _bolts; b++)
        {
            int kind = _boltKind[b];
            float phase = _boltPhase[b];
            float weight = _boltWeight[b];
            int variants = _boltVariants[b];
            float flash = 0f, after = 0f, pre = 0f, pulsePos = 0f, pulseStrength = 0f;
            int variant = 0;

            if (kind <= 1)
            {
                int hero = _boltHero[b];
                float heroStart = _duration * (0.68f + hero * 0.04f)
                    + Hash01(hero * 13 + 3, 907) * 0.025f;
                float gap = 0.105f + Hash01(hero * 19 + 7, 911) * 0.025f;
                float htBase = elapsedSec - heroStart;
                if (htBase < 0f) continue;
                float ht = htBase - _boltDelay[b];
                if (ht < 0f) continue;

                const float First = 0.04f;
                float t1 = First + gap;
                float t2 = t1 + gap;
                variant = htBase < t1 ? 0 : (htBase < t2 ? 1 : 2);
                if (variant >= variants) variant = variants - 1;

                for (int k = 0; k < 3; k++)
                {
                    float f = StrikeFlash(ht - (First + k * gap));
                    if (f > flash) flash = f;
                }
                pre = ht < First ? Ease.OutCubic(Clamp01(ht / First)) * 0.55f : 0f;
                if (ht >= First)
                {
                    after = 0.15f + 0.08f * MathF.Exp(-(ht - First) * 1.6f);
                    float flick = 0.82f + 0.18f * MathF.Sin(elapsedSec * (23f + phase * 17f) + phase * 6.283f)
                        * MathF.Sin(elapsedSec * 13.7f + phase * 5.3f);
                    after *= flick;
                    float pt = (ht - First) * 1.6f;
                    pulsePos = pt - MathF.Floor(pt);
                    pulseStrength = 1f;
                }
            }
            else if (kind == 2)
            {
                float startAt = _duration * (0.68f + phase * 0.26f);
                float ht = elapsedSec - startAt;
                if (ht < 0f) continue;
                int seedBase = (int)(phase * 1000f);
                float gap1 = 0.075f + Hash01(seedBase + 7, 919) * 0.035f;
                float gap2 = 0.075f + Hash01(seedBase + 11, 929) * 0.045f;
                float s2 = gap1 + gap2;
                if (ht > s2 + 0.085f) continue;
                float f0 = StrikeFlash(ht);
                float f1 = StrikeFlash(ht - gap1);
                float f2 = StrikeFlash(ht - s2);
                flash = f0;
                variant = 0;
                if (f1 > flash)
                {
                    flash = f1;
                    variant = 1;
                }
                if (f2 > flash)
                {
                    flash = f2;
                    variant = 0;
                }
                if (flash < 0.01f) continue;
                if (variant >= variants) variant = 0;
            }
            else
            {
                float startAt = _duration + tailSeconds * (0.04f + phase * 0.80f);
                float ht = elapsedSec - startAt;
                if (ht <= 0f || ht > 0.075f) continue;
                flash = StrikeFlash(ht);
                if (flash < 0.01f) continue;
                variant = phase > 0.5f ? 1 : 0;
                if (variant >= variants) variant = 0;
            }

            int pathIndex = _boltPathBase[b] + variant;
            int start = _pathStart[pathIndex];
            int count = _pathCount[pathIndex];
            bool anyHalo = false, anyGlow = false, anyCore = false;

            for (int j = 0; j < count; j++)
            {
                float f = count <= 1 ? 0f : j / (float)(count - 1);
                xs[j] = _boltX[start + j];
                ys[j] = _boltY[start + j];

                float survival = 1f;
                if (kind <= 1)
                {
                    float th = 0.10f + 0.62f * (1f - f);
                    survival *= 1f - Ease.SmoothStep(Clamp01((tailP - th) / 0.26f));
                    float breakAt = 0.28f + 0.42f * Hash01((_boltHero[b] + 1) * 37 + j * 13 + (kind == 1 ? 7 : 0), 811);
                    survival *= 1f - Ease.SmoothStep(Clamp01((tailP - breakAt) / 0.12f));
                }
                if (survival <= 0.002f)
                {
                    haloA[j] = glowA[j] = coreA[j] = 0f;
                    haloW[j] = glowW[j] = coreW[j] = 0f;
                    continue;
                }

                float pulse = 0f;
                if (pulseStrength > 0f)
                {
                    float d = f - pulsePos;
                    pulse = MathF.Exp(-(d * d) / 0.020f) * pulseStrength * (after + 0.45f * flash);
                }
                float coreBase = 0.95f * flash + 0.32f * after + 0.04f * pre + 0.55f * pulse;
                float glowBase = 0.50f * flash + 0.24f * after + 0.24f * pre + 0.42f * pulse;
                float haloBase = 0.24f * flash + 0.11f * after + 0.13f * pre + 0.18f * pulse;

                float taper = kind == 3 ? 0.55f + 0.45f * (1f - f) : 0.22f + 0.78f * (1f - f);
                float widthScale = taper * (0.30f + 0.70f * survival) * weight;
                float alphaScale = (0.75f + 0.25f * weight) * survival;
                haloW[j] = haloWidthBase * widthScale;
                glowW[j] = glowWidthBase * widthScale;
                coreW[j] = coreWidthBase * widthScale;
                haloA[j] = MathF.Min(1f, haloBase * alphaScale);
                glowA[j] = MathF.Min(1f, glowBase * alphaScale);
                coreA[j] = MathF.Min(1f, coreBase * alphaScale);
                if (haloA[j] > 0.002f) anyHalo = true;
                if (glowA[j] > 0.002f) anyGlow = true;
                if (coreA[j] > 0.002f) anyCore = true;
            }

            if (anyHalo)
                AppendBoltGlow(xs[..count], ys[..count], haloW[..count], haloA[..count],
                    hr, hg, hb, u, v, ref vc, ref ic);
            if (anyGlow)
                AppendBoltGlow(xs[..count], ys[..count], glowW[..count], glowA[..count],
                    gr, gg, gb, u, v, ref vc, ref ic);
            if (anyCore)
                AppendBoltCore(xs[..count], ys[..count], coreW[..count], coreA[..count],
                    cr, cg, cb, u, v, ref vc, ref ic);
        }
    }

    private void AppendBoltGlow(ReadOnlySpan<float> xs, ReadOnlySpan<float> ys,
        ReadOnlySpan<float> widths, ReadOnlySpan<float> alphas,
        float r, float g, float b, float u, float v, ref int vc, ref int ic)
    {
        int count = xs.Length;
        int baseV = vc;
        float nx = 0f, ny = 1f;
        for (int j = 0; j < count; j++)
        {
            int prev = j == 0 ? 0 : j - 1;
            int next = j == count - 1 ? j : j + 1;
            float tx = xs[next] - xs[prev];
            float ty = ys[next] - ys[prev];
            float len = MathF.Sqrt(tx * tx + ty * ty);
            if (len > 0.0001f)
            {
                nx = -ty / len;
                ny = tx / len;
            }
            float px = xs[j], py = ys[j];
            float w = widths[j];
            float a = alphas[j];
            _lightVerts[vc++] = new Vertex
            {
                X = px - nx * w, Y = py - ny * w,
                R = r, G = g, B = b, A = 0f, U = u, V = v,
            };
            _lightVerts[vc++] = new Vertex
            {
                X = px, Y = py, R = r, G = g, B = b, A = a, U = u, V = v,
            };
            _lightVerts[vc++] = new Vertex
            {
                X = px + nx * w, Y = py + ny * w,
                R = r, G = g, B = b, A = 0f, U = u, V = v,
            };
        }
        for (int j = 0; j < count - 1; j++)
        {
            if (alphas[j] <= 0.001f && alphas[j + 1] <= 0.001f) continue;
            int a = baseV + j * 3;
            int b2 = a + 3;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = b2 + 1;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = b2 + 1;
            _lightIndices[ic++] = b2;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = a + 2;
            _lightIndices[ic++] = b2 + 2;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = b2 + 2;
            _lightIndices[ic++] = b2 + 1;
        }
    }

    private void AppendBoltCore(ReadOnlySpan<float> xs, ReadOnlySpan<float> ys,
        ReadOnlySpan<float> halves, ReadOnlySpan<float> alphas,
        float r, float g, float b, float u, float v, ref int vc, ref int ic)
    {
        int count = xs.Length;
        int baseV = vc;
        float nx = 0f, ny = 1f;
        for (int j = 0; j < count; j++)
        {
            int prev = j == 0 ? 0 : j - 1;
            int next = j == count - 1 ? j : j + 1;
            float tx = xs[next] - xs[prev];
            float ty = ys[next] - ys[prev];
            float len = MathF.Sqrt(tx * tx + ty * ty);
            if (len > 0.0001f)
            {
                nx = -ty / len;
                ny = tx / len;
            }
            float px = xs[j], py = ys[j];
            float h = halves[j];
            float a = alphas[j];
            _lightVerts[vc++] = new Vertex
            {
                X = px - nx * h, Y = py - ny * h,
                R = r, G = g, B = b, A = a, U = u, V = v,
            };
            _lightVerts[vc++] = new Vertex
            {
                X = px + nx * h, Y = py + ny * h,
                R = r, G = g, B = b, A = a, U = u, V = v,
            };
        }
        for (int j = 0; j < count - 1; j++)
        {
            if (alphas[j] <= 0.001f && alphas[j + 1] <= 0.001f) continue;
            int a = baseV + j * 2;
            int b2 = a + 2;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = a + 1;
            _lightIndices[ic++] = b2 + 1;
            _lightIndices[ic++] = a;
            _lightIndices[ic++] = b2 + 1;
            _lightIndices[ic++] = b2;
        }
    }

    private void Stop()
    {
        _active = false;
        _snapshot.Release();
    }

    public void Dispose()
    {
        Stop();
        _snapshot.Dispose();
    }
}
