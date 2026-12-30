using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SimpleFans;

internal static partial class TestRunner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WidgetBounds
    {
        public int Left,Top,Right,Bottom;
    }

    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]
    private static extern uint WidgetWindowLong(nint hwnd,int index);
    [DllImport("user32.dll",EntryPoint="GetWindowRect")]
    private static extern bool WidgetWindowRect(nint hwnd,out WidgetBounds rect);
    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    private static extern bool WidgetSystemParameters(uint action,uint param,out WidgetBounds area,uint flags);
    [DllImport("user32.dll",EntryPoint="GetDpiForWindow")]
    private static extern uint WidgetWindowDpi(nint hwnd);
    [DllImport("user32.dll",EntryPoint="GetActiveWindow")]
    private static extern nint WidgetActiveWindow();
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    private static extern nint WidgetHitTest(nint hwnd,uint message,nint wParam,nint lParam);

    private static void CheckWidgetWindow(Window widget,Window dashboard)
    {
        var hwnd=new WindowInteropHelper(widget).Handle;
        Test(hwnd!=0 && widget.IsVisible && widget!=dashboard && widget.Owner!=dashboard,
            "The temperature widget is visible independently of the dashboard");
        const int GwlExStyle=-20;
        const uint Topmost=0x8,Transparent=0x20,ToolWindow=0x80,AppWindow=0x40000,
            Layered=0x80000,NoActivate=0x08000000;
        uint style=WidgetWindowLong(hwnd,GwlExStyle);
        Test((style&Topmost)!=0 && (style&(ToolWindow|AppWindow))==ToolWindow && !widget.ShowInTaskbar,
            "The widget stays on top without a taskbar or Alt+Tab entry");
        Test((style&NoActivate)!=0 && !widget.IsActive && !widget.IsKeyboardFocusWithin &&
            WidgetActiveWindow()!=hwnd,"The widget does not take focus");
        Test((style&(Layered|Transparent))==(Layered|Transparent),
            "The layered widget lets mouse input through to other apps");

        const uint SpiGetWorkArea=0x30;
        uint dpi=WidgetWindowDpi(hwnd);
        Test(WidgetSystemParameters(SpiGetWorkArea,0,out var area,0) && dpi>0,
            "The primary work area and widget scale are available");
        Test(WidgetWindowRect(hwnd,out var box),"The widget has native window bounds");
        double scale=dpi/96.0;
        int width=box.Right-box.Left,height=box.Bottom-box.Top;
        int right=area.Right-box.Right,top=box.Top-area.Top;
        Test(width>0 && width<400*scale && height>32*scale && height<60*scale,
            "The widget fits in a compact strip");
        Test(right>=0 && right<=25*scale && top>=0 && top<=75*scale &&
            box.Left>=area.Left && box.Bottom<=area.Bottom,
            "The widget sits in the upper-right corner clear of the taskbar");

        // Ask only our own window how it handles a pointer at its center.
        const uint WmNcHitTest=0x84;
        const int HtTransparent=-1;
        int point=((box.Top+height/2)<<16)|((box.Left+width/2)&0xFFFF);
        Test(WidgetHitTest(hwnd,WmNcHitTest,0,point)==HtTransparent,
            "The widget reports a transparent hit test without moving or clicking the mouse");
    }
}
