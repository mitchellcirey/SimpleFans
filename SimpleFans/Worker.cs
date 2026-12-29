using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace SimpleFans;

// Hardware lives in a separate copy of this same executable. Only the launching
// window holds the write end of the command pipe. EOF or loss of the window's
// heartbeat relinquishes all manual controls, even if the window crashed.
internal static class Worker
{
    public static int Run(int ownerId, IHardwareSet? devices=null)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 1;
        using var owner=Process.GetProcessById(ownerId);
        if(owner.HasExited || owner.Id==Environment.ProcessId ||
           !string.Equals(owner.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))
            return 1;
        using var instance=new Mutex(true,devices==null ? @"Global\SimpleFans.Controller.09DD6EED"
            : @"Local\SimpleFans.TestController."+ownerId,out bool first);
        if(!first) return 4;
        using var input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false));
        using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) { AutoFlush=true };
        var messages=new BlockingCollection<Request>(64);
        var receiver=new Thread(() =>
        {
            try
            {
                while(input.ReadLine() is string line && line.Length<=300)
                {
                    var r=JsonSerializer.Deserialize<Request>(line);
                    if(r==null || !messages.TryAdd(r) || r.Kind=="close") break;
                }
            }
            catch { }
            finally { messages.CompleteAdding(); }
        }) { IsBackground=true, Name="Window connection" };
        receiver.Start();
        var loop=new ControlLoop(devices ?? new HardwareSet());
        try
        {
            long next=0, beat=Environment.TickCount64;
            bool awake=true;
            while(!owner.HasExited && !messages.IsCompleted)
            {
                long now=Environment.TickCount64;
                int wait=(int)Math.Clamp(next-now,0,1000);
                messages.TryTake(out var command,wait);
                now=Environment.TickCount64;
                if(command?.Kind=="close" || owner.HasExited || messages.IsCompleted) break;
                if(now-beat>7000)
                {
                    loop.Reset(now);
                    awake=false;
                    if(now-beat>14000) break;
                    if(command?.Kind is "set" or "full") command=null;
                }
                if(command?.Kind=="reset") awake=false;
                if(command?.Kind=="ping") awake=true;
                if(command!=null) beat=now;
                if((command==null || command.Kind=="ping") && now<next) continue;
                var frame=loop.Tick(command,now,awake);
                next=Math.Max(now+1000,Environment.TickCount64+100);
                output.WriteLine(JsonSerializer.Serialize(frame));
            }
        }
        catch { return 2; }
        finally { loop.Dispose(); }
        return loop.NeedsRestore ? 3 : 0;
    }
}

internal sealed class WorkerLink : IDisposable
{
    private Process? _process;
    private int _nextSerial;
    private volatile bool _stopping;
    public event Action<Snapshot>? Changed;
    public event Action<int>? Lost;
    public bool Start()
    {
        var info=new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute=false,
            RedirectStandardInput=true,
            RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),
            StandardOutputEncoding=new UTF8Encoding(false),
            CreateNoWindow=true,
            WorkingDirectory=Environment.SystemDirectory
        };
        info.ArgumentList.Add("--watch");
        info.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var p=Process.Start(info);
        if(p==null) return false;
        _process=p;
        p.StandardInput.AutoFlush=true;
        _=Task.Run(async () =>
        {
            int code=2;
            try
            {
                while(await p.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line)
                {
                    if(_stopping) continue;
                    if(JsonSerializer.Deserialize<Snapshot>(line) is { } frame) Changed?.Invoke(frame);
                }
                if(p.WaitForExit(4000)) code=p.ExitCode;
            }
            catch { }
            if(!_stopping) Lost?.Invoke(code);
        });
        return true;
    }
    public int Send(string kind, int id=0, int speed=0)
    {
        if(_stopping || _process==null) return -1;
        try
        {
            var r=new Request(kind,id,speed,++_nextSerial);
            _process.StandardInput.WriteLine(JsonSerializer.Serialize(r));
            return r.Serial;
        }
        catch { return -1; }
    }
    public int Stop()
    {
        if(_stopping || _process==null) return 0;
        _stopping=true;
        var p=_process;
        try
        {
            try
            {
                p.StandardInput.WriteLine(JsonSerializer.Serialize(new Request("close")));
                p.StandardInput.Close();
            }
            catch { }
            // Never force-kill the helper. It must finish restoring cooling.
            return p.WaitForExit(5500) ? p.ExitCode : 5;
        }
        finally { p.Dispose(); _process=null; }
    }
    public void Dispose() => Stop();
}
