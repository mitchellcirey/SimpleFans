using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;
using Rectangle=System.Drawing.Rectangle;

namespace SimpleFans;

// Unowned so hiding the dashboard does not hide the widget. All positioning is in
// physical work-area pixels, including on monitors with a negative origin.
internal sealed class TemperatureWidget : Window
{
    private const int ExStyle=-20;
    private const uint Transparent=0x20,ToolWindow=0x80,AppWindow=0x40000,NoActivate=0x08000000;
    private const uint NoSize=1,NoMove=2,NoZOrder=4,KeepFocus=0x10,FrameChanged=0x20;
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorPoint { public int X,Y; }
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern uint GetStyle(nint hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] private static extern uint SetStyle(nint hwnd,int index,uint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd,out Bounds rect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);

    private readonly DispatcherTimer _pointer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(160)};
    private nint _hwnd;
    private bool _queued,_dragging,_fade;
    private int _grabX,_grabY;
    private Bounds _position;
    private WidgetPosition _anchor=new();
    internal WidgetStrip Strip {get;}=new();
    internal bool Moving {get;private set;}
    internal event Action<WidgetPosition?>? MoveEnded;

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
            SetInput();
        };
        Loaded+=(_,_)=>{ Position(); UpdateFade(); };
        SizeChanged+=(_,_)=>QueuePosition();
        _pointer.Tick+=(_,_)=>DimNearPointer();
        Closed+=(_,_)=>{ _pointer.Stop(); _hwnd=0; };
    }

    internal void Configure(WidgetOptions settings)
    {
        if(_anchor!=settings.Position)
        {
            _anchor=settings.Position;
            QueuePosition();
        }
        if(_fade==settings.Fade) return;
        _fade=settings.Fade;
        UpdateFade();
    }
    private void SetInput()
    {
        if(_hwnd==0) return;
        uint flags=(GetStyle(_hwnd,ExStyle)|ToolWindow|NoActivate)&~AppWindow;
        SetStyle(_hwnd,ExStyle,Moving ? flags&~Transparent : flags|Transparent);
        SetWindowPos(_hwnd,-1,0,0,0,0,NoSize|NoMove|KeepFocus|FrameChanged);
    }
    private nint OnMessage(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        if(message==0x0084) { handled=true; return Moving ? 1 : -1; } // HTCLIENT or HTTRANSPARENT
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

    // A free placement is a fraction of the available travel, so the user's spot
    // survives resolution, DPI, taskbar and widget size changes.
    internal static WidgetPosition CapturePosition(string display,Rectangle work,Rectangle widget)
    {
        static double Part(int value,int travel)=>travel<=0 ? 0 : Math.Clamp(value/(double)travel,0,1);
        return new(Placement.Free,display,Part(widget.Left-work.Left,work.Width-widget.Width),
            Part(widget.Top-work.Top,work.Height-widget.Height));
    }
    internal static (int X,int Y) Anchor(WidgetPosition anchor,Rectangle work,int width,int height,double scale)
    {
        int dx=Math.Max(0,work.Width-width),dy=Math.Max(0,work.Height-height);
        if(anchor.Corner==Placement.Free)
            return (work.Left+(int)Math.Round(dx*anchor.X),work.Top+(int)Math.Round(dy*anchor.Y));
        int inset=(int)Math.Round(12*scale);
        bool left=anchor.Corner is Placement.TopLeft or Placement.BottomLeft;
        bool top=anchor.Corner is Placement.TopLeft or Placement.TopRight;
        return (work.Left+Math.Clamp(left ? inset : dx-inset,0,dx),
            work.Top+Math.Clamp(top ? (int)Math.Round(70*scale) : dy-inset,0,dy));
    }
    private void Position()
    {
        if(_dragging || _hwnd==0 || !GetWindowRect(_hwnd,out var rect)) return;
        var target=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==_anchor.Screen) ?? Screen.PrimaryScreen;
        if(target==null) return;
        var work=target.WorkingArea;
        var scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        Strip.MaxWidth=Math.Max(1,Math.Floor(work.Width/scale)-24);
        Strip.MaxHeight=Math.Max(1,Math.Floor(work.Height/scale)-24);
        var (x,y)=Anchor(_anchor,work,rect.Right-rect.Left,rect.Bottom-rect.Top,scale);
        if(x!=rect.Left || y!=rect.Top)
        {
            SetWindowPos(_hwnd,0,x,y,0,0,NoSize|KeepFocus|NoZOrder);
            if(!GetWindowRect(_hwnd,out rect)) return;
        }
        _position=rect;
        if(_fade && !Moving) DimNearPointer();
    }

    internal void SetMoving(bool enabled)
    {
        if(Moving==enabled) return;
        Moving=enabled;
        _dragging=false;
        if(IsMouseCaptured) ReleaseMouseCapture();
        IsHitTestVisible=enabled;
        Cursor=enabled ? Cursors.SizeAll : null;
        // A layered window ignores completely transparent pixels. Give even the
        // gaps between words a hit surface while the user is placing the widget.
        Background=enabled ? new SolidColorBrush(Color.FromArgb(24,128,128,128)) : Brushes.Transparent;
        Strip.Moving(enabled);
        SetInput();
        UpdateFade();
        if(!enabled) QueuePosition();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if(!Moving || !GetWindowRect(_hwnd,out var r) || !GetCursorPos(out var p)) return;
        _grabX=p.X-r.Left;
        _grabY=p.Y-r.Top;
        _dragging=CaptureMouse();
        e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(!_dragging || !GetCursorPos(out var p)) return;
        SetWindowPos(_hwnd,0,p.X-_grabX,p.Y-_grabY,0,0,NoSize|KeepFocus|NoZOrder);
        e.Handled=true;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if(!_dragging) return;
        e.Handled=true;
        FinishMove();
    }
    internal void FinishMove()
    {
        if(!Moving) return;
        var screen=Screen.FromHandle(_hwnd);
        if(GetWindowRect(_hwnd,out var box))
            _anchor=CapturePosition(screen.DeviceName,screen.WorkingArea,
                Rectangle.FromLTRB(box.Left,box.Top,box.Right,box.Bottom));
        SetMoving(false);
        MoveEnded?.Invoke(_anchor);
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if(!_dragging) return;
        SetMoving(false);
        MoveEnded?.Invoke(null);
    }
    private void UpdateFade()
    {
        if(_hwnd!=0 && _fade && !Moving) _pointer.Start();
        else { _pointer.Stop(); Strip.Opacity=1; }
    }
    internal static double VisibilityAt(bool near,bool hot)=>!near ? 1 : hot ? .75 : .38;
    private void DimNearPointer()
    {
        bool near=GetCursorPos(out var mouse) && mouse.X>=_position.Left-6 && mouse.X<_position.Right+6 &&
            mouse.Y>=_position.Top-6 && mouse.Y<_position.Bottom+6;
        var opacity=VisibilityAt(near,Strip.Hot);
        if(Strip.Opacity!=opacity) Strip.Opacity=opacity;
    }
}
