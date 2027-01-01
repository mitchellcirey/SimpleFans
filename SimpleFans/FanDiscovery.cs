using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

namespace SimpleFans;

internal interface IFanDrive
{
    int Minimum {get;}
    int Maximum {get;}
    bool Owned {get;}
    void Apply(int percent);
    void Restore();
}

internal sealed class BoardDrive(IControl control,Action<Action> withBus) : IFanDrive
{
    public int Minimum=>Math.Max(45,(int)Math.Ceiling(control.MinSoftwareValue));
    public int Maximum=>100;
    public bool Owned {get;private set;}
    internal bool Available(IControl? current)=>ReferenceEquals(control,current) &&
        (Owned ? control.ControlMode==ControlMode.Software :
            control.ControlMode!=ControlMode.Software && control.SoftwareValue>=Minimum && control.SoftwareValue<=Maximum);

    public void Apply(int percent)
    {
        if(percent<Minimum || percent>Maximum) throw new ArgumentOutOfRangeException(nameof(percent));
        withBus(()=>
        {
            if(!Available(control))
                throw new InvalidOperationException("The fan is no longer available.");
            Owned=true;
            control.SetSoftware(percent);
            if(control.ControlMode!=ControlMode.Software || !(Math.Abs(control.SoftwareValue-percent)<=.5))
                throw new InvalidOperationException("The fan did not accept that speed.");
        });
    }

    public void Restore()
    {
        if(!Owned) return;
        withBus(()=>
        {
            control.SetDefault();
            if(control.ControlMode!=ControlMode.Default) throw new InvalidOperationException("Auto unavailable.");
            Owned=false;
        });
    }
}

internal sealed class DetectedFan(int id,string name,bool graphics,IFanDrive? drive,bool check=false) : IOutput
{
    public int Id=>id;
    public string Name=>name;
    public bool Graphics {get;}=graphics;
    public bool NeedsHotSpot {get;private set;}=drive is Radeon;
    public bool NeedsVideoMemory {get;private set;}
    internal void SampleGraphics(int? rpm,int? percent,(float? Core,float? HotSpot,float? Memory) heat)
    {
        NeedsHotSpot|=heat.HotSpot.HasValue;
        NeedsVideoMemory|=heat.Memory.HasValue;
        Now=new(rpm,percent,heat.Core,heat.HotSpot,heat.Memory);
    }
    public bool AllowFullSpeedCheck=>check;
    public bool Confirmed {get;set;}=graphics;
    public bool Supported=>drive!=null && Available;
    internal bool Matches(IControl? control)=>drive is BoardDrive board && board.Available(control);
    public bool Available {get;set;}
    public int Min=>drive?.Minimum ?? 0;
    public int Max=>drive?.Maximum ?? 100;
    public bool Owned=>drive?.Owned==true;
    public Reading Now {get;set;}
    public void Set(int percent)
    {
        if(!Supported || percent<Min || percent>Max) throw new InvalidOperationException("Unavailable fan speed.");
        drive!.Apply(percent);
    }
    public void Auto() { if(Owned) drive!.Restore(); }
}

// Channel numbers only have meaning within one chip or one graphics card.
// Keep the first board and graphics card's old widget IDs across upgrades.
internal sealed class FanDiscovery
{
    private readonly IHardware[] _cpus,_boards,_graphics;
    private readonly Dictionary<int,DetectedFan> _fans=[];
    private readonly List<DetectedFan> _outputs=[];
    private readonly TemperatureList _temperatures=new();
    private readonly Action<Action>? _writeBus;
    private readonly Dictionary<IHardware,IFanDrive> _amd;
    private readonly Dictionary<IHardware,IGraphicsFans> _nvidia;

    internal FanDiscovery(IHardware[] nodes,Action<Action>? writeBus,
        Dictionary<IHardware,IFanDrive>? amd=null,Dictionary<IHardware,IGraphicsFans>? nvidia=null)
    {
        _cpus=nodes.Where(h=>h.HardwareType==HardwareType.Cpu).ToArray();
        _boards=nodes.Where(h=>h.HardwareType is HardwareType.SuperIO or HardwareType.EmbeddedController)
            .OrderBy(h=>h.HardwareType).ThenBy(h=>h.Identifier.ToString(),StringComparer.Ordinal).ToArray();
        _graphics=nodes.Where(HardwareInventory.Graphics).ToArray();
        _amd=amd ?? [];
        _nvidia=nvidia ?? [];
        _writeBus=writeBus;
    }
    internal IReadOnlyList<IOutput> Outputs=>_outputs;
    internal Temperature[] Temperatures {get;private set;}=[];

