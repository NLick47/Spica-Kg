using System;
using System.IO;
using SpicaKg.Playback;

namespace SpicaKg;

// 应用图标：Windows 由 csproj 的 ApplicationIcon 嵌入 exe；
// macOS 直接运行时用 AppKit 设置 Dock 图标，资源来自 Assets/Icons 下的图标素材包。
internal static class AppIcon
{
    private const string MacResourceName = "SpicaKg.Assets.Icons.app-512.png";

    public static void Apply()
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            using Stream? stream = typeof(AppIcon).Assembly.GetManifestResourceStream(MacResourceName);
            if (stream is null) return;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            MacAppIcon.SetIcon(memory.ToArray());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[app-icon] " + ex.Message);
        }
    }
}
