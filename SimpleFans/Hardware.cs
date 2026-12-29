using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

namespace SimpleFans;

// Nothing is saved between runs. LHM applies the previous value when it first
// switches modes. Seed that value at full cooling instead of the library's 0%.
internal sealed class SessionDefaults : ISettings
{
    public bool Contains(string name) => false;
    public string GetValue(string name, string fallback) =>
        name.EndsWith("/control/value",StringComparison.Ordinal) ? "100" : fallback;
    public void SetValue(string name,string value) { }
    public void Remove(string name) { }
}

internal readonly record struct Reading(int? Rpm,int? Percent,float? Degrees,float? HotSpot=null);
internal interface IOutput
{
    int Id { get; }
    string Name { get; }
    bool Graphics { get; }
    bool Confirmed => true;
    int Min { get; }
    int Max { get; }
    bool Supported { get; }
    bool Owned { get; }
    Reading Now { get; }
    void Set(int percent);
    void Auto();
}
internal interface IHardwareSet : IDisposable
{
    IReadOnlyList<IOutput> Outputs { get; }
    Temperature[] Temperatures => [];
    bool OtherApp { get; }
    bool BoardFound { get; }
    void Refresh();
}

internal sealed class HardwareSet : IHardwareSet
{
    private sealed class Output(int id, string name, bool graphics, IControl? control,
        Radeon? radeon, HardwareSet owner) : IOutput
    {
        private bool _owned;
        public int Id => id;
        public string Name => name;
        public bool Graphics => graphics;
        public bool Confirmed {get;set;}
        public int Min => graphics ? (radeon?.Minimum ?? 30) : Math.Max(45,(int)Math.Ceiling(control?.MinSoftwareValue ?? 45));
        public int Max => graphics ? (radeon?.Maximum ?? 100) : Math.Min(100,(int)(control?.MaxSoftwareValue ?? 100));
        public bool Supported => Min<Max && (graphics ? radeon!=null :
            control!=null && owner._isa!=null && (control.ControlMode!=ControlMode.Undefined ||
                control.SoftwareValue>=Min && control.SoftwareValue<=Max));
        public bool Owned => graphics ? radeon?.Owned==true : _owned;
        public Reading Now { get; set; }
        public void Set(int percent)
        {
            if(!Supported || percent<Min || percent>Max) throw new ArgumentOutOfRangeException(nameof(percent));
            if(graphics) { radeon!.Apply(percent); return; }
            owner.WithBus(() =>
            {
                if(control!.SoftwareValue<Min && control.ControlMode==ControlMode.Undefined)
                    throw new InvalidOperationException("Invalid start speed.");
                _owned=true;
                control.SetSoftware(percent);
                if(control.ControlMode!=ControlMode.Software || Math.Abs(control.SoftwareValue-percent)>.5)
                    throw new InvalidOperationException("The fan didn't accept that speed.");
            });
        }
        public void Auto()
        {
            if(!Owned) return;
            if(graphics) { radeon!.Restore(); return; }
            owner.WithBus(() =>
            {
                control!.SetDefault();
                if(control.ControlMode!=ControlMode.Default) throw new InvalidOperationException("Auto unavailable.");
                _owned=false;
            });
        }
    }

    private readonly Computer _computer=new(new SessionDefaults());
    private readonly List<Output> _outputs=[];
    private readonly IHardware? _board, _cpu, _gpu;
    private readonly Mutex? _isa, _pci;
    private readonly Radeon? _radeon;
    private readonly TemperatureList _temperatures=new();
    private readonly Task<ExtraThermometers>? _discovery;
    public Temperature[] Temperatures {get;private set;}=[];
    private long _lastAppCheck=-10000;
    public bool OtherApp {get;private set;}
    public bool BoardFound => _board!=null;
    public IReadOnlyList<IOutput> Outputs => _outputs;
    public HardwareSet()
    {
        try
        {
            _computer.Open();
            try { _computer.IsMotherboardEnabled=true; } catch { }
            try { _computer.IsCpuEnabled=true; } catch { }
            try { _computer.IsGpuEnabled=true; } catch { }
            var hardware=_computer.Hardware;
            // Only the NCT6779D fan layout has been tested.
            _board=hardware.Where(h=>h.HardwareType==HardwareType.Motherboard)
                .SelectMany(h=>h.SubHardware).FirstOrDefault(h=>h.HardwareType==HardwareType.SuperIO &&
                    h.Identifier.ToString().StartsWith("/lpc/nct6779d/",StringComparison.OrdinalIgnoreCase));
            _cpu=hardware.FirstOrDefault(h=>h.HardwareType==HardwareType.Cpu);
            _gpu=hardware.FirstOrDefault(h=>h.HardwareType==HardwareType.GpuAmd);
            _isa=OpenBus(@"Global\Access_ISABUS.HTP.Method");
            _pci=OpenBus(@"Global\Access_PCI");
            if(_gpu!=null)
            {
                try
                {
                    _radeon=new Radeon(_gpu.Name);
                    FanCurve existing=_radeon.Capture();
                    _radeon.Validate(existing);
                    _radeon.Validate(_radeon.Build(existing,_radeon.Minimum));
                    _radeon.Validate(_radeon.Build(existing,_radeon.Maximum));
                }
                catch { _radeon?.Dispose(); _radeon=null; }
            }
            // The main board and graphics card are ready first. Slower optional
            // probes can add readings without holding up the control window.
            _discovery=Task.Run(()=>new ExtraThermometers(_computer));
        }
        catch { Dispose(); throw; }
    }