    private DetectedFan Channel(int id,string name,bool graphics,IFanDrive? drive,bool check=false)
    {
        if(_fans.TryGetValue(id,out var known)) return known;
        var fan=new DetectedFan(id,name,graphics,drive,check);
        _fans.Add(id,fan);
        _outputs.Add(fan);
        _outputs.Sort((a,b)=>a.Id.CompareTo(b.Id));
        return fan;
    }

    internal static int? Read(ISensor? sensor,int upper)=>
        sensor?.Min.HasValue==true && sensor.Value is float v && v>=0 && v<=upper+.1f ? (int)Math.Round(v) : null;

    internal static void Update(IHardware node)
    {
        // LHM can retain Value after a failed device query. Its per-session
        // minimum is populated on each valid sample, even at an unchanged RPM.
        foreach(var s in node.Sensors)
            if(s.SensorType is SensorType.Temperature or SensorType.Fan or SensorType.Control) s.ResetMin();
        node.Update();
    }

    private static bool Pump(string name)=>new[]{"pump","aio","flow","water","liquid","pmp"}
        .Any(k=>name.Contains(k,StringComparison.OrdinalIgnoreCase));

    private static string FanName(string label,int slot)
    {
        string name=label.Replace("#","").Replace("Chassis","Case",StringComparison.OrdinalIgnoreCase)
            .Replace("CPU","Processor",StringComparison.OrdinalIgnoreCase).Trim();
        return name.Length>0 ? name : "Fan "+(slot+1);
    }

