using System.Windows;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace SimpleFans;

internal sealed partial class FanTray
{
    private readonly Forms.ToolStripMenuItem _check=new("Check for updates");
    private readonly Forms.ToolStripMenuItem _available=new(){Visible=false};
    private readonly CancellationTokenSource _end=new();
    private readonly DispatcherTimer _updateTimer=new(){Interval=TimeSpan.FromSeconds(15)};
    private bool _clientRunning=true,_checking,_updateNotice,_dialog;
    private UpdateDownload? _ready;
    private Action<UpdateDownload>? _install;
    private void AddUpdates(Action<UpdateDownload> install)
    {
        _install=install;
        _menu.Items.Add(_available);
        _menu.Items.Add(_check);
        _available.Click+=(_,_)=>OfferUpdate();
        _check.Click+=async (_,_)=>await CheckUpdates(true);
        _updateTimer.Tick+=async (_,_)=>await CheckUpdates(false);
        _updateTimer.Start();
    }
    private async Task CheckUpdates(bool manual)
    {
        if(!_clientRunning || _checking || _dialog) return;
        _checking=true;
        _updateTimer.Stop();
        _check.Enabled=false;
        _check.Text="Checking…";
        var token=_end.Token;
        var wait=TimeSpan.FromDays(1);
        try
        {
            var result=await Task.Run(()=>UpdateDownload.Check(token),token);
            if(token.IsCancellationRequested) return;
            bool fresh=result!=null && result!=_ready;
            _ready=result;
            _available.Visible=result!=null;
            if(result==null)
            {
                if(manual) MessageBox.Show($"Simple Fans {ReleaseClient.Current} is up to date.","Simple Fans");
                return;
            }
            _available.Text=result.Installed ? $"Install update {result.Release.Version}…" : "Show downloaded update";
            if(manual) OfferUpdate();
            else if(fresh && _lastAlert<Environment.TickCount64-60000 && !ReferenceEquals(_icon.Icon,_hot))
            {
                _updateNotice=true;
                _icon.ShowBalloonTip(8000,"Simple Fans "+result.Release.Version,
                    result.Installed ? "Update ready. Click to review it." : "Saved to Downloads. Exit Simple Fans before opening the new file.",
                    Forms.ToolTipIcon.Info);
            }
        }
        catch(Exception) when(token.IsCancellationRequested) { }
        catch
        {
            wait=TimeSpan.FromHours(1);
            _ready=null;
            _available.Visible=false;
            _updateNotice=false;
            if(manual) MessageBox.Show("Couldn’t check or download the update. Try again later.",
                "Simple Fans",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        finally
        {
            _checking=false;
            if(_clientRunning)
            {
                _check.Enabled=true;
                _check.Text="Check for updates";
                _updateTimer.Interval=wait;
                _updateTimer.Start();
            }
        }
    }
    private void OfferUpdate()
    {
        _updateNotice=false;
        if(_dialog || !_clientRunning || _ready is not {} file) return;
        _dialog=true;
        try
        {
            if(!file.Installed)
            {
                file.RevealFile();
                return;
            }
            var choice=MessageBox.Show($"Install Simple Fans {file.Release.Version} now?\n\nSimple Fans will restart on Auto.",
                "Simple Fans",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
            if(_clientRunning && choice==MessageBoxResult.Yes) _install?.Invoke(file);
        }
        catch { MessageBox.Show("Couldn’t open the update. Check for updates again.","Simple Fans"); }
        finally { _dialog=false; }
    }
}
