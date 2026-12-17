using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpicaKg.Playback;

// Windows Media Foundation Media Engine 的最小原生互操作层。
// 只封装平台 API（COM vtable + 少量 P/Invoke），播放状态机留在 WindowsAudioPlayer，
// 后续替换/升级底层实现时不影响上层播放逻辑。
internal static unsafe class MediaFoundationInterop
{
    public const uint AudioOnlyFlag = 0x1;

    private const uint AudioCategoryMedia = 11;
    private const uint MfVersion = 0x00020070;
    private const uint CoInitApartmentThreaded = 0x2;
    private const int ClsCtxInprocServer = 0x1;
    private const int RpcEChangedMode = unchecked((int)0x80010106);
    private const int ENoInterface = unchecked((int)0x80004002);
    private const int EPointer = unchecked((int)0x80004003);
    private const int EOutOfMemory = unchecked((int)0x8007000E);

    private static readonly Guid ClsidFactory = new("b44392da-499b-446b-a4cb-005fead0e6d5");
    private static readonly Guid IidFactory = new("4d645ace-26aa-4688-9be1-df3516990b93");
    private static readonly Guid IidUnknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IidNotify = new("fee7c112-e776-42b5-9bbf-0048524e2bd5");
    private static readonly Guid KeyCallback = new("c60381b8-83a4-41f8-a3d0-de05076849a9");
    private static readonly Guid KeyAudioCategory = new("c8d4c51d-350e-41f2-ba46-faebbb0857f6");

    private static readonly object RuntimeGate = new();
    private static int _runtimeRefs;
    private static bool _comInitialized;
    private static int _comThreadId;

    private static readonly nint* NotifyVtable = CreateNotifyVtable();

    // ---- 进程级运行时 ----

    public static void AcquireRuntime()
    {
        lock (RuntimeGate)
        {
            if (_runtimeRefs++ > 0) return;

            int hr = CoInitializeEx(0, CoInitApartmentThreaded);
            if (hr >= 0)
            {
                _comInitialized = true;
                _comThreadId = Environment.CurrentManagedThreadId;
            }
            else if (hr != RpcEChangedMode)
            {
                _runtimeRefs--;
                throw new COMException($"CoInitializeEx 失败 (0x{hr:X8})", hr);
            }

            hr = MFStartup(MfVersion, 0);
            if (hr < 0)
            {
                if (_comInitialized)
                {
                    CoUninitialize();
                    _comInitialized = false;
                }
                _runtimeRefs--;
                throw new COMException($"MFStartup 失败 (0x{hr:X8})", hr);
            }
        }
    }

    public static void ReleaseRuntime()
    {
        lock (RuntimeGate)
        {
            if (_runtimeRefs <= 0 || --_runtimeRefs > 0) return;
            MFShutdown();
            if (_comInitialized)
            {
                if (Environment.CurrentManagedThreadId == _comThreadId) CoUninitialize();
                _comInitialized = false;
            }
        }
    }

    // ---- 引擎与回调 ----

    public static nint CreateEngine(nint notify)
    {
        int hr = MFCreateAttributes(out nint attributes, 1);
        if (hr < 0) throw new COMException($"MFCreateAttributes 失败 (0x{hr:X8})", hr);
        try
        {
            hr = SetUnknown(attributes, KeyCallback, notify);
            if (hr < 0) throw new COMException($"设置 Media Engine 回调失败 (0x{hr:X8})", hr);
            hr = SetUInt32(attributes, KeyAudioCategory, AudioCategoryMedia);
            if (hr < 0) throw new COMException($"设置音频类别失败 (0x{hr:X8})", hr);

            hr = CoCreateInstance(ClsidFactory, 0, ClsCtxInprocServer, IidFactory, out nint factory);
            if (hr < 0) throw new COMException($"创建 Media Engine 工厂失败 (0x{hr:X8})", hr);
            try
            {
                var factoryApi = (IMFMediaEngineClassFactoryVtbl*)*(nint**)factory;
                nint engine = 0;
                hr = factoryApi->CreateInstance(factory, AudioOnlyFlag, attributes, &engine);
                if (hr < 0) throw new COMException($"创建 Media Engine 失败 (0x{hr:X8})", hr);
                return engine;
            }
            finally
            {
                ReleaseCom(factory);
            }
        }
        finally
        {
            ReleaseCom(attributes);
        }
    }

    public static IMFMediaEngineVtbl* Vtbl(nint engine)
        => (IMFMediaEngineVtbl*)*(nint**)engine;

