using System.Text.Json.Serialization;
using System.Management;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;

namespace SimpleFans;

internal enum Part { Processor, Cores, Graphics, HotSpot, GraphicsMemory, Socket, Board, Drive, Memory }
internal enum Heat { Missing, Normal, Warm, Hot }

internal sealed record Temperature(string Id,string Name,Part Part,float? Celsius)
{
    // Deliberately early warnings, not claims about a part's exact failure point.
    // All decisions use Celsius. Changing display units cannot change a warning.
    [JsonIgnore] public (int Warm,int Hot) Limits => Part switch
    {
        Part.Processor or Part.Cores => (75,85),
        Part.Graphics => (75,85),
        Part.HotSpot => (90,100),
        Part.GraphicsMemory => (85,95),
        Part.Socket => (65,78),
        Part.Board => (55,70),
        Part.Drive => (55,65),
        Part.Memory => (60,75),
        _ => (70,85)
    };
    [JsonIgnore] public Heat Level => Celsius switch
    {
        not (>=1 and <=130) => Heat.Missing,
        var t when t>=Limits.Hot => Heat.Hot,
        var t when t>=Limits.Warm => Heat.Warm,
        _=>Heat.Normal
    };
    public static string Display(float degrees,bool useF)
    {
        double value=useF ? degrees*1.8+32 : degrees;
        return $"{Math.Round(value,MidpointRounding.AwayFromZero):0}°{(useF ? 'F' : 'C')}";
    }
    public string Value(bool useF) => Level==Heat.Missing ? "—" : Display(Celsius!.Value,useF);
}

internal sealed class TemperatureList
{
    private readonly Dictionary<string,Temperature> _readings=[];
    private readonly List<Temperature> _current=[];

    public static void Add(List<Temperature> to,string id,string name,Part part,float? value)
    {
        if(value is >=1f and <=130f) to.Add(new(id,name,part,value));
    }
    internal void Clear() => _current.Clear();
    public void Processor(IHardware cpu,float? primary)
    {
        Add(_current,"processor","Processor",Part.Processor,primary);
        var groups=cpu.Sensors.Where(s=>s.SensorType==SensorType.Temperature &&
            s.Name.StartsWith("CCD",StringComparison.OrdinalIgnoreCase)).OrderBy(s=>s.Index).ToArray();
        for(int i=0;i<groups.Length;i++)
            Add(_current,"cores"+i,groups.Length==1 ? "Processor cores" : "Processor cores "+(i+1),
                Part.Cores,groups[i].Value);
    }
    public void Graphics(IHardware gpu,float? core,float? spot)
    {
        Add(_current,"graphics","Graphics card",Part.Graphics,core);
        Add(_current,"hotspot","Graphics hot spot",Part.HotSpot,spot);
        foreach(var t in gpu.Sensors.Where(s=>s.SensorType==SensorType.Temperature &&
           s.Name.Contains("Memory",StringComparison.OrdinalIgnoreCase)))
            Add(_current,"gmem"+t.Index,"Graphics memory",Part.GraphicsMemory,t.Value);
    }
    public void Board(IHardware board)
    {
        // The NCT6779D maps CPUTIN and SYSTIN to 1 and 2. Unidentified auxiliary
        // inputs can float at 80-100 C even on a cool PC. Never alarm on those.
        var temps=board.Sensors.Where(s=>s.SensorType==SensorType.Temperature).ToArray();
        Add(_current,"socket","Processor base",Part.Socket,temps.FirstOrDefault(s=>s.Index==1)?.Value);
        Add(_current,"board","Main board",Part.Board,temps.FirstOrDefault(s=>s.Index==2)?.Value);
    }
    public Temperature[] Finish(Temperature[] others)
    {
        foreach(var key in _readings.Keys.ToArray()) _readings[key]=_readings[key] with {Celsius=null};
        foreach(var t in _current) _readings[t.Id]=t;
        foreach(var t in others) _readings[t.Id]=t;
        return _readings.Values.OrderBy(t=>t.Part).ThenBy(t=>t.Id).ToArray();
    }
}

