using System.Drawing;
using System.Windows;
using Forms=System.Windows.Forms;

namespace SimpleFans;

internal sealed partial class FanTray : IDisposable
{
    private readonly Icon _blue=Load("fan"),_warm=Load("warm"),_hot=Load("hot");
    private readonly Forms.NotifyIcon _icon=new();
    private readonly Forms.ContextMenuStrip _menu=new(){ShowImageMargin=false,ShowCheckMargin=true};
    private readonly Forms.ToolStripMenuItem _startup=new("Start with Windows");
    private readonly Action _open;
    private long? _hotStart, _missingStart;
    private long _lastAlert=-600000;
    private bool _warned;
    private static Icon Load(string name)
    {
        using var stream=Application.GetResourceStream(new Uri(name+".ico",UriKind.Relative))!.Stream;
        using var source=new Icon(stream,32,32);
        return (Icon)source.Clone();
    }
    public FanTray(Action open,Action quit,Action<UpdateDownload>? install)
    {
        _open=open;
        _menu.Items.Add("Open Simple Fans",null,(_,_)=>open());
        _menu.Items.Add(_startup);
        if(install!=null) AddUpdates(install);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Exit Simple Fans",null,(_,_)=>quit());
        _menu.Opening+=(_,_)=>{
            var state=WindowsStartup.Current();
            _startup.Checked=state==true;
            _startup.Enabled=state!=null;
        };
        _startup.Click+=(_,_)=>{
            bool desired=!_startup.Checked;
            if(WindowsStartup.Current(desired)==desired) _startup.Checked=desired;
            else MessageBox.Show("Windows couldn’t change the startup setting.","Simple Fans",
                MessageBoxButton.OK,MessageBoxImage.Warning);
        };
        _icon.Icon=_blue;
        _icon.Text="Simple Fans · Finding fans…";
        _icon.ContextMenuStrip=_menu;
        _icon.MouseClick+=(_,e)=>{ if(e.Button==Forms.MouseButtons.Left) _open(); };
        _icon.BalloonTipClicked+=(_,_)=>{ if(_updateNotice) OfferUpdate(); else _open(); };
        _icon.Visible=true;
    }
    private void Display(Icon icon,string text)
    {
        if(!ReferenceEquals(_icon.Icon,icon)) _icon.Icon=icon;
        string shortText=text.Length>125 ? text[..125] : text;
        if(_icon.Text!=shortText) _icon.Text=shortText;
    }
    public void Waiting(bool lost)
    {
        Display(_warm,"Simple Fans · Checking fans…");
        if(!lost || _warned) return;
        _updateNotice=false;
        _warned=true;
        _icon.ShowBalloonTip(7000,"Simple Fans","Couldn’t read the fans. Checking again.",Forms.ToolTipIcon.Warning);
    }
    public void RestoreFailed()
    {
        _updateNotice=false;
        Display(_hot,"Simple Fans · Couldn’t confirm Auto");
        _icon.ShowBalloonTip(10000,"Simple Fans","Couldn’t confirm Auto. Restart your PC to be sure.",Forms.ToolTipIcon.Error);
    }
    public void Update(Snapshot s,bool fahrenheit,bool visible)
    {
        var temperatures=s.Temperatures ?? [];
        var high=temperatures.OrderByDescending(t=>t.Level).ThenByDescending(t=>t.Celsius).FirstOrDefault();
        var processor=temperatures.Where(t=>t.Part==Part.Processor).MaxBy(t=>t.Celsius);
        var gpu=temperatures.Where(t=>t.Part==Part.Graphics).MaxBy(t=>t.Celsius);
        bool failed=s.NeedsAttention;
        if(!failed) { _warned=false; _missingStart=null; }
        bool hot=high?.Level==Heat.Hot;
        var tone=hot ? _hot : (high?.Level==Heat.Warm || failed) ? _warm : _blue;
        string state=hot ? $"Hot · {high!.Name} {high.Value(fahrenheit)}" :
            s.Message ?? (failed ? "Check fans" : s.MonitoringOnly ? "View only" : s.Fans.All(f=>f.Target==null) && !(s.Plugs?.Any(x=>x.Full)??false) ?
                (s.Controlling ? "Auto · Extra cooling" : "Auto") : "Manual");
        string tip="Simple Fans · "+state;
        if(processor!=null || gpu!=null)
            tip+='\n'+string.Join("   ",new[]{processor,gpu}.Where(t=>t!=null).Select(t=>$"{t!.Name} {t.Value(fahrenheit)}"));
        Display(tone,tip);
        long now=Environment.TickCount64;
        if(failed && now-(_missingStart??=now)>=12000 && !hot && !visible && !_warned && now-_lastAlert>=300000)
        {
            _lastAlert=now;
            _warned=true;
            _updateNotice=false;
            _icon.ShowBalloonTip(8000,"Simple Fans",s.Message ?? "Check the fan readings.",Forms.ToolTipIcon.Warning);
        }
        if(!hot) { _hotStart=null; return; }
        _hotStart??=now;
        if(!visible && now-_hotStart>=8000 && now-_lastAlert>=300000)
        {
            _lastAlert=now;
            _updateNotice=false;
            _icon.ShowBalloonTip(9000,"Simple Fans · Running hot",
                $"{high!.Name} reached {high.Value(fahrenheit)}. Click to check your fans.",Forms.ToolTipIcon.Warning);
        }
    }
    public void Dispose()
    {
        _updateTimer.Stop();
        _end.Cancel();
        _end.Dispose();
        _clientRunning=false;
        _icon.Visible=false;
        _icon.Dispose(); _menu.Dispose();
        _hot.Dispose(); _warm.Dispose(); _blue.Dispose();
    }
}
