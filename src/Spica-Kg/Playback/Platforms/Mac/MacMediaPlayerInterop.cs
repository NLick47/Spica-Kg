using System;
using System.Runtime.InteropServices;

namespace SpicaKg.Playback;

[StructLayout(LayoutKind.Sequential)]
internal struct CGSize
{
    public double Width;
    public double Height;
}

// 补充 objc_msgSend 的常用返回/参数签名，供 MediaPlayer 互操作使用。
internal static partial class ObjC
{
    public static void SendVoid(IntPtr self, IntPtr selector) => objc_msgSendVoid(self, selector);

    public static void SendVoid(IntPtr self, IntPtr selector, IntPtr arg) => objc_msgSendVoidArg(self, selector, arg);

    public static void SendVoid(IntPtr self, IntPtr selector, IntPtr first, IntPtr second)
        => objc_msgSendVoidArgArg(self, selector, first, second);

    public static void SendVoidBool(IntPtr self, IntPtr selector, bool value)
        => objc_msgSendVoidBool(self, selector, value ? (byte)1 : (byte)0);

    public static void SendVoidLong(IntPtr self, IntPtr selector, long value)
        => objc_msgSendVoidLong(self, selector, value);

    public static IntPtr SendDoubleArg(IntPtr self, IntPtr selector, double value)
        => objc_msgSendDoubleArg(self, selector, value);

    public static double SendDoubleResult(IntPtr self, IntPtr selector)
        => objc_msgSendDoubleResult(self, selector);

    public static bool SendBoolResult(IntPtr self, IntPtr selector)
        => objc_msgSendBoolResult(self, selector) != 0;

    public static IntPtr SendCGSizeBlockArg(IntPtr self, IntPtr selector, CGSize size, IntPtr block)
        => objc_msgSendCGSizeBlockArg(self, selector, size, block);

    public static IntPtr SendCGSizeArg(IntPtr self, IntPtr selector, CGSize size)
        => objc_msgSendCGSizeArg(self, selector, size);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objc_msgSendVoid(IntPtr self, IntPtr selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objc_msgSendVoidArg(IntPtr self, IntPtr selector, IntPtr arg);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objc_msgSendVoidArgArg(IntPtr self, IntPtr selector, IntPtr first, IntPtr second);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objc_msgSendVoidBool(IntPtr self, IntPtr selector, byte value);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void objc_msgSendVoidLong(IntPtr self, IntPtr selector, long value);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr objc_msgSendDoubleArg(IntPtr self, IntPtr selector, double value);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial double objc_msgSendDoubleResult(IntPtr self, IntPtr selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial byte objc_msgSendBoolResult(IntPtr self, IntPtr selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr objc_msgSendCGSizeBlockArg(IntPtr self, IntPtr selector, CGSize size, IntPtr block);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr objc_msgSendCGSizeArg(IntPtr self, IntPtr selector, CGSize size);
}
