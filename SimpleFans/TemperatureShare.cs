using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SimpleFans;

// This endpoint has no input stream. Only the dashboard opens a connection to
// the hardware worker. A slow or unavailable reader never delays that worker.
internal sealed class TemperatureShare : IDisposable
{
    private readonly CancellationTokenSource _stop=new();
    private readonly string _name;
    private readonly PipeSecurity _access=new();
    private volatile TemperatureReport? _latest;
    private volatile bool _delivered;
    internal bool HasDelivered=>_delivered;
    private bool _disposed;
    internal Task Completion {get;}

    public TemperatureShare(string name)
    {
        _name=name;
        using var me=WindowsIdentity.GetCurrent();
        var sid=me.User ?? throw new InvalidOperationException("Missing Windows user.");
        _access.SetOwner(sid);
        _access.SetAccessRuleProtection(true,false);
        _access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl,AccessControlType.Deny));
        _access.AddAccessRule(new PipeAccessRule(sid,PipeAccessRights.Read|PipeAccessRights.Synchronize,AccessControlType.Allow));
        var first=Open();
        var token=_stop.Token;
        Completion=Task.Run(()=>Serve(first,token));
    }
    private NamedPipeServerStream Open()=>NamedPipeServerStreamAcl.Create(_name,PipeDirection.Out,1,
        PipeTransmissionMode.Byte,PipeOptions.Asynchronous,0,TemperatureReport.MaxBytes,_access);

    public void Publish(TemperatureReport? report)=>_latest=report;

    public static TemperatureReport? Snapshot(Temperature[] sensors,long sampleTick)
    {
        var readings=sensors.Where(t=>t.Level!=Heat.Missing)
            .Select(t=>new TemperatureValue(t.Name,t.Celsius!.Value,t.Level.ToString())).ToArray();
        long age=Environment.TickCount64-sampleTick;
        return readings.Length==0 || age is <0 or >3500 ? null :
            new(sampleTick,DateTimeOffset.UtcNow.AddMilliseconds(-age),readings);
    }
    public void Clear()=>_latest=null;

    private async Task Serve(NamedPipeServerStream pipe,CancellationToken token)
    {
        try
        {
            while(true)
            {
                using(pipe)
                {
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    var latest=_latest;
                    if(latest?.Current(Environment.TickCount64)!=true) latest=null;
                    var payload=JsonSerializer.SerializeToUtf8Bytes(latest);
                    if(payload.Length>TemperatureReport.MaxBytes)
                        throw new InvalidDataException("Simple Fans temperature report exceeded the size limit.");
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(1000);
                    try
                    {
                        await pipe.WriteAsync(payload,timeout.Token).ConfigureAwait(false);
                        if(latest!=null) _delivered=true;
                    }
                    catch(OperationCanceledException) when(!token.IsCancellationRequested)
                    { Trace.TraceWarning("The temperature reader timed out."); }
                    catch(IOException ex) when((ex.HResult&0xFFFF) is 109 or 232 or 233)
                    { Trace.TraceInformation("Temperature reader disconnected. "+ex.Message); }
                }
                if(token.IsCancellationRequested) return;
                pipe=Open();
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { return; }
    }
    public void Dispose()
    {
        if(_disposed) return;
        _disposed=true;
        Clear();
        _stop.Cancel();
        _stop.Dispose();
    }
}

public partial class MainWindow
{
    private readonly Dictionary<AiApp,TemperatureShare> _shares=[];
    private readonly Dictionary<AiApp,CheckBox> _switches=[];
    private readonly Dictionary<AiApp,TextBlock> _notices=[];
    private readonly DispatcherTimer _copied=new(){Interval=TimeSpan.FromSeconds(2)};
    private TemperatureReport? _latestReport;
    private bool _setupBusy;

    // Preserve the original Codex opt-in. New clients default to off.
    private static string SharingKey(AiApp app)=>@"Software\SimpleFans\"+app;

    private void PrepareAiApps()
    {
        foreach(var app in Enum.GetValues<AiApp>())
        {
            var toggle=new CheckBox {Tag=app,Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            toggle.SetResourceReference(StyleProperty,"Switch");
            AutomationProperties.SetName(toggle,"Share temperatures with "+app.Label());
            toggle.Click+=SharingClicked;
            _switches.Add(app,toggle);
            var label=new TextBlock {Text=app.Label(),FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
            var notice=new TextBlock {Visibility=Visibility.Collapsed,FontSize=13,TextWrapping=TextWrapping.Wrap,
                Margin=new Thickness(0,3,0,0)};
            AutomationProperties.SetLiveSetting(notice,AutomationLiveSetting.Polite);
            _notices.Add(app,notice);
            var text=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Children={label,notice}};
            DockPanel.SetDock(toggle,Dock.Right);
            var row=new DockPanel {MinHeight=36,Margin=new Thickness(0,9,0,9),Children={toggle,text}};
            var line=new Border {BorderThickness=new Thickness(0,AppRows.Children.Count==0 ? 0 : 1,0,0),Child=row};
            line.SetResourceReference(Border.BorderBrushProperty,"Line");
            AppRows.Children.Add(line);
        }
        _copied.Tick+=(_,_)=>{ _copied.Stop(); CopyTemps.Content="Copy temps"; };
    }

    private void ManageAppsClicked(object sender,RoutedEventArgs args)=>AiNav.IsChecked=true;

    private void PrepareSharing()
    {
        if(!_savePreferences) return;
        foreach(var app in _switches.Keys)
        {
            try
            {
                using var key=Registry.CurrentUser.OpenSubKey(SharingKey(app));
                if(key?.GetValue("Enabled") is 1) StartSharing(app);
            }
            catch(Exception ex) when(SharingFailure(ex)) { SharingError(app,ex); }
        }
    }
    private static bool SharingFailure(Exception ex)=>ex is IOException or SecurityException or
        UnauthorizedAccessException or InvalidOperationException;

    private void ShareReadings(Temperature[] sensors,long sampleTick)
    {
        _latestReport=TemperatureShare.Snapshot(sensors,sampleTick);
        CopyTemps.IsEnabled=_latestReport!=null;
        foreach(var (app,endpoint) in _shares)
        {
            endpoint.Publish(_latestReport);
            if(endpoint.HasDelivered && _notices[app].Text==SetupMessage(CodexSetupResult.Added)) Notice(app);
        }
    }
    private void ClearSharedReadings()
    {
        _latestReport=null;
        CopyTemps.IsEnabled=false;
        foreach(var endpoint in _shares.Values) endpoint.Clear();
    }
    internal string? CopyText(long now)=>!_closing && !_stale && !_asleep &&
        _latestReport is {} sample && sample.Current(now)
            ? $"SimpleFans · {sample.SampledAtUtc.ToLocalTime():g}\n"+sample.Format() : null;
    private void CopyTempsClicked(object sender,RoutedEventArgs e)
    {
        if(_readOnlyPreview) return;
        _copied.Stop();
        try
        {
            var text=CopyText(Environment.TickCount64);
            if(text==null) CopyTemps.Content="No readings";
            else
            {
                Clipboard.SetText(text);
                CopyTemps.Content="Copied";
            }
        }
        catch(System.Runtime.InteropServices.ExternalException ex)
        {
            Trace.TraceWarning("Clipboard unavailable. "+ex.Message);
            CopyTemps.Content="Try again";
        }
        _copied.Start();
    }

    internal void Notice(AiApp app,string message="",bool warning=false)
    {
        var text=_notices[app];
        text.Text=message;
        text.SetResourceReference(TextBlock.ForegroundProperty,warning ? "WarmText" : "TextSoft");
        text.Visibility=message.Length>0 ? Visibility.Visible : Visibility.Collapsed;
    }
    internal static string SetupMessage(CodexSetupResult status)=>status switch
    {
        CodexSetupResult.Added=>"Reopen the app to finish.",
        CodexSetupResult.CodexMissing=>"Install Codex first.",
        CodexSetupResult.ProfileMissing=>"Open the app once, then try again.",
        CodexSetupResult.ProfileBusy=>"Close the app and try again.",
        CodexSetupResult.Disabled=>"Enable SimpleFans in the app.",
        CodexSetupResult.Conflict=>"Another connection uses this name.",
        CodexSetupResult.InvalidConfig=>"Check the app’s settings.",
        CodexSetupResult.TimedOut=>"No reply. Close the app and retry.",
        CodexSetupResult.Elevated=>"Use a normal Windows session for setup.",
        _=>"Couldn’t connect. Close the app and retry."
    };

    private async void SharingClicked(object sender,RoutedEventArgs e)
    {
        if(sender is not CheckBox {Tag:AiApp app} toggle) return;
        bool enabled=toggle.IsChecked==true;
        toggle.IsChecked=_shares.ContainsKey(app);
        if(!_savePreferences || _closing || (enabled && _setupBusy)) return;
        if(!enabled)
        {
            Notice(app);
            SetSharing(app,false);
            return;
        }
        // One setup can install the shared reader at a time. Already active
        // clients can still be switched off while setup is in progress.
        _setupBusy=true;
        RefreshSharing();
        Notice(app,"Connecting…");
        try
        {
            var status=await CodexConnection.Connect(app);
            if(_closing) return;
            if(status is CodexSetupResult.Added or CodexSetupResult.AlreadyAdded)
            {
                if(SetSharing(app,true)) Notice(app,status==CodexSetupResult.Added ? SetupMessage(status) : "");
            }
            else Notice(app,SetupMessage(status),true);
        }
        catch(Exception ex)
        {
            Trace.TraceError($"Could not connect {app}. "+ex);
            Notice(app,"Close the app and try again.",true);
        }
        finally
        {
            _setupBusy=false;
            RefreshSharing();
        }
    }
    private bool SetSharing(AiApp app,bool enabled)
    {
        try
        {
            if(enabled) StartSharing(app); else StopSharing(app);
            using var key=Registry.CurrentUser.CreateSubKey(SharingKey(app));
            key.SetValue("Enabled",enabled ? 1 : 0,RegistryValueKind.DWord);
            return true;
        }
        catch(Exception ex) when(SharingFailure(ex)) { SharingError(app,ex); return false; }
    }
    private void RefreshSharing()=>ShowSharingState(_shares.Keys,_setupBusy);
    internal void ShowSharingState(IReadOnlyCollection<AiApp> active,bool connecting=false)
    {
        foreach(var (app,toggle) in _switches)
        {
            bool enabled=active.Contains(app);
            toggle.IsChecked=enabled;
            toggle.IsEnabled=!connecting || enabled;
        }
        SharingSummary.Text=active.Count switch
        {
            0=>"Temperatures only",
            1=>"Sharing with "+active.Single().Label(),
            _=>$"Sharing with {active.Count} apps"
        };
    }
    private void StartSharing(AiApp app)
    {
        if(_shares.ContainsKey(app)) return;
        var endpoint=new TemperatureShare(TemperatureReport.PipeFor(app));
        endpoint.Publish(_latestReport);
        _shares.Add(app,endpoint);
        RefreshSharing();
        _=ObserveSharing(app,endpoint);
    }
    private async Task ObserveSharing(AiApp app,TemperatureShare endpoint)
    {
        try { await endpoint.Completion; }
        catch(Exception ex)
        {
            if(_shares.GetValueOrDefault(app)==endpoint) SharingError(app,ex);
            else Trace.TraceError($"Temperature sharing stopped for {app}. "+ex);
        }
    }
    private void StopSharing(AiApp app)
    {
        if(_shares.Remove(app,out var endpoint)) endpoint.Dispose();
        RefreshSharing();
    }
    private void StopSharing()
    {
        _copied.Stop();
        foreach(var app in _shares.Keys.ToArray()) StopSharing(app);
    }
    private void SharingError(AiApp app,Exception error)
    {
        StopSharing(app);
        Trace.TraceError($"Temperature sharing failed for {app}. "+error);
        Notice(app,"Sharing stopped. Couldn’t save the setting.",true);
    }
}