    private static bool Matched(IHardware board,ISensor tach,ISensor? speed)
    {
        if(board.HardwareType!=HardwareType.SuperIO || speed?.Control is not {} c ||
            !ReferenceEquals(c.Sensor,speed) || !ReferenceEquals(tach.Hardware,board) ||
            !ReferenceEquals(speed.Hardware,board) || Pump(tach.Name) || Pump(speed.Name) ||
            !tach.Name.Contains("fan",StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(tach.Name.Trim(),speed.Name.Trim(),StringComparison.OrdinalIgnoreCase) ||
            c.MinSoftwareValue is not (>=0 and <=99) || c.MaxSoftwareValue!=100) return false;
        // These drivers implement saved-state restoration under the ISA lock.
        // Other boards are still monitored, even when a control sensor exists.
        var chip=board.Identifier.ToString().Split('/');
        return chip.Length==4 && chip[1]=="lpc" && (chip[2].StartsWith("nct67",StringComparison.Ordinal) ||
            chip[2].StartsWith("it8",StringComparison.Ordinal) || chip[2].StartsWith("f718",StringComparison.Ordinal));
    }

    private void Board(IHardware board,int index,float? degrees)
    {
        _temperatures.Board(board,index);
        var sensors=board.Sensors;
        foreach(var group in sensors.Where(s=>s.SensorType==SensorType.Fan && s.Index is >=0 and <256).GroupBy(s=>s.Index))
        {
            var tach=group.First();
            int slot=tach.Index;
            int id=index==0 && slot<64 ? slot+1 : 1000+256*index+slot;
            var controls=sensors.Where(s=>s.SensorType==SensorType.Control && s.Index==slot).ToArray();
            var speed=controls.Length==1 ? controls[0] : null;
            bool matched=group.Count()==1 && Matched(board,tach,speed);
            bool paired=matched && _writeBus!=null;
            int? rpm=Read(tach,16000);
            bool legacy=board.Identifier.ToString()=="/lpc/nct6779d/0" && index==0 && slot<=4 &&
                tach.Name=="Fan #"+(slot+1);
            bool check=legacy && slot!=1 && paired;
            if(!_fans.TryGetValue(id,out var fan))
            {
                if(!(rpm>0) && !(check && rpm==0)) continue;
                string name=legacy && slot==1 ? "PC fans" : FanName(tach.Name,slot);
                if(_boards.Length>1) name+=" · "+(index+1);
                fan=Channel(id,name,false,paired ? new BoardDrive(speed!.Control,_writeBus!) : null,check);
            }
            fan.Available=paired && fan.Matches(speed!.Control);
            if(rpm>0) fan.Confirmed=true;
            fan.Now=new(rpm,matched ? Read(speed,100) : null,degrees);
        }
    }

    private void Graphics(IHardware gpu,int index)
    {
        string name=_graphics.Length==1 ? "Graphics" : "Graphics "+(index+1);
        int Id(int slot)=>index==0 && slot<64 ? 100+slot : 1000000+index*256+slot;
        if(_nvidia.TryGetValue(gpu,out var card))
        {
            var readings=card.Read();
            var driverHeat=_temperatures.Graphics(gpu,index,_graphics.Length,readings.Degrees);
            for(int i=0;i<readings.Fans.Length;i++)
            {
                var sensor=readings.Fans[i];
                var fan=Channel(Id(i),readings.Fans.Length==1 ? name+" fans" : name+" fan "+(i+1),true,sensor.Drive);
                fan.Available=sensor.Available && readings.Degrees.HasValue;
                fan.SampleGraphics(sensor.Rpm,sensor.Percent,driverHeat);
            }
            return;
        }
        var heat=_temperatures.Graphics(gpu,index,_graphics.Length);
        var all=gpu.Sensors;
        var tachs=all.Where(s=>s.SensorType==SensorType.Fan && s.Index is >=0 and <256).OrderBy(s=>s.Index).ToArray();
        var speeds=all.Where(s=>s.SensorType==SensorType.Control && s.Name.Contains("Fan",StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach(var tach in tachs.DistinctBy(s=>s.Index))
        {
            int id=Id(tach.Index);
            var matched=speeds.Where(s=>s.Index==tach.Index).ToArray();
            int? rpm=Read(tach,16000),percent=matched.Length==1 ? Read(matched[0],100) : null;
            if(!rpm.HasValue && !percent.HasValue && !_fans.ContainsKey(id)) continue;
            bool one=tachs.Length==1 && matched.Length==1;
            var drive=one ? _amd.GetValueOrDefault(gpu) : null;
            var fan=Channel(id,tachs.Length==1 ? name+" fans" : name+" fan "+(Array.IndexOf(tachs,tach)+1),true,drive);
            fan.Available=drive!=null;
            fan.SampleGraphics(rpm,percent,heat);
        }
    }

    private static bool Sample(IHardware hw,Action<IHardware> update)
    {
        try { update(hw); return true; }
        catch(Exception ex) { Trace.TraceWarning($"No reading from {hw.Name}. {ex.Message}"); return false; }
    }

    internal void Refresh(Action<IHardware> update,Temperature[] extra,HubReading[] hubs)
    {
        _temperatures.Clear();
        foreach(var fan in _outputs) { fan.Now=default; fan.Available=false; }
        float? cpu=null;
        bool allProcessors=true;
        for(int i=0;i<_cpus.Length;i++)
        {
            var t=Sample(_cpus[i],update) ? _temperatures.Processor(_cpus[i],i,_cpus.Length) : null;
            if(t is not (>=5 and <=125)) allProcessors=false;
            else if(!cpu.HasValue || t>cpu) cpu=t;
        }
        // Any of these fans could be cooling the socket whose sensor was lost.
        if(!allProcessors) cpu=null;
        for(int i=0;i<_boards.Length;i++)
            if(Sample(_boards[i],update)) Board(_boards[i],i,cpu);
        for(int i=0;i<_graphics.Length;i++)
            if(Sample(_graphics[i],update)) Graphics(_graphics[i],i);
        foreach(var hub in hubs)
        {
            int id=2000000+hub.Id;
            if(hub.Rpm==0 && !_fans.ContainsKey(id)) continue;
            var fan=Channel(id,hub.Name,false,null);
            fan.Confirmed=true;
            fan.Now=new(hub.Rpm,null,null);
        }
        Temperatures=_temperatures.Finish(extra);
    }
}
