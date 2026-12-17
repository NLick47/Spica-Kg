using System;
using System.Collections.Generic;
using Spica.Runtime;

namespace SpicaKg.UI.WindowChrome;

// 平台窗口外观策略：每个平台各自决定是否自绘窗口装饰、圆角与窗口按钮。
// 后续某个平台要改标题栏样式时，只扩展对应的 Style，不动视图和公共绘制逻辑。
internal abstract class WindowChromeStyle
{
    public static WindowChromeStyle Current { get; } = CreateCurrent();

    private static WindowChromeStyle CreateCurrent()
    {
        if (OperatingSystem.IsWindows()) return new WindowsWindowChromeStyle();
        if (OperatingSystem.IsMacOS()) return new MacWindowChromeStyle();
        return new LinuxWindowChromeStyle();
    }

    // 是否由应用绘制窗口边框和右上角窗口按钮；macOS 当前保留系统原生标题栏和红绿灯。
    public abstract bool DrawsAppFrame { get; }

    // 应用绘制边框和窗口区域时使用的圆角半径；0 表示方角。
    public virtual float CornerRadius => 0f;

    // 需要透明窗口逐像素 alpha 来承载抗锯齿圆角。
    public virtual bool TransparentWindow => false;

    // 需要由应用绘制并注册为系统按钮的窗口按钮；空集合表示使用平台原生按钮。
    public virtual IReadOnlyList<CaptionButtonKind> CaptionButtons => Array.Empty<CaptionButtonKind>();
}
