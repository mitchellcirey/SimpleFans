using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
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

    public void Publish(Temperature[] sensors,long sampleTick)
    {
        var readings=sensors.Where(t=>t.Level!=Heat.Missing)
            .Select(t=>new TemperatureValue(t.Name,t.Celsius!.Value,t.Level.ToString())).ToArray();
        long age=Environment.TickCount64-sampleTick;
        _latest=readings.Length==0 || age is <0 or >3500 ? null :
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
                    try { await pipe.WriteAsync(payload,timeout.Token).ConfigureAwait(false); }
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
    private const string CodexKey=@"Software\SimpleFans\Codex";
    private TemperatureShare? _share;

    private void PrepareSharing()
    {
        if(!_savePreferences) return;
        try
        {
            using var key=Registry.CurrentUser.OpenSubKey(CodexKey);
            if(key?.GetValue("Enabled") is 1) StartSharing();
        }
        catch(Exception ex) when(ex is IOException or SecurityException or UnauthorizedAccessException or InvalidOperationException)
        { SharingError(ex); }
    }
    private async void ConnectCodexClicked(object sender,RoutedEventArgs e)
    {
        if(!_savePreferences || _closing || !ConnectCodex.IsEnabled) return;
        ConnectCodex.IsEnabled=CodexSwitch.IsEnabled=false;
        ConnectCodex.Content="Connecting…";
        try
        {
            var status=await CodexConnection.Connect();
            if(_closing) return;
            if(status is CodexSetupResult.Added or CodexSetupResult.AlreadyAdded)
            {
                if(SetSharing(true) && status==CodexSetupResult.Added)
                    CodexStatus.Text="Reopen Codex to finish.";
                return;
            }
            CodexStatus.Text=status switch
            {
                CodexSetupResult.CodexMissing=>"Install Codex first.",
                CodexSetupResult.Disabled=>"Enable SimpleFans in Codex.",
                CodexSetupResult.Conflict=>"Another connection uses this name.",
                CodexSetupResult.InvalidConfig=>"Check your Codex settings.",
                CodexSetupResult.TimedOut=>"No reply. Reopen Codex and retry.",
                CodexSetupResult.Elevated=>"Open Codex without administrator rights.",
                _=>"Couldn’t connect. Reopen Codex and retry."
            };
        }
        catch(Exception ex)
        {
            Trace.TraceError("Codex setup failed. "+ex);
            CodexStatus.Text="Setup failed. Try reinstalling Simple Fans.";
        }
        finally
        {
            ConnectCodex.IsEnabled=CodexSwitch.IsEnabled=true;
            ShowSharingState(_share!=null);
        }
    }
    private void SharingClicked(object sender,RoutedEventArgs e)
    {
        if(_savePreferences) SetSharing(CodexSwitch.IsChecked==true);
    }
    private bool SetSharing(bool enabled)
    {
        try
        {
            if(enabled) StartSharing(); else StopSharing();
            using var key=Registry.CurrentUser.CreateSubKey(CodexKey);
            key.SetValue("Enabled",enabled ? 1 : 0,RegistryValueKind.DWord);
            return true;
        }
        catch(Exception ex) when(ex is IOException or SecurityException or UnauthorizedAccessException or InvalidOperationException)
        { SharingError(ex); return false; }
    }
    internal void ShowSharingState(bool sharing)
    {
        CodexSwitch.IsChecked=sharing;
        CodexSwitch.Visibility=sharing ? Visibility.Visible : Visibility.Collapsed;
        ConnectCodex.Content=sharing ? "Check setup" : "Connect to Codex";
    }
    private void StartSharing()
    {
        if(_share==null)
        {
            _share=new TemperatureShare(TemperatureReport.PipeName);
            _=ObserveSharing(_share);
        }
        ShowSharingState(true);
        CodexStatus.Text="Sharing live temperatures.";
    }
    private async Task ObserveSharing(TemperatureShare endpoint)
    {
        try { await endpoint.Completion; }
        catch(Exception ex)
        {
            if(_share==endpoint) SharingError(ex);
            else Trace.TraceError("Temperature sharing stopped. "+ex);
        }
    }
    private void StopSharing()
    {
        var endpoint=_share;
        _share=null;
        endpoint?.Dispose();
        ShowSharingState(false);
        CodexStatus.Text="Temperatures only.";
    }
    private void SharingError(Exception error)
    {
        StopSharing();
        Trace.TraceError("Temperature sharing failed. "+error);
        CodexStatus.Text="Sharing stopped. "+error.Message;
    }
}
