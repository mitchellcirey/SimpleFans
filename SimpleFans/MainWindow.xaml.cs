using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace SimpleFans;

public partial class MainWindow : Window
{
    private readonly Dictionary<int,FanRow> _rows=[];
    private readonly DispatcherTimer _heartbeat=new(DispatcherPriority.Normal){Interval=TimeSpan.FromSeconds(1)};
    private readonly DispatcherTimer _retry=new(){Interval=TimeSpan.FromSeconds(10)};
    private readonly FanTray? _tray;
    private WorkerLink? _link;
    private long _lastReport;
    private long? _missingSince;
    private int _rediscoveries;
    private bool _closing, _possiblyManual, _asleep, _stale, _quit;
    private int _lastCommand;
    private readonly bool _readOnlyPreview;
    private bool _cooling;
    internal MainWindow(bool preview=false,bool updates=true)
    {
        _readOnlyPreview=preview;
        InitializeComponent();
        PrepareDashboard(preview,updates);
        if(preview) return;
        PrepareSharing();
        _tray=new FanTray(Reveal,Quit,updates ? InstallUpdate : null);
        _tray.SetDark(_dark);
        _tray.UpdateStateChanged+=RefreshUpdateButton;
        Activated+=(_,_)=>{ if(SettingsNav.IsChecked==true) RefreshStartup(); };
        StateChanged+=(_,_)=>{
            if(WindowState==WindowState.Minimized && !_closing) Hide();
        };
        SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WindowProcedure);
        ContentRendered+=FirstShow;
        _heartbeat.Tick+=(_,_)=>Heartbeat();
        _retry.Tick+=(_,_)=>{
            if(_closing || _asleep) return;
            _retry.Stop();
            if(_link==null) Connect();
        };
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.F1) { Notices(); e.Handled=true; }
        };
        Closing+=OnClose;
    }
    private void FirstShow(object? sender,EventArgs args)
    {
        ContentRendered-=FirstShow;
        if(_link==null) Connect();
    }
    internal void StartInTray()
    {
        ContentRendered-=FirstShow;
        // Even while hidden, receive Windows sleep, wake and shutdown messages.
        new WindowInteropHelper(this).EnsureHandle();
        Connect();
    }
    internal void Reveal()
    {
        if(_closing) return;
        if(WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        if(!IsVisible) Show();
        Activate();
    }
    internal void Quit()
    {
        if(_closing) return;
        _quit=true;
        Close();
    }
    private void InstallUpdate(UpdateDownload download)
    {
        if(_closing || Program.Ending) return;
        if(_cooling || _asleep || _stale || _link==null || !_received ||
           Environment.TickCount64-_lastReport>3500)
        {
            MessageBox.Show("Wait for normal temperatures and fresh readings before updating.","Simple Fans");
            return;
        }
        _heartbeat.Stop();
        _retry.Stop();
        var link=_link;
        _link=null;
        ClearSharedReadings();
        RefreshWidget();
        if(link.Stop()!=0)
        {
            RestoreFailed();
            return;
        }
        _possiblyManual=false;
        try { download.LaunchSetup(); }
        catch
        {
            Connect();
            MessageBox.Show("Couldn’t open the update. Check for updates again.","Simple Fans");
            return;
        }
        Quit();
    }
    private void Connect()
    {
        if(_closing || _readOnlyPreview) return;
        _retry.Stop();
        _missingSince=null;
        _rows.Clear(); Rows.Children.Clear();
        ShowConnections([],0);
        ShowTemperatures([]);
        Alert.Visibility=Visibility.Collapsed;
        WaitForData(true);
        _lastCommand=0;
        _stale=false;
        _lastReport=Environment.TickCount64;
        var link=_link=new WorkerLink();
        link.Changed+=snapshot=>
        {
            long receivedAt=Environment.TickCount64;
            Dispatcher.BeginInvoke(()=>PresentReading(snapshot,receivedAt));
        };
        void PresentReading(Snapshot snapshot,long receivedAt)
        {
            if(_closing || _link!=link) return;
            _lastReport=Environment.TickCount64;
            _stale=false;
            FanPanel.IsEnabled=OtherPanel.IsEnabled=true;
            if(snapshot.Serial>=_lastCommand) _possiblyManual=snapshot.Controlling;
            bool missing=!snapshot.HasReadings;
            if(!missing) _rediscoveries=0;
            if(missing && !_possiblyManual && !snapshot.Controlling)
                _missingSince??=_lastReport;
            else _missingSince=null;
            Present(snapshot,receivedAt);
        }
        link.Lost+=code=>Dispatcher.BeginInvoke(()=>
        {
            if(_link!=link || _closing) return;
            Disconnected(code);
        });
        try
        {
            if(!link.Start()) { Disconnected(1); return; }
            _heartbeat.Start();
        }
        catch { Disconnected(1); }
    }
    private void Heartbeat()
    {
        if(_asleep || _closing || _link==null) return;
        long sinceReport=Environment.TickCount64-_lastReport;
        // Some drivers are still loading at sign-in. A fanless or read-only
        // system with live readings is already a successful scan.
        if(_missingSince.HasValue && _rediscoveries<3 && CanScan &&
            Environment.TickCount64-_missingSince>15000)
        {
            _rediscoveries++;
            RetryClick(this,new RoutedEventArgs());
            return;
        }
        if(sinceReport>(_received ? 12000 : 25000))
        {
            Disconnected(2);
            return;
        }
        if(sinceReport>3500 && !_stale && _received)
        {
            _stale=true;
            ClearSharedReadings();
            _link.Send("reset");
            _tray?.Waiting(true);
            FanPanel.IsEnabled=OtherPanel.IsEnabled=false;
            Health("Readings lost","WarmText");
            ShowHardware();
            ShowTemperatures(_lastTemperatures.Select(t=>t with {Celsius=null}).ToArray());
            ShowMessage("Waiting for fresh readings…",false);
        }
        if(!_stale) _link.Send("ping");
    }
    private int Submit(string kind,int id,int speed)
    {
        if(_link==null || _asleep || _closing || _stale) return -1;
        int serial=_link.Send(kind,id,speed);
        if(serial>0)
        {
            _lastCommand=serial;
            if(kind is "set" or "full") _possiblyManual=true;
        }
        return serial;
    }
    internal void Present(Snapshot snapshot,long? receivedAt=null)
    {
        if(!_asleep) ShareReadings(snapshot.Temperatures ?? [],receivedAt ?? Environment.TickCount64);
        _cooling=(snapshot.Temperatures?.Any(t=>t.Level==Heat.Hot)??false) ||
            snapshot.Fans.Any(f=>f.Extra && f.Target==null);
        _received=true;
        _snapshot=snapshot;
        bool any=snapshot.Fans.Length>0 || snapshot.Temperatures?.Length>0;
        Scanning.Visibility=any ? Visibility.Collapsed : Visibility.Visible;
        Readings.Visibility=any ? Visibility.Visible : Visibility.Collapsed;
        if(!any) { ScanText.Text="No readings"; Progress.Visibility=Visibility.Collapsed; }
        FanPanel.Visibility=snapshot.Fans.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        if(!_rows.Keys.SequenceEqual(snapshot.Fans.Select(f=>f.Id)))
        {
            Rows.Children.Clear();
            var oldRows=new Dictionary<int,FanRow>(_rows);
            _rows.Clear();
            foreach(var f in snapshot.Fans)
            {
                if(!oldRows.TryGetValue(f.Id,out var row))
                    row=new FanRow { SendRequest=Submit,Margin=new Thickness(5,0,5,10) };
                _rows.Add(f.Id,row);
                Rows.Children.Add(row);
            }
            AdjustColumns();
        }
        foreach(var f in snapshot.Fans) _rows[f.Id].Present(f,snapshot.Serial);
        ShowConnections(snapshot.Plugs ?? [],snapshot.Serial);
        ShowTemperatures(snapshot.Temperatures ?? []);
        RefreshHealth();
        _tray?.Update(snapshot,_useFahrenheit,IsVisible);
        ShowHardware();
        ShowMessage(snapshot.Message,!snapshot.HasReadings && CanScan);
    }
    private void ShowMessage(string? message,bool retry)
    {
        Message.Text=message ?? "";
        Retry.Visibility=retry ? Visibility.Visible : Visibility.Collapsed;
        Alert.Visibility=message==null ? Visibility.Collapsed : Visibility.Visible;
    }
    private void RestoreFailed()
    {
        WaitForData(false);
        Health("Check Auto","HotText");
        ShowMessage("Couldn’t confirm Auto. Restart your PC to be sure.",false);
        _tray?.RestoreFailed();
    }
    private void Disconnected(int code)
    {
        _heartbeat.Stop();
        var link=_link;
        _link=null;
        ClearSharedReadings();
        RefreshWidget();
        int closed=link?.Stop() ?? 0;
        if(code==3 || closed==3 || (_possiblyManual && (code==5 || closed!=0)))
        {
            RestoreFailed();
        }
        else
        {
            WaitForData(false);
            _possiblyManual=false;
            ShowMessage(code==4 ? "Simple Fans is already open." : "Couldn’t read the fans.",true);
            _tray?.Waiting(code!=4);
            _retry.Start();
        }
    }
    private void RetryClick(object sender,RoutedEventArgs args)
    {
        _heartbeat.Stop();
        var link=_link;
        _link=null;
        ClearSharedReadings();
        RefreshWidget();
        if((link?.Stop() ?? 0)!=0 && _possiblyManual)
        {
            RestoreFailed();
            return;
        }
        _possiblyManual=false;
        Connect();
    }
    private nint WindowProcedure(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        // End session and sleep should never leave a previously requested speed latched.
        if(message==0x0011 || (message==0x0218 && wParam==4))
        {
            _link?.Send("reset");
            ClearSharedReadings();
            _asleep=message==0x0218;
            if(_asleep)
            {
                Health("Checking…","TextDim");
                RefreshWidget();
            }
        }
        else if(message==0x0218 && (wParam==7 || wParam==18) && _asleep)
        {
            _asleep=false;
            _lastReport=Environment.TickCount64;
            Dispatcher.BeginInvoke(()=> { if(!_closing) RetryClick(this,new RoutedEventArgs()); });
        }
        return 0;
    }
    private void OnClose(object? sender,CancelEventArgs e)
    {
        if(_closing) return;
        if(!_quit && !Program.Ending)
        {
            e.Cancel=true;
            Hide();
            return;
        }
        _closing=true;
        StopSharing();
        _heartbeat.Stop();
        _retry.Stop();
        _tray?.Dispose();
        var link=_link;
        _link=null;
        int result=link?.Stop() ?? 0;
        CloseWidget();
        if(result!=0 && _possiblyManual && !Program.Ending)
            MessageBox.Show(this,"Couldn’t confirm Auto. Restart your PC to be sure.","Simple Fans",
                MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    private void Notices()
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("SimpleFans.Notices.txt");
        if(stream==null) return;
        using var reader=new StreamReader(stream);
        var w=new Window
        {
            Owner=this,Title="Software credits",Width=580,Height=450,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new TextBox { Text=$"Simple Fans {ReleaseClient.Current}\n"+reader.ReadToEnd(),
                IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(16),FontSize=13 }
        };
        w.PreviewKeyDown+=(_,e)=> { if(e.Key==Key.Escape) w.Close(); };
        w.ShowDialog();
    }
}
