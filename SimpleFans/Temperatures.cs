using System.Text.Json.Serialization;
using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;

namespace SimpleFans;

internal enum Part { Processor, Cores, Graphics, HotSpot, GraphicsMemory, Socket, Board, Drive, Memory, Chipset, Coolant }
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
        Part.Chipset => (75,85),
        Part.Coolant => (45,55),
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
    internal static float? Fresh(ISensor? s)=>s?.Min.HasValue==true && s.Value is >=1 and <=130 ? s.Value : null;
    private static ISensor[] Probes(IHardware source)=>source.Sensors
        .Where(s=>s.SensorType==SensorType.Temperature).OrderBy(s=>s.Index).ToArray();
    private static float? Find(ISensor[] probes,params string[] choices)
    {
        foreach(string name in choices)
            foreach(var s in probes)
                if(s.Name.Equals(name,StringComparison.OrdinalIgnoreCase) && Fresh(s) is {} value) return value;
        return null;
    }
    internal static string Suffix(int index)=>index==0 ? "" : "."+(index+1);

    public float? Processor(IHardware cpu,int index,int count)
    {
        var temps=Probes(cpu);
        string suffix=Suffix(index),number=count>1 ? " "+(index+1) : "";
        float? package=Find(temps,"Core (Tctl/Tdie)","CPU Package","Core (Tdie)","CPU Core","Core (Tctl)","CPU");
        // Intel publishes both actual temperatures and the distance to its
        // thermal limit. Never mistake a distance, threshold or offset for heat.
        var cores=temps.Where(s=>System.Text.RegularExpressions.Regex.IsMatch(s.Name,
            @"^(?:(?:CPU |P-|E-)?Core #?\d+|Core Max|Core)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        var groups=temps.Where(s=>s.Name.StartsWith("CCD",StringComparison.OrdinalIgnoreCase) &&
            s.Name.Length>3 && char.IsDigit(s.Name[3])).ToArray();
        float? hottest=cores.Select(Fresh).Max();
        float? chiplet=groups.Select(Fresh).Max();
        Add(_current,"processor"+suffix,"Processor"+number,Part.Processor,package ?? hottest ?? chiplet);
        if(groups.Length>0)
        {
            for(int i=0;i<groups.Length;i++)
                Add(_current,"cores"+i+suffix,"Processor"+number+" cores"+(groups.Length>1 ? " "+(i+1) : ""),
                    Part.Cores,Fresh(groups[i]));
        }
        else if(package.HasValue)
            Add(_current,"cores0"+suffix,"Hottest core"+number,Part.Cores,hottest);
        return new[]{package,hottest,chiplet,Find(temps,"Core (Tctl)")}.Max();
    }

    public (float? Core,float? HotSpot,float? Memory) Graphics(IHardware gpu,int index,int count,float? driverCore=null)
    {
        string suffix=Suffix(index),number=count>1 ? " "+(index+1) : "";
        var temps=Probes(gpu);
        var core=Find(temps,"GPU Core","GPU Temperature","GPU","GPU Package");
        if(driverCore is >=1 and <=130 && (!core.HasValue || driverCore>core)) core=driverCore;
        var spot=Find(temps,"GPU Hot Spot","GPU Hotspot","GPU Junction","Hot Spot");
        Add(_current,"graphics"+suffix,count==1 ? "Graphics card" : "Graphics"+number,Part.Graphics,core);
        Add(_current,"hotspot"+suffix,"Graphics"+number+" hot spot",Part.HotSpot,spot);
        float? memory=null;
        foreach(var t in temps.Where(s=>s.Name is "GPU Memory" or "GPU Memory Junction" or "GPU Memory Temperature"))
        {
            var value=Fresh(t);
            if(!memory.HasValue || value>memory) memory=value;
            Add(_current,"gmem"+t.Index+suffix,"Graphics"+number+(t.Name=="GPU Memory Junction" ? " memory hot spot" : " memory"),
                Part.GraphicsMemory,value);
        }
        return (core,spot,memory);
    }

    public void Board(IHardware board,int index)
    {
        // Board layouts do not share sensor numbers. Only use named inputs.
        // Unlabelled auxiliary pins can float above 90 °C on an idle PC.
        var temps=Probes(board);
        string suffix=Suffix(index),number=index==0 ? "" : " "+(index+1);
        Add(_current,"socket"+suffix,"Processor base"+number,Part.Socket,
            Find(temps,"CPU Socket","CPU","CPUTIN","CPU Proximity","CPU Temperature"));
        Add(_current,"board"+suffix,"Main board"+number,Part.Board,
            Find(temps,"Motherboard","Mainboard","System","System 1","SYSTIN","Motherboard Temperature"));
        Add(_current,"chipset"+suffix,"Chipset"+number,Part.Chipset,Find(temps,"Chipset","PCH","Southbridge"));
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
    private readonly Computer _computer;
    private readonly IHardware[] _drives;
    private readonly Task _memoryScan;
    private Task<Temperature[]>? _query;
    private long _started=-5000;
    private long _readAt=-5000;
    private Temperature[] _cache=[];

    internal DeviceInfo[] Devices {get;}
    public ExtraThermometers(Computer computer)
    {
        _computer=computer;
        // BeginRead already limits calls. A second timer could skip an update
        // after the start of a query was delayed by the Windows thread pool.
        StorageDevice.ThrottleInterval=TimeSpan.Zero;
        try { computer.IsStorageEnabled=true; }
        catch(Exception ex) { Trace.TraceWarning("Drive monitoring unavailable. "+ex.Message); }
        _drives=computer.Hardware.Where(h=>h.HardwareType==HardwareType.Storage).ToArray();
        Devices=HardwareInventory.FromSensors(_drives);
        _memoryScan=Task.Run(()=>
        {
            try { computer.IsMemoryEnabled=true; }
            catch(Exception ex) { Trace.TraceWarning("Memory monitoring unavailable. "+ex.Message); }
        });
        _started=Environment.TickCount64;
        _cache=Read();
        _readAt=_started;
    }

    internal static void AddDrive(IHardware disk,int index,int count,List<Temperature> items)
    {
        // NVMe lists its warning and critical limits as temperature sensors.
        // Read only the composite and individual thermometers.
        var sensors=disk.Sensors.Where(s=>s.SensorType==SensorType.Temperature &&
            (s.Name is "Temperature" or "Composite Temperature" ||
             s.Name.StartsWith("Temperature #",StringComparison.Ordinal))).OrderBy(s=>s.Index).ToArray();
        string name=count==1 ? "Storage drive" : "Drive "+(index+1);
        foreach(var s in sensors)
            TemperatureList.Add(items,$"drive{index}.{s.Index}",s.Index==0 ? name : name+" · "+s.Index,
                Part.Drive,TemperatureList.Fresh(s));
    }

    internal static void AddMemory(IHardware ram,int index,List<Temperature> items)
    {
        // Resolution and alarm limits are also marked as temperatures.
        // Only index 0 is a live module reading on this version of LHM.
        var t=ram.Sensors.FirstOrDefault(s=>s.SensorType==SensorType.Temperature && s.Index==0);
        TemperatureList.Add(items,"memory"+index,"Memory "+(index+1),Part.Memory,TemperatureList.Fresh(t));
    }

    private Temperature[] Read()
    {
        var items=new List<Temperature>();
        for(int i=0;i<_drives.Length;i++)
        {
            try
            {
                FanDiscovery.Update(_drives[i]);
                AddDrive(_drives[i],i,_drives.Length,items);
            }
            catch(Exception ex) { Trace.TraceWarning("Drive sensor unavailable. "+ex.Message); }
        }
        if(!_memoryScan.IsCompletedSuccessfully) return items.ToArray();
        // The library can add modules later when Windows finishes loading its drivers.
        var memory=_computer.Hardware.Where(h=>h.HardwareType==HardwareType.Memory &&
            h.Identifier.ToString().StartsWith("/memory/dimm/",StringComparison.OrdinalIgnoreCase)).ToArray();
        for(int i=0;i<memory.Length;i++)
        {
            try
            {
                FanDiscovery.Update(memory[i]);
                AddMemory(memory[i],i,items);
            }
            catch(Exception ex) { Trace.TraceWarning("Memory sensor unavailable. "+ex.Message); }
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
            if(_query.IsFaulted) Trace.TraceWarning("Drive or memory scan failed. "+_query.Exception);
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
        try { return Task.WaitAll([_memoryScan,_query ?? Task.CompletedTask],1250); }
        catch(AggregateException ex) { Trace.TraceWarning("Sensor query stopped. "+ex.Message); return _memoryScan.IsCompleted && _query?.IsCompleted!=false; }
    }
}
