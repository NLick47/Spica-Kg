using System.Collections.Generic;
using Spica.Runtime;

namespace SpicaKg.UI.WindowChrome;

// macOS 当前沿用系统的透明覆盖标题栏和红绿灯按钮。
// 后续要自绘标题栏时，在这里实现 DrawsAppFrame / CaptionButtons 等属性。
internal sealed class MacWindowChromeStyle : WindowChromeStyle
{
    public override bool DrawsAppFrame => false;
}
