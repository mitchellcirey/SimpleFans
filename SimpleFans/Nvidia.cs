using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace SimpleFans;

internal readonly record struct GraphicsReading(int? Rpm,int? Percent,IFanDrive Drive,bool Available);
internal interface IGraphicsFans
{
    (float? Degrees,GraphicsReading[] Fans) Read();
}

internal interface INvidiaDriver
{
    int? Policy(uint fan);
    int Set(uint fan,uint percent);
    int Default(uint fan);
}

// NVML changes a fan's policy when setting a speed. Only take ownership from
// the driver's automatic mode, and verify the return to Auto on every exit.
internal sealed class NvidiaFan(INvidiaDriver driver,uint index,int min) : IFanDrive
{
    private bool _rejected;
    public int Minimum=>Math.Max(45,min);
    public int Maximum=>100;
    public bool Owned {get;private set;}
    public bool Available=>!_rejected && driver.Policy(index)==(Owned ? 1 : 0);

    public void Apply(int percent)
    {
        if(percent<Minimum || percent>Maximum || !Available)
            throw new InvalidOperationException("NVIDIA fan unavailable.");
        int result=driver.Set(index,(uint)percent);
        if(result!=0)
        {
            _rejected=true;
            Owned|=driver.Policy(index)==1;
            throw new InvalidOperationException($"NVIDIA declined fan control ({result}).");
        }
        Owned=true;
        if(driver.Policy(index)!=1)
        {
            _rejected=true;
            throw new InvalidOperationException("Manual cooling was not confirmed.");
        }
    }

    public void Restore()
    {
        if(!Owned) return;
        if(driver.Policy(index)!=0)
        {
            int result=driver.Default(index);
            if(result!=0 || driver.Policy(index)!=0)
                throw new InvalidOperationException($"NVIDIA did not confirm Auto ({result}).");
        }
        Owned=false;
    }
}

internal sealed class NvidiaSession : IDisposable
{
    // Only use the installed system driver. Never search the working directory.
    private const string Dll="nvml.dll";
    [StructLayout(LayoutKind.Sequential)]
    private struct RpmInfo { public uint Version,Fan,Speed; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll,ExactSpelling=true)]
    private static extern int nvmlDeviceGetName(nint device,[Out] byte[] name,uint length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetNumFans(nint device,out uint count);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetMinMaxFanSpeed(nint device,out uint min,out uint max);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetTemperature(nint device,uint sensor,out uint temperature);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetFanSpeed_v2(nint device,uint index,out uint percent);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetFanSpeedRPM(nint device,ref RpmInfo speed);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceGetFanControlPolicy_v2(nint device,uint index,out uint policy);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceSetFanSpeed_v2(nint device,uint index,uint percent);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)]
    private static extern int nvmlDeviceSetDefaultFanSpeed_v2(nint device,uint index);

    private sealed class Card : IGraphicsFans,INvidiaDriver
    {
        private readonly nint _handle;
        private readonly NvidiaFan[] _fans;
        internal Card(nint handle,uint count,int minimum)
        {
            _handle=handle;
            _fans=Enumerable.Range(0,(int)count).Select(i=>new NvidiaFan(this,(uint)i,minimum)).ToArray();
        }
        public int? Policy(uint index)=>nvmlDeviceGetFanControlPolicy_v2(_handle,index,out uint p)==0 && p<=1 ? (int)p : null;
        public int Set(uint index,uint percent)=>nvmlDeviceSetFanSpeed_v2(_handle,index,percent);
        public int Default(uint index)=>nvmlDeviceSetDefaultFanSpeed_v2(_handle,index);

        public (float? Degrees,GraphicsReading[] Fans) Read()
        {
            float? core=nvmlDeviceGetTemperature(_handle,0,out uint temp)==0 && temp is >=5 and <=125 ? temp : null;
            var readings=new GraphicsReading[_fans.Length];
            for(uint i=0;i<_fans.Length;i++)
            {
                var info=new RpmInfo {Version=(1u<<24)|(uint)Marshal.SizeOf<RpmInfo>(),Fan=i};
                int? rpm=nvmlDeviceGetFanSpeedRPM(_handle,ref info)==0 && info.Speed<=16000 ? (int)info.Speed : null;
                int? percent=nvmlDeviceGetFanSpeed_v2(_handle,i,out uint value)==0 && value<=100 ? (int)value : null;
                readings[i]=new(rpm,percent,_fans[i],_fans[i].Available && rpm.HasValue && percent.HasValue);
            }
            return (core,readings);
        }
    }

    private bool _started;
    internal Dictionary<IHardware,IGraphicsFans> Cards {get;}=new(ReferenceEqualityComparer.Instance);
    internal NvidiaSession(IHardware[] nodes)
    {
        var gpus=nodes.Where(h=>h.HardwareType==HardwareType.GpuNvidia).ToArray();
        if(gpus.Length==0) return;
        try
        {
            if(!NativeLibrary.TryLoad(Dll,typeof(NvidiaSession).Assembly,DllImportSearchPath.System32,out var library)) return;
            try
            {
                if(!NativeLibrary.TryGetExport(library,nameof(nvmlShutdown),out _) ||
                   !NativeLibrary.TryGetExport(library,nameof(nvmlDeviceSetFanSpeed_v2),out _) ||
                   !NativeLibrary.TryGetExport(library,nameof(nvmlDeviceSetDefaultFanSpeed_v2),out _)) return;
            }
            finally { NativeLibrary.Free(library); }

            if(nvmlInit_v2()!=0) return;
            _started=true;
            if(nvmlDeviceGetCount_v2(out uint count)!=0 || count is 0 or >32) return;
            var names=new List<(string Name,nint Handle)>();
            for(uint i=0;i<count;i++)
            {
                var name=new byte[128];
                if(nvmlDeviceGetHandleByIndex_v2(i,out nint handle)!=0 || handle==0 ||
                    nvmlDeviceGetName(handle,name,(uint)name.Length)!=0) return;
                names.Add((Encoding.UTF8.GetString(name).TrimEnd('\0').Trim(),handle));
            }
            // LHM and NVML are free to enumerate GPUs in different orders.
            // Never bind a control to an ambiguous name or guess a cooler index.
            foreach(var gpu in gpus)
            {
                bool Match(string name)=>gpu.Name.Trim().Equals(name.Trim(),StringComparison.OrdinalIgnoreCase);
                if(gpus.Count(g=>Match(g.Name))!=1 || names.Count(x=>Match(x.Name))!=1) continue;
                var handle=names.Single(x=>Match(x.Name)).Handle;
                if(nvmlDeviceGetNumFans(handle,out uint fans)!=0 || fans is 0 or >16 ||
                    nvmlDeviceGetMinMaxFanSpeed(handle,out uint min,out uint max)!=0 || min>=100 || max!=100) continue;
                var card=new Card(handle,fans,(int)min);
                var probe=card.Read();
                if(probe.Degrees.HasValue && probe.Fans.All(f=>f.Available)) Cards.Add(gpu,card);
            }
        }
        catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { Trace.TraceWarning("NVIDIA fan control unavailable. "+ex.Message); }
    }
    public void Dispose()
    {
        if(!_started) return;
        _started=false;
        if(nvmlShutdown()!=0) Trace.TraceWarning("NVIDIA monitoring did not shut down normally.");
    }
}
