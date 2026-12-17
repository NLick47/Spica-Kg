using System;
using System.Runtime.InteropServices;

namespace SpicaKg.Playback;

// Windows.Media.SystemMediaTransportControls 的最小 WinRT/COM 互操作层。
// 与 MediaFoundationInterop 一样只封装系统 ABI：HSTRING、激活工厂和 vtable 调用，
// 状态机与线程派发留在 SmtcMediaSession。
internal static unsafe class SmtcInterop
{
    public const int EPointer = unchecked((int)0x80004003);
    public const int ENoInterface = unchecked((int)0x80004002);
    public const int EChangedMode = unchecked((int)0x80010106);

    private static readonly Guid IidUnknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IidInspectable = new("af86e2e0-b12d-4c6a-9c5a-d7aa65101e90");
    private static readonly Guid IidAgileObject = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");

    public static readonly Guid IidInterop = new("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
    public static readonly Guid IidSmtc = new("99fa3ff4-1742-42a6-902e-087d41f965ec");
    public static readonly Guid IidSmtc2 = new("ea98d2f6-7f3c-4af2-a586-72889808efb1");
    public static readonly Guid IidDisplayUpdater = new("8abbc53e-fa55-4ecf-ad8e-c984e5dd1550");
    public static readonly Guid IidMusicProperties = new("6bbf0c59-d0a0-4d26-92a0-f978e1d18e7b");
    public static readonly Guid IidMusicProperties2 = new("00368462-97d3-44b9-b00f-008afcefaf18");
    public static readonly Guid IidTimelineProperties = new("5125316a-c3a2-475b-8507-93534dc88f15");
    public static readonly Guid IidUriFactory = new("44a9796f-723e-4fdf-a218-033e75b0c084");
    public static readonly Guid IidStreamReferenceStatics = new("857309dc-3fbf-4e7d-986f-ef3b1a07a964");

    public static readonly Guid IidButtonPressedHandler = new("0557e996-7b23-5bae-aa81-ea0d671143a4");
    public static readonly Guid IidPositionRequestedHandler = new("44e34f15-bdc0-50a7-ace4-39e91fb753f1");

    private const string SmtcClass = "Windows.Media.SystemMediaTransportControls";
    private const string TimelineClass = "Windows.Media.SystemMediaTransportControlsTimelineProperties";
    private const string UriClass = "Windows.Foundation.Uri";
    private const string StreamReferenceClass = "Windows.Storage.Streams.RandomAccessStreamReference";

    // ISystemMediaTransportControls / ISystemMediaTransportControls2 / DisplayUpdater 的 vtable 槽位
    // 均从 IInspectable 的 6 个固定槽位之后开始。
    public const int SmtcPutPlaybackStatus = 7;
    public const int SmtcGetDisplayUpdater = 8;
    public const int SmtcPutIsEnabled = 11;
    public const int SmtcPutIsPlayEnabled = 13;
    public const int SmtcPutIsStopEnabled = 15;
    public const int SmtcPutIsPauseEnabled = 17;
    public const int SmtcPutIsRecordEnabled = 19;
    public const int SmtcPutIsFastForwardEnabled = 21;
    public const int SmtcPutIsRewindEnabled = 23;
    public const int SmtcPutIsPreviousEnabled = 25;
    public const int SmtcPutIsNextEnabled = 27;
    public const int SmtcPutIsChannelUpEnabled = 29;
    public const int SmtcPutIsChannelDownEnabled = 31;
    public const int SmtcAddButtonPressed = 32;
    public const int SmtcRemoveButtonPressed = 33;

    public const int Smtc2UpdateTimeline = 12;
    public const int Smtc2AddPositionRequested = 13;
    public const int Smtc2RemovePositionRequested = 14;

    public const int UpdaterPutType = 7;
    public const int UpdaterPutThumbnail = 11;
    public const int UpdaterGetMusicProperties = 12;
    public const int UpdaterClearAll = 16;
    public const int UpdaterUpdate = 17;

    public const int MusicPutTitle = 7;
    public const int MusicPutAlbumArtist = 9;
    public const int MusicPutArtist = 11;
    public const int Music2PutAlbumTitle = 7;

    public const int TimelinePutStart = 7;
    public const int TimelinePutEnd = 9;
    public const int TimelinePutMinSeek = 11;
    public const int TimelinePutMaxSeek = 13;
    public const int TimelinePutPosition = 15;

    public const int ButtonArgsGetButton = 6;
    public const int PositionArgsGetPosition = 6;

    public const int StreamRefCreateFromUri = 7;
    public const int UriFactoryCreateUri = 6;

    public static bool IsAgileOrUnknown(Guid iid)
        => iid == IidUnknown || iid == IidInspectable || iid == IidAgileObject;

    public static void ReleaseCom(nint instance)
    {
        if (instance == 0) return;
        var vtbl = *(nint**)instance;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        release(instance);
    }

    public static nint QueryInterface(nint instance, in Guid iid)
    {
        if (instance == 0) return 0;
        var vtbl = *(nint**)instance;
        var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0];
        Guid id = iid;
        nint result = 0;
        int hr = qi(instance, &id, &result);
        return hr >= 0 ? result : 0;
    }

    public static int RoInitialize(uint initType) => RoInitializeNative(initType);

    public static nint CreateHString(string value)
    {
        if (value.Length == 0)
        {
            nint empty = 0;
            int hr0 = WindowsCreateString(null, 0, &empty);
            return hr0 >= 0 ? empty : 0;
        }
        fixed (char* p = value)
        {
            nint h = 0;
            int hr = WindowsCreateString(p, (uint)value.Length, &h);
            return hr >= 0 ? h : 0;
        }
    }

