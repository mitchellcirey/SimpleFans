using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SimpleFans;

public sealed class SpeedSlider : Slider
{
    internal bool Dragging {get;private set;}
    internal event Action<bool>? Finish;
    internal int Lowest {get;set;}
    internal int Highest {get;set;}=100;
    private void DragTo(double x)
    {
        double at=(x-10)*100/Math.Max(1,ActualWidth-20);
        Value=Math.Clamp((int)Math.Round(at),Lowest,Highest);
    }
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if(!CaptureMouse()) return;
        Dragging=true;
        DragTo(e.GetPosition(this).X);
        e.Handled=true;
    }
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if(!Dragging) return;
        DragTo(e.GetPosition(this).X);
        e.Handled=true;
    }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if(!Dragging) return;
        DragTo(e.GetPosition(this).X);
        End(true);
        e.Handled=true;
    }
    private void End(bool save)
    {
        if(!Dragging) return;
        Dragging=false;
        if(IsMouseCaptured) ReleaseMouseCapture();
        Finish?.Invoke(save);
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        End(false);
    }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if(Dragging && e.Key==Key.Escape) { End(false); e.Handled=true; return; }
        int? candidate=e.Key switch
        {
            Key.Left or Key.Down=>(int)Value-1, Key.Right or Key.Up=>(int)Value+1,
            Key.PageDown=>(int)Value-5, Key.PageUp=>(int)Value+5,
            Key.Home=>Lowest, Key.End=>Highest, _=>null
        };
        if(candidate.HasValue)
        {
            Value=Math.Clamp(candidate.Value,Lowest,Highest);
            e.Handled=true;
        }
        else base.OnPreviewKeyDown(e);
    }
}

public partial class FanRow : UserControl
{
    private bool _painting=true;
    private readonly DispatcherTimer _keyboard=new(){ Interval=TimeSpan.FromMilliseconds(250) };
    private FanView? _last;
    private int _pending;
    internal Func<string,int,int,int>? SendRequest;
    public FanRow()
    {
        InitializeComponent();
        _keyboard.Tick+=(_,_)=> { _keyboard.Stop(); Commit(); };
        Speed.Finish+=save=>
        {
            _keyboard.Stop();
            if(save) Commit();
            else if(_last!=null) Paint(_last);
        };
        Unloaded+=(_,_)=>_keyboard.Stop();
        _painting=false;
    }
    internal void Present(FanView f,int serial)
    {
        _last=f;
        if(serial<_pending && f.Ready) return;
        _pending=0;
        if(!f.Ready) { _keyboard.Stop(); Speed.IsEnabled=false; }
        if((Speed.Dragging || _keyboard.IsEnabled) && f.Ready) return;
        Paint(f);
    }
    private void Paint(FanView f)
    {
        _painting=true;
        try
        {
            TitleText.Text=f.Name;
            TitleText.ToolTip=f.Name;
            Speed.Visibility=ModeBlock.Visibility=f.ViewOnly ? Visibility.Collapsed : Visibility.Visible;
            ViewOnlyLabel.Visibility=f.ViewOnly ? Visibility.Visible : Visibility.Collapsed;
            ComputerIcon.Visibility=f.Graphics ? Visibility.Collapsed : Visibility.Visible;
            CardIcon.Visibility=f.Graphics ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(AutoOption,f.Name+" auto");
            AutomationProperties.SetName(ManualOption,f.Name+" manual");
            AutomationProperties.SetName(Speed,f.Name+" speed");
            AutoOption.IsChecked=!f.Target.HasValue;
            ManualOption.IsChecked=f.Target.HasValue;
            AutoOption.IsEnabled=f.Ready || f.Target.HasValue;
            ManualOption.IsEnabled=Speed.IsEnabled=f.Ready;
            Speed.Lowest=f.Min; Speed.Highest=f.Max;
            int? value=f.Target ?? f.Actual;
            Speed.Value=value ?? 0;
            Percent.Text=f.ViewOnly && f.Rpm is int rpm ? $"{rpm:N0} RPM" :
                value is int n ? $"{n}%" : "—";
            Speed.ToolTip=$"Drag to set {f.Min}–{f.Max}%.";
            Percent.ToolTip=f.Rpm switch {
                null => "Waiting for a reading.",
                0 when !f.Target.HasValue && f.Graphics => "Resting until it warms up.",
                0 => "Not spinning.",
                _ => $"{f.Rpm:N0} turns a minute"
            };
            Note.Text=f.Note ?? "";
            Note.Visibility=f.Note is null or "View only" ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { _painting=false; }
    }
    private void Commit()
    {
        if(_last is not {Ready:true} f) return;
        int goal=Math.Clamp((int)Math.Round(Speed.Value),f.Min,f.Max);
        if(f.Target==goal && _pending==0) return;
        Percent.Text=$"{goal}%";
        ManualOption.IsChecked=true;
        _pending=SendRequest?.Invoke("set",f.Id,goal) ?? 0;
        if(_pending<0) Paint(f);
    }
    private void SpeedChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(_painting || _last is not {Ready:true} f) return;
        int speed=Math.Clamp((int)Math.Round(e.NewValue),f.Min,f.Max);
        Percent.Text=$"{speed}%";
        ManualOption.IsChecked=true;
        _keyboard.Stop();
        if(!Speed.Dragging) _keyboard.Start();
    }
    private void AutoClick(object sender,RoutedEventArgs e)
    {
        _keyboard.Stop();
        if(_last is not {} f) return;
        _pending=SendRequest?.Invoke("auto",f.Id,0) ?? 0;
        if(_pending<0) Paint(f);
    }
    private void ManualClick(object sender,RoutedEventArgs e)
    {
        _keyboard.Stop();
        if(_last is not {Ready:true} f) return;
        if(f.Target!=null && _pending<=0) return;
        Commit();
    }
}