// A slow drive query must never hold up CPU and graphics fan controls.
internal sealed class ExtraThermometers
{
    private readonly IHardware[] _drives,_memory;
    private Task<Temperature[]>? _query;
    private long _started=-5000;
    private long _readAt=-5000;
    private Temperature[] _cache=[];

    // These two stock DDR4 models returned no readable temperature in the
    // physical sensor check. Avoid an expensive SMBus scan on each launch.
    // Windows can report a RAM change cheaply. Probe any other model normally.
    private static bool HasUntriedMemory()
    {
        try
        {
            using var search=new ManagementObjectSearcher("SELECT PartNumber FROM Win32_PhysicalMemory");
            using var modules=search.Get();
            int known=0;
            foreach(ManagementBaseObject m in modules)
            {
                using(m)
                {
                    string number=(m["PartNumber"] as string ?? "").Replace(" ","").Trim('\0').ToUpperInvariant();
                    if(number is not ("CMK32GX4M2E3200C16" or "CL16-18-18D4-3200")) return true;
                    known++;
                }
            }
            return known==0;
        }
        catch { return true; }
    }

    public ExtraThermometers(Computer computer)
    {
        // The Samsung 870 EVO exposes one thermometer for all its partitions.
        StorageDevice.ThrottleInterval=TimeSpan.FromMilliseconds(850);
        try { computer.IsStorageEnabled=true; } catch { }
        if(HasUntriedMemory()) try { computer.IsMemoryEnabled=true; } catch { }
        _drives=computer.Hardware.Where(h=>h.HardwareType==HardwareType.Storage).ToArray();
        _memory=computer.Hardware.Where(h=>h.HardwareType==HardwareType.Memory &&
            h.Identifier.ToString().StartsWith("/memory/dimm/",StringComparison.OrdinalIgnoreCase)).ToArray();
        _cache=Read();
        _readAt=_started=Environment.TickCount64;
    }
    private Temperature[] Read()
    {
        var items=new List<Temperature>();
        for(int i=0;i<_drives.Length;i++)
        {
            try
            {
                var disk=_drives[i];
                disk.Update();
                var sensors=disk.Sensors.Where(s=>s.SensorType==SensorType.Temperature &&
                    !s.Name.Contains("Limit",StringComparison.OrdinalIgnoreCase)).OrderBy(s=>s.Index).ToArray();
                string name=_drives.Length==1 ? "Storage drive" : "Drive "+(i+1);
                foreach(var s in sensors)
                    TemperatureList.Add(items,$"drive{i}.{s.Index}",
                        sensors.Length==1 ? name : name+" · "+(s.Index+1),Part.Drive,s.Value);
            }
            catch { }
        }
        for(int i=0;i<_memory.Length;i++)
        {
            try
            {
                var ram=_memory[i];
                ram.Update();
                // Resolution and alarm limits are also marked as temperatures.
                // Only index 0 is a live module reading on this version of LHM.
                var t=ram.Sensors.FirstOrDefault(s=>s.SensorType==SensorType.Temperature && s.Index==0);
                TemperatureList.Add(items,"memory"+i,"Memory "+(i+1),Part.Memory,t?.Value);
            }
            catch { }
        }
        return items.ToArray();
    }
    public void BeginRead()
    {
        long now=Environment.TickCount64;
        Collect();
        if(_query==null && now-_started>=900)
        {
            _started=now;
            _query=Task.Run(Read);
        }
    }
    private void Collect()
    {
        if(_query is {IsCompleted:true})
        {
            _cache=_query.IsCompletedSuccessfully ? _query.Result : [];
            _readAt=_started;
            _query=null;
        }
    }
    public Temperature[] Latest()
    {
        Collect();
        return Environment.TickCount64-_readAt>3500 ? [] : _cache;
    }
    public bool WaitForCompletion()
    {
        try { return _query==null || _query.Wait(1250); }
        catch { return true; }
    }
}