    public static int SetSource(nint engine, string url)
    {
        nint bstr = SysAllocString(url);
        if (bstr == 0) return EOutOfMemory;
        try
        {
            var api = Vtbl(engine);
            return api->SetSource(engine, bstr);
        }
        finally
        {
            SysFreeString(bstr);
        }
    }

    public static void DestroyEngine(nint engine)
    {
        if (engine == 0) return;
        var api = Vtbl(engine);
        api->Shutdown(engine);
        api->Release(engine);
    }

    public static bool TryGetError(nint engine, out ushort code, out int extendedCode)
    {
        code = 0;
        extendedCode = 0;
        nint error = 0;
        int hr = Vtbl(engine)->GetError(engine, &error);
        if (hr < 0 || error == 0) return false;
        try
        {
            var errorApi = (IMFMediaErrorVtbl*)*(nint**)error;
            code = errorApi->GetErrorCode(error);
            extendedCode = errorApi->GetExtendedErrorCode(error);
            return code != 0;
        }
        finally
        {
            ReleaseCom(error);
        }
    }

    public static void ReleaseCom(nint instance)
    {
        if (instance == 0) return;
        nint* vtbl = *(nint**)instance;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        release(instance);
    }

    // ---- IMFMediaEngineNotify 最小实现（忽略事件，状态由 Pump 轮询） ----

    public static nint CreateNotify()
    {
        nint* raw = (nint*)NativeMemory.Alloc((nuint)(sizeof(nint) + sizeof(int)));
        raw[0] = (nint)NotifyVtable;
        *(int*)(raw + 1) = 1;
        return (nint)raw;
    }

    public static void DestroyNotify(nint notify)
    {
        if (notify != 0) ReleaseCom(notify);
    }

