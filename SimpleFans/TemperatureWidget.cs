using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleFans;

// Deliberately unowned. Hiding or minimizing the dashboard must not hide this window.
internal sealed class TemperatureWidget : Window
{
    private const int ExStyle=-20;
    private const uint Transparent=0x20,ToolWindow=0x80,AppWindow=0x40000,NoActivate=0x08000000;
    private const uint NoSize=1,NoMove=2,NoZOrder=4,KeepFocus=0x10,FrameChanged=0x20;
    private const uint WorkArea=0x0030;
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorPoint { public int X,Y; }
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern uint GetStyle(nint hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] private static extern uint SetStyle(nint hwnd,int index,uint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd,out Bounds rect);
    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW")] private static extern bool GetWorkArea(uint action,uint param,out Bounds area,uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);

    private readonly DispatcherTimer _pointer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(160)};
    private nint _hwnd;
    private bool _queued;
    private Bounds _position;
    internal WidgetStrip Strip {get;}=new();

    internal TemperatureWidget()
    {
        Title="SimpleFans temperatures";
        ShowInTaskbar=false;
        ShowActivated=false;
        Focusable=false;
        IsHitTestVisible=false;
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        Topmost=true;
        SizeToContent=SizeToContent.WidthAndHeight;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Left=0;
        Top=0;
        Content=Strip;
        SourceInitialized+=(_,_)=>{
            _hwnd=new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(OnMessage);
            // Layered + WS_EX_TRANSPARENT passes clicks to other applications too.
            SetStyle(_hwnd,ExStyle,(GetStyle(_hwnd,ExStyle)|Transparent|ToolWindow|NoActivate)&~AppWindow);
            SetWindowPos(_hwnd,-1,0,0,0,0,NoSize|NoMove|KeepFocus|FrameChanged);
        };
        Loaded+=(_,_)=>{ Position(); _pointer.Start(); };
        SizeChanged+=(_,_)=>QueuePosition();
        _pointer.Tick+=(_,_)=>DimNearPointer();
        Closed+=(_,_)=>{ _pointer.Stop(); _hwnd=0; };
    }

    private nint OnMessage(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        if(message==0x0084) { handled=true; return -1; } // WM_NCHITTEST, HTTRANSPARENT
        // A screen change, taskbar move, new DPI or resume can move the work area.
        if(message is 0x007E or 0x001A or 0x02E0 || (message==0x0218 && (wParam==7 || wParam==18)))
            QueuePosition();
        return 0;
    }
    private void QueuePosition()
    {
        if(_queued || _hwnd==0 || Dispatcher.HasShutdownStarted) return;
        _queued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{ _queued=false; Position(); }));
    }

    // Keep clear of the buttons along the top of a maximized window.
    internal static (int X,int Y) Anchor(int left,int top,int right,int bottom,int width,int height,double scale) =>
        (Math.Max(left,right-width-(int)Math.Round(10*scale)),
         Math.Max(top,Math.Min(bottom-height,top+(int)Math.Round(38*scale))));

    private void Position()
    {
        if(_hwnd==0 || !GetWorkArea(WorkArea,0,out var work,0) || !GetWindowRect(_hwnd,out var rect)) return;
        var scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        var (x,y)=Anchor(work.Left,work.Top,work.Right,work.Bottom,
            rect.Right-rect.Left,rect.Bottom-rect.Top,scale);
        if(x!=rect.Left || y!=rect.Top)
        {
            SetWindowPos(_hwnd,0,x,y,0,0,NoSize|KeepFocus|NoZOrder);
            if(!GetWindowRect(_hwnd,out rect)) return;
        }
        _position=rect;
        DimNearPointer();
    }

    internal static double VisibilityAt(bool near,bool hot)=>!near ? 1 : hot ? .48 : .22;
    private void DimNearPointer()
    {
        bool near=GetCursorPos(out var mouse) && mouse.X>=_position.Left-6 && mouse.X<_position.Right+6 &&
            mouse.Y>=_position.Top-6 && mouse.Y<_position.Bottom+6;
        var opacity=VisibilityAt(near,Strip.Hot);
        if(Strip.Opacity!=opacity) Strip.Opacity=opacity;
    }
}
