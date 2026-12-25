using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace SpicaKg.Playback;

[StructLayout(LayoutKind.Sequential)]
internal struct CMTime
{
    public long Value;
    public int Timescale;
    public uint Flags;
    public long Epoch;
}

internal static partial class ObjC
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const string LibCoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    public static readonly IntPtr NsString;
    public static readonly IntPtr NsUrl;
    public static readonly IntPtr NsDictionary;
    public static readonly IntPtr NsNumber;
    public static readonly IntPtr NsAutoreleasePool;
    public static readonly IntPtr AvUrlAsset;
    public static readonly IntPtr AvPlayerItem;
    public static readonly IntPtr AvPlayer;

    public static readonly IntPtr StringWithUtf8;
    public static readonly IntPtr Utf8String;
    public static readonly IntPtr UrlWithString;
    public static readonly IntPtr DictionaryWithObjectForKey;
    public static readonly IntPtr NumberWithBool;
    public static readonly IntPtr AssetWithUrl;
    public static readonly IntPtr PlayerItemWithAsset;
    public static readonly IntPtr PlayerWithItem;
    public static readonly IntPtr New;
    public static readonly IntPtr Drain;
    public static readonly IntPtr Retain;
    public static readonly IntPtr Release;
    public static readonly IntPtr Play;
    public static readonly IntPtr Pause;
    public static readonly IntPtr SeekToTime;
    public static readonly IntPtr SeekToTimeTolerance;
    public static readonly IntPtr SetVolume;
    public static readonly IntPtr CurrentTime;
    public static readonly IntPtr Rate;
    public static readonly IntPtr TimeControlStatus;
    public static readonly IntPtr Status;
    public static readonly IntPtr Duration;
    public static readonly IntPtr Error;
    public static readonly IntPtr LocalizedDescription;
    public static readonly IntPtr LocalizedFailureReason;

    private static readonly IntPtr DefaultMode;

    static ObjC()
    {
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        NativeLibrary.Load("/System/Library/Frameworks/AVFoundation.framework/AVFoundation");
        IntPtr coreFoundation = NativeLibrary.Load(LibCoreFoundation);
        DefaultMode = Marshal.ReadIntPtr(NativeLibrary.GetExport(coreFoundation, "kCFRunLoopDefaultMode"));

        NsString = Class("NSString");
        NsUrl = Class("NSURL");
        NsDictionary = Class("NSDictionary");
        NsNumber = Class("NSNumber");
        NsAutoreleasePool = Class("NSAutoreleasePool");
        AvUrlAsset = Class("AVURLAsset");
        AvPlayerItem = Class("AVPlayerItem");
        AvPlayer = Class("AVPlayer");

        StringWithUtf8 = Selector("stringWithUTF8String:");
        Utf8String = Selector("UTF8String");
        UrlWithString = Selector("URLWithString:");
        DictionaryWithObjectForKey = Selector("dictionaryWithObject:forKey:");
        NumberWithBool = Selector("numberWithBool:");
        AssetWithUrl = Selector("URLAssetWithURL:options:");
        PlayerItemWithAsset = Selector("playerItemWithAsset:");
        PlayerWithItem = Selector("playerWithPlayerItem:");
        New = Selector("new");
        Drain = Selector("drain");
        Retain = Selector("retain");
        Release = Selector("release");
        Play = Selector("play");
        Pause = Selector("pause");
        SeekToTime = Selector("seekToTime:");
        SeekToTimeTolerance = Selector("seekToTime:toleranceBefore:toleranceAfter:completionHandler:");
        SetVolume = Selector("setVolume:");
        CurrentTime = Selector("currentTime");
        Rate = Selector("rate");
        TimeControlStatus = Selector("timeControlStatus");
        Status = Selector("status");
        Duration = Selector("duration");
        Error = Selector("error");
        LocalizedDescription = Selector("localizedDescription");
        LocalizedFailureReason = Selector("localizedFailureReason");
    }

    internal static IntPtr Class(string name)
    {
        IntPtr handle = objc_getClass(name);
        if (handle == IntPtr.Zero) throw new PlatformNotSupportedException($"找不到 Objective-C 类 {name}");
        return handle;
    }

    internal static IntPtr Selector(string name)
    {
        IntPtr handle = sel_registerName(name);
        if (handle == IntPtr.Zero) throw new PlatformNotSupportedException($"无法注册 selector {name}");
        return handle;
    }


    public static IntPtr Send(IntPtr self, IntPtr selector) => objc_msgSend(self, selector);

    public static IntPtr Send(IntPtr self, IntPtr selector, IntPtr argument) => objc_msgSend(self, selector, argument);

    public static IntPtr Send(IntPtr self, IntPtr selector, IntPtr first, IntPtr second) => objc_msgSend(self, selector, first, second);

    public static IntPtr PreciseTimingOptions()
    {
        IntPtr value = objc_msgSendBool(NsNumber, NumberWithBool, 1);
        IntPtr key = NsStringFrom("AVURLAssetPreferPreciseDurationAndTimingKey");
        return Send(NsDictionary, DictionaryWithObjectForKey, value, key);
    }

    public static void SendFloat(IntPtr self, IntPtr selector, float value) => objc_msgSendFloat(self, selector, value);

    public static void SendTime(IntPtr self, IntPtr selector, in CMTime time)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
            objcMsgSendTimeX64(self, selector, time);
        else
            objcMsgSendTime(self, selector, in time);
    }

    
    public static void SeekExact(IntPtr player, double seconds, IntPtr completionBlock)
    {
        var time = new CMTime { Value = (long)Math.Round(seconds * 1000.0), Timescale = 1000, Flags = 1 };
        var zero = new CMTime { Value = 0, Timescale = 1, Flags = 1 };
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
            objcMsgSendSeekX64(player, SeekToTimeTolerance, time, zero, zero, completionBlock);
        else
            objcMsgSendSeek(player, SeekToTimeTolerance, in time, in zero, in zero, completionBlock);
    }

    public static CMTime SendTimeResult(IntPtr self, IntPtr selector)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
            return objcMsgSendTimeResultStret(self, selector);
        return objcMsgSendTimeResult(self, selector);
    }

    public static float SendFloatResult(IntPtr self, IntPtr selector) => objc_msgSendFloatResult(self, selector);

    public static long SendIntegerResult(IntPtr self, IntPtr selector) => objc_msgSendIntegerResult(self, selector);

    public static IntPtr NsStringFrom(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text + "\0");
        unsafe
        {
            fixed (byte* p = utf8)
                return objc_msgSend(NsString, StringWithUtf8, (IntPtr)p);
        }
    }

    public static string StringFrom(IntPtr ns)
        => ns == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(objc_msgSend(ns, Utf8String)) ?? "";

    public static double Seconds(in CMTime time)
        => time.Timescale == 0 ? 0 : (double)time.Value / time.Timescale;

    public static void Pump(double seconds) => CFRunLoopRunInMode(DefaultMode, seconds, 1);


    [LibraryImport(LibObjC, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(LibObjC, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr objc_msgSend(IntPtr self, IntPtr selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr objc_msgSend(IntPtr self, IntPtr selector, IntPtr argument);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr objc_msgSend(IntPtr self, IntPtr selector, IntPtr first, IntPtr second);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objc_msgSendFloat(IntPtr self, IntPtr selector, float value);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr objc_msgSendBool(IntPtr self, IntPtr selector, byte value);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objcMsgSendTime(IntPtr self, IntPtr selector, in CMTime time);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objcMsgSendSeek(IntPtr self, IntPtr selector, in CMTime time, in CMTime before, in CMTime after, IntPtr block);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial CMTime objcMsgSendTimeResult(IntPtr self, IntPtr selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objcMsgSendTimeX64(IntPtr self, IntPtr selector, CMTime time);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objcMsgSendSeekX64(IntPtr self, IntPtr selector, CMTime time, CMTime before, CMTime after, IntPtr block);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend_stret")]
    private static partial CMTime objcMsgSendTimeResultStret(IntPtr self, IntPtr selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial float objc_msgSendFloatResult(IntPtr self, IntPtr selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial long objc_msgSendIntegerResult(IntPtr self, IntPtr selector);

    [LibraryImport(LibCoreFoundation, EntryPoint = "CFRunLoopRunInMode")]
    private static partial int CFRunLoopRunInMode(IntPtr mode, double seconds, int returnAfterSourceHandled);
}

internal readonly struct AutoreleasePoolScope : IDisposable
{
    private readonly IntPtr _pool;

    private AutoreleasePoolScope(IntPtr pool) => _pool = pool;

    public static AutoreleasePoolScope Enter()
        => new(OperatingSystem.IsMacOS() ? ObjC.Send(ObjC.NsAutoreleasePool, ObjC.New) : IntPtr.Zero);

    public void Dispose()
    {
        if (_pool != IntPtr.Zero) ObjC.Send(_pool, ObjC.Drain);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BlockDescriptor
{
    public nuint Reserved;
    public nuint Size;
    public IntPtr Copy;
    public IntPtr Dispose;
}




internal static unsafe class ObjCBlock
{
    public const int Size = 48;
    private static readonly IntPtr StackIsa;
    private static readonly BlockDescriptor* Descriptor;

    static ObjCBlock()
    {
        IntPtr lib = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
        StackIsa = NativeLibrary.GetExport(lib, "_NSConcreteStackBlock");
        Descriptor = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
        Descriptor->Size = Size;
        Descriptor->Copy = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Copy;
        Descriptor->Dispose = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Dispose;
    }

    public static IntPtr Allocate() => (IntPtr)NativeMemory.AllocZeroed(Size);

    public static void Free(IntPtr block)
    {
        if (block != IntPtr.Zero) NativeMemory.Free((void*)block);
    }

    public static void Prepare(IntPtr storage, IntPtr invoke, IntPtr owner, int token)
    {
        byte* p = (byte*)storage;
        for (int i = 0; i < Size; i++) p[i] = 0;
        *(IntPtr*)(p + 0) = StackIsa;
        *(int*)(p + 8) = 0x02000000;        
        *(IntPtr*)(p + 16) = invoke;
        *(IntPtr*)(p + 24) = (IntPtr)Descriptor;
        *(IntPtr*)(p + 32) = owner;
        *(int*)(p + 40) = token;
    }

    public static IntPtr Owner(IntPtr block) => *(IntPtr*)((byte*)block + 32);

    public static int Token(IntPtr block) => *(int*)((byte*)block + 40);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Copy(IntPtr destination, IntPtr source)
    {
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Dispose(IntPtr block)
    {
    }
}