    public static void DeleteHString(nint hstring)
    {
        if (hstring != 0) WindowsDeleteString(hstring);
    }

    private static nint ActivationFactory(string className, in Guid iid)
    {
        nint h = CreateHString(className);
        try
        {
            Guid id = iid;
            nint factory = 0;
            int hr = RoGetActivationFactory(h, &id, &factory);
            if (hr < 0) throw new COMException($"RoGetActivationFactory({className}) 失败 (0x{hr:X8})", hr);
            return factory;
        }
        finally
        {
            DeleteHString(h);
        }
    }

    private static nint ActivateInstance(string className)
    {
        nint h = CreateHString(className);
        try
        {
            nint instance = 0;
            int hr = RoActivateInstance(h, &instance);
            if (hr < 0) throw new COMException($"RoActivateInstance({className}) 失败 (0x{hr:X8})", hr);
            return instance;
        }
        finally
        {
            DeleteHString(h);
        }
    }

    public static nint CreateSmtcForWindow(nint hwnd)
    {
        nint interop = ActivationFactory(SmtcClass, IidInterop);
        try
        {
            var vtbl = *(nint**)interop;
            var get = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)vtbl[6];
            Guid iid = IidSmtc;
            nint smtc = 0;
            int hr = get(interop, hwnd, &iid, &smtc);
            if (hr < 0) throw new COMException($"SMTC.GetForWindow 失败 (0x{hr:X8})", hr);
            return smtc;
        }
        finally
        {
            ReleaseCom(interop);
        }
    }

    public static nint CreateTimelineProperties()
    {
        nint raw = ActivateInstance(TimelineClass);
        try
        {
            nint timeline = QueryInterface(raw, IidTimelineProperties);
            if (timeline == 0) throw new COMException("无法取得 TimelineProperties 接口");
            return timeline;
        }
        finally
        {
            ReleaseCom(raw);
        }
    }

    public static nint CreateStreamReferenceFromUri(string uri)
    {
        nint uriFactory = ActivationFactory(UriClass, IidUriFactory);
        nint uriObj = 0;
        try
        {
            nint h = CreateHString(uri);
            try
            {
                var vtbl = *(nint**)uriFactory;
                var create = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)vtbl[UriFactoryCreateUri];
                int hr = create(uriFactory, h, &uriObj);
                if (hr < 0) throw new COMException($"创建封面 URI 失败 (0x{hr:X8})", hr);
            }
            finally
            {
                DeleteHString(h);
            }
        }
        finally
        {
            ReleaseCom(uriFactory);
        }

        nint streamFactory = ActivationFactory(StreamReferenceClass, IidStreamReferenceStatics);
        try
        {
            var vtbl = *(nint**)streamFactory;
            var create = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)vtbl[StreamRefCreateFromUri];
            nint streamRef = 0;
            int hr = create(streamFactory, uriObj, &streamRef);
            if (hr < 0) throw new COMException($"创建封面流引用失败 (0x{hr:X8})", hr);
            return streamRef;
        }
        finally
        {
            ReleaseCom(uriObj);
            ReleaseCom(streamFactory);
        }
    }

    public static int CallVoid(nint instance, int slot)
    {
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, int>)vtbl[slot];
        return fn(instance);
    }

    public static int PutInt(nint instance, int slot, int value)
    {
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, int, int>)vtbl[slot];
        return fn(instance, value);
    }

    public static int PutLong(nint instance, int slot, long value)
    {
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, long, int>)vtbl[slot];
        return fn(instance, value);
    }

    public static int PutBool(nint instance, int slot, bool value)
    {
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, byte, int>)vtbl[slot];
        return fn(instance, value ? (byte)1 : (byte)0);
    }

    public static int PutString(nint instance, int slot, string value)
    {
        if (instance == 0) return EPointer;
        nint h = CreateHString(value);
        try
        {
            var vtbl = *(nint**)instance;
            var fn = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[slot];
            return fn(instance, h);
        }
        finally
        {
            DeleteHString(h);
        }
    }

    public static int GetCom(nint instance, int slot, out nint value)
    {
        value = 0;
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[slot];
        fixed (nint* p = &value)
        {
            return fn(instance, p);
        }
    }

    public static int PutCom(nint instance, int slot, nint value)
    {
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[slot];
        return fn(instance, value);
    }

    public static int GetInt(nint instance, int slot, out int value)
    {
        value = 0;
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, int*, int>)vtbl[slot];
        fixed (int* p = &value)
        {
            return fn(instance, p);
        }
    }

    public static int GetLong(nint instance, int slot, out long value)
    {
        value = 0;
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, long*, int>)vtbl[slot];
        fixed (long* p = &value)
        {
            return fn(instance, p);
        }
    }

    public static int AddEventHandler(nint instance, int slot, nint handler, out long token)
    {
        token = 0;
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint, long*, int>)vtbl[slot];
        fixed (long* p = &token)
        {
            return fn(instance, handler, p);
        }
    }

    public static int RemoveEventHandler(nint instance, int slot, long token)
    {
        if (instance == 0) return EPointer;
        var vtbl = *(nint**)instance;
        var fn = (delegate* unmanaged[Stdcall]<nint, long, int>)vtbl[slot];
        return fn(instance, token);
    }

    [DllImport("combase.dll", ExactSpelling = true, EntryPoint = "RoInitialize")]
    private static extern int RoInitializeNative(uint initType);

    [DllImport("combase.dll", ExactSpelling = true)]
    public static extern void RoUninitialize();

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(nint activatableClassId, Guid* iid, nint* factory);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoActivateInstance(nint activatableClassId, nint* instance);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsCreateString(char* sourceString, uint length, nint* hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(nint hstring);
}