    private static Mutex? OpenBus(string name)
    {
        try { return Mutex.OpenExisting(name); } catch { return null; }
    }
    private static void Locked(Mutex? bus, Action action)
    {
        if (bus==null) throw new InvalidOperationException("Missing sensor access.");
        bool locked;
        try { locked=bus.WaitOne(450); } catch(AbandonedMutexException) { locked=true; }
        if(!locked) throw new TimeoutException("Fan busy.");
        try { action(); } finally { bus.ReleaseMutex(); }
    }
    // LHM uses these same recursive bus locks internally with a very short
    // timeout. Take them first so a busy bus cannot silently drop a restore.
    private void WithBus(Action action) => Locked(_isa,action);

    private static bool Running(string processName)
    {
        try
        {
            var matches=Process.GetProcessesByName(processName);
            foreach(var process in matches) process.Dispose();
            return matches.Length>0;
        }
        catch { return true; }
    }
    public static bool ConflictingApp() => Running("FanControl") || Running("MSIAfterburner") ||
        Running("ATuning") || Running("ArgusMonitor");
    private static int? Read(ISensor? sensor,int upper)
    {
        float? x=sensor?.Value;
        return x.HasValue && float.IsFinite(x.Value) && x>=0 && x<=upper+.1f
            ? (int)Math.Round(x.Value) : null;
    }
    private static float? Temperature(IHardware h, params string[] names)
    {
        foreach(string name in names)
        {
            var temp=h.Sensors.FirstOrDefault(s=>s.SensorType==SensorType.Temperature &&
                s.Name.Equals(name,StringComparison.OrdinalIgnoreCase))?.Value;
            if(temp is >= 5 and <= 125) return temp;
        }
        return null;
    }
    private Output Channel(int id,string name,IControl? c=null)
    {
        var found=_outputs.FirstOrDefault(f=>f.Id==id);
        if(found!=null) return found;
        var result=new Output(id,name,id==100,c,id==100 ? _radeon : null,this) { Confirmed=id==100 };
        _outputs.Add(result);
        _outputs.Sort((a,b)=>a.Id.CompareTo(b.Id));
        return result;
    }
    public void Refresh()
    {
        _temperatures.Clear();
        var others=_discovery?.IsCompletedSuccessfully==true ? _discovery.Result : null;
        others?.BeginRead();
        foreach(var p in _outputs) p.Now=default;
        long now=Environment.TickCount64;
        if(now-_lastAppCheck>=1800)
        {
            OtherApp=ConflictingApp();
            _lastAppCheck=now;
        }
        float? cpuDegrees=null;
        if (_cpu!=null)
        {
            try
            {
                Locked(_pci,_cpu.Update);
                cpuDegrees=Temperature(_cpu,"Core (Tctl/Tdie)","CPU Package","CPU Core");
                _temperatures.Processor(_cpu,cpuDegrees);
                foreach(var group in _cpu.Sensors.Where(s=>s.SensorType==SensorType.Temperature &&
                    s.Name.StartsWith("CCD",StringComparison.OrdinalIgnoreCase)))
                    if(group.Value is >=5 and <=125 && group.Value>cpuDegrees) cpuDegrees=group.Value;
            }
            catch { }
        }
        if (_board!=null)
        {
            try
            {
                WithBus(_board.Update);
                _temperatures.Board(_board);
                var sensors=_board.Sensors;
                foreach(var t in sensors.Where(s=>s.SensorType==SensorType.Fan && s.Index is >=0 and <=4))
                {
                    int? rpm=Read(t,16000);
                    int id=t.Index+1;
                    var speed=sensors.FirstOrDefault(s=>s.SensorType==SensorType.Control && s.Index==t.Index);
                    bool pump=t.Name.Contains("pump",StringComparison.OrdinalIgnoreCase) ||
                        speed?.Name.Contains("pump",StringComparison.OrdinalIgnoreCase)==true;
                    if(!(rpm is >=100) && (pump || speed?.Control==null) && !_outputs.Any(f=>f.Id==id)) continue;
                    var output=Channel(id,id==2 ? "PC fans" : "Fan "+id, pump ? null : speed?.Control);
                    if(rpm>=100) output.Confirmed=true;
                    output.Now=new(rpm,Read(speed,100),cpuDegrees);
                }
            }
            catch { }
        }
        if (_gpu!=null)
        {
            try
            {
                _gpu.Update();
                var sensors=_gpu.Sensors;
                var tach=sensors.FirstOrDefault(s=>s.SensorType==SensorType.Fan);
                var speed=sensors.FirstOrDefault(s=>s.SensorType==SensorType.Control && s.Name.Contains("Fan",StringComparison.OrdinalIgnoreCase));
                float? temp=Temperature(_gpu,"GPU Core"),spot=Temperature(_gpu,"GPU Hot Spot");
                _temperatures.Graphics(_gpu,temp,spot);
                if (tach!=null || speed!=null || _radeon!=null)
                    Channel(100,"Graphics fans").Now=new(Read(tach,16000),Read(speed,100),temp,spot);
            }
            catch { }
        }
        Temperatures=_temperatures.Finish(others?.Latest() ?? []);
    }
    public void Dispose()
    {
        foreach(var port in _outputs)
        {
            for(int i=0;i<3 && port.Owned;i++)
                try { port.Auto(); } catch { Thread.Sleep(120); }
        }
        try { _radeon?.Dispose(); } catch { }
        try
        {
            if(_discovery==null || _discovery.IsFaulted ||
                (_discovery.Wait(1500) && _discovery.Result.WaitForCompletion())) _computer.Close();
        }
        catch { }
        _isa?.Dispose(); _pci?.Dispose();
    }
}
