using System;
using System.Runtime.InteropServices;

namespace SpicaKg.Playback;

// macOS 应用图标：把嵌入的 PNG 设为 NSApplication.applicationIconImage，
// 让未打包成 .app 直接运行时 Dock 也能显示应用图标。
internal static unsafe class MacAppIcon
{
    private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";

    private static readonly IntPtr ClassNsApplication;
    private static readonly IntPtr ClassNsData;
    private static readonly IntPtr ClassNsImage;
    private static readonly IntPtr SelSharedApplication;
    private static readonly IntPtr SelAlloc;
    private static readonly IntPtr SelDataWithBytesLength;
    private static readonly IntPtr SelInitWithData;
    private static readonly IntPtr SelSetApplicationIconImage;

    static MacAppIcon()
    {
        NativeLibrary.Load(AppKit);
        ClassNsApplication = ObjC.Class("NSApplication");
        ClassNsData = ObjC.Class("NSData");
        ClassNsImage = ObjC.Class("NSImage");
        SelSharedApplication = ObjC.Selector("sharedApplication");
        SelAlloc = ObjC.Selector("alloc");
        SelDataWithBytesLength = ObjC.Selector("dataWithBytes:length:");
        SelInitWithData = ObjC.Selector("initWithData:");
        SelSetApplicationIconImage = ObjC.Selector("setApplicationIconImage:");
    }

    public static void SetIcon(byte[] png)
    {
        if (png.Length == 0) return;
        fixed (byte* data = png)
        {
            IntPtr nsData = ObjC.Send(ClassNsData, SelDataWithBytesLength, (IntPtr)data, (IntPtr)png.Length);
            if (nsData == IntPtr.Zero) return;
            IntPtr image = ObjC.Send(ObjC.Send(ClassNsImage, SelAlloc), SelInitWithData, nsData);
            if (image == IntPtr.Zero) return;
            try
            {
                IntPtr app = ObjC.Send(ClassNsApplication, SelSharedApplication);
                if (app != IntPtr.Zero) ObjC.SendVoid(app, SelSetApplicationIconImage, image);
            }
            finally
            {
                ObjC.Send(image, ObjC.Release);
            }
        }
    }
}