    private static nint* CreateNotifyVtable()
    {
        nint* vtbl = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&NotifyQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&NotifyAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&NotifyRelease;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, uint, int>)&NotifyEvent;
        return vtbl;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int NotifyQueryInterface(nint self, Guid* riid, nint* ppv)
    {
        if (ppv == null || riid == null) return EPointer;
        Guid iid = *riid;
        if (iid == IidUnknown || iid == IidNotify)
        {
            *ppv = self;
            Interlocked.Increment(ref *(int*)(self + sizeof(nint)));
            return 0;
        }
        *ppv = 0;
        return ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint NotifyAddRef(nint self)
        => (uint)Interlocked.Increment(ref *(int*)(self + sizeof(nint)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint NotifyRelease(nint self)
    {
        int remaining = Interlocked.Decrement(ref *(int*)(self + sizeof(nint)));
        if (remaining == 0) NativeMemory.Free((void*)self);
        return (uint)remaining;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int NotifyEvent(nint self, uint eventId, nuint param1, uint param2) => 0;

    // ---- 属性 / 平台调用 ----

    private static int SetUnknown(nint attributes, in Guid key, nint value)
    {
        nint* vtbl = *(nint**)attributes;
        // IMFAttributes::SetUnknown 在 IUnknown 之后第 25 个方法，vtable 槽位 27。
        var setUnknown = (delegate* unmanaged[Stdcall]<nint, Guid*, nint, int>)vtbl[27];
        Guid id = key;
        return setUnknown(attributes, &id, value);
    }

    private static int SetUInt32(nint attributes, in Guid key, uint value)
    {
        nint* vtbl = *(nint**)attributes;
        // IMFAttributes::SetUINT32 在 IUnknown 之后第 19 个方法，vtable 槽位 21。
        var setUInt32 = (delegate* unmanaged[Stdcall]<nint, Guid*, uint, int>)vtbl[21];
        Guid id = key;
        return setUInt32(attributes, &id, value);
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out nint attributes, uint initialSize);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint coinit);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [DllImport("oleaut32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint SysAllocString(string? value);

    [DllImport("oleaut32.dll", ExactSpelling = true)]
    private static extern void SysFreeString(nint bstr);
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct IMFMediaEngineClassFactoryVtbl
{
    public delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> QueryInterface;
    public delegate* unmanaged[Stdcall]<nint, uint> AddRef;
    public delegate* unmanaged[Stdcall]<nint, uint> Release;
    public delegate* unmanaged[Stdcall]<nint, uint, nint, nint*, int> CreateInstance;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct IMFMediaErrorVtbl
{
    public delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> QueryInterface;
    public delegate* unmanaged[Stdcall]<nint, uint> AddRef;
    public delegate* unmanaged[Stdcall]<nint, uint> Release;
    public delegate* unmanaged[Stdcall]<nint, ushort> GetErrorCode;
    public delegate* unmanaged[Stdcall]<nint, int> GetExtendedErrorCode;
    public delegate* unmanaged[Stdcall]<nint, int, int> SetErrorCode;
    public delegate* unmanaged[Stdcall]<nint, int, int> SetExtendedErrorCode;
}

// 与 mfmediaengine.h 的 IMFMediaEngineVtbl 顺序一一对应。
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct IMFMediaEngineVtbl
{
    public delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> QueryInterface;
    public delegate* unmanaged[Stdcall]<nint, uint> AddRef;
    public delegate* unmanaged[Stdcall]<nint, uint> Release;
    public delegate* unmanaged[Stdcall]<nint, nint*, int> GetError;
    public delegate* unmanaged[Stdcall]<nint, int, int> SetErrorCode;
    public delegate* unmanaged[Stdcall]<nint, nint, int> SetSourceElements;
    public delegate* unmanaged[Stdcall]<nint, nint, int> SetSource;
    public delegate* unmanaged[Stdcall]<nint, nint*, int> GetCurrentSource;
    public delegate* unmanaged[Stdcall]<nint, ushort> GetNetworkState;
    public delegate* unmanaged[Stdcall]<nint, int> GetPreload;
    public delegate* unmanaged[Stdcall]<nint, int, int> SetPreload;
    public delegate* unmanaged[Stdcall]<nint, nint*, int> GetBuffered;
    public delegate* unmanaged[Stdcall]<nint, int> Load;
    public delegate* unmanaged[Stdcall]<nint, nint, nint, int> CanPlayType;
    public delegate* unmanaged[Stdcall]<nint, ushort> GetReadyState;
    public delegate* unmanaged[Stdcall]<nint, int> IsSeeking;
    public delegate* unmanaged[Stdcall]<nint, double> GetCurrentTime;
    public delegate* unmanaged[Stdcall]<nint, double, int> SetCurrentTime;
    public delegate* unmanaged[Stdcall]<nint, double> GetStartTime;
    public delegate* unmanaged[Stdcall]<nint, double> GetDuration;
    public delegate* unmanaged[Stdcall]<nint, int> IsPaused;
    public delegate* unmanaged[Stdcall]<nint, double> GetDefaultPlaybackRate;
    public delegate* unmanaged[Stdcall]<nint, double, int> SetDefaultPlaybackRate;
    public delegate* unmanaged[Stdcall]<nint, double> GetPlaybackRate;
    public delegate* unmanaged[Stdcall]<nint, double, int> SetPlaybackRate;
    public delegate* unmanaged[Stdcall]<nint, nint*, int> GetPlayed;
    public delegate* unmanaged[Stdcall]<nint, nint*, int> GetSeekable;
    public delegate* unmanaged[Stdcall]<nint, int> IsEnded;
    public delegate* unmanaged[Stdcall]<nint, int> GetAutoPlay;
    public delegate* unmanaged[Stdcall]<nint, int, int> SetAutoPlay;
    public delegate* unmanaged[Stdcall]<nint, int> GetLoop;
    public delegate* unmanaged[Stdcall]<nint, int, int> SetLoop;
    public delegate* unmanaged[Stdcall]<nint, int> Play;
    public delegate* unmanaged[Stdcall]<nint, int> Pause;
    public delegate* unmanaged[Stdcall]<nint, int> GetMuted;
    public delegate* unmanaged[Stdcall]<nint, int, int> SetMuted;
    public delegate* unmanaged[Stdcall]<nint, double> GetVolume;
    public delegate* unmanaged[Stdcall]<nint, double, int> SetVolume;
    public delegate* unmanaged[Stdcall]<nint, int> HasVideo;
    public delegate* unmanaged[Stdcall]<nint, int> HasAudio;
    public delegate* unmanaged[Stdcall]<nint, uint*, uint*, int> GetNativeVideoSize;
    public delegate* unmanaged[Stdcall]<nint, uint*, uint*, int> GetVideoAspectRatio;
    public delegate* unmanaged[Stdcall]<nint, int> Shutdown;
    public delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nint, int> TransferVideoFrame;
    public delegate* unmanaged[Stdcall]<nint, long*, int> OnVideoStreamTick;
}
