using System.IO;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;

namespace SimpleFans;

internal static partial class TestRunner
{
    private sealed class Device(HardwareType type,string model,string path)
        : Hardware(model,new Identifier(path.Trim('/').Split('/')),new SessionDefaults())
    {
        internal readonly List<Probe> Probes=[];
        internal IHardware[] Children=[];
        internal bool Offline;
        public override HardwareType HardwareType=>type;
        public override IHardware[] SubHardware=>Children;
        public override ISensor[] Sensors=>Probes.ToArray();
        internal Probe Add(SensorType kind,int index,string name,float? value)
        {
            var probe=new Probe(this,kind,index,name,value);
            Probes.Add(probe);
            return probe;
        }
        internal Probe Temp(int index,string name,float? value)=>Add(SensorType.Temperature,index,name,value);
        internal Knob Fan(int index,string name,int rpm,int percent,string? controlName=null)
        {
            Add(SensorType.Fan,index,name,rpm);
            var sensor=Add(SensorType.Control,index,controlName ?? name,percent);
            return sensor.Knob=new Knob(sensor);
        }
        public override void Update()
        {
            if(Offline) throw new IOException("Sensor disconnected");
            foreach(var p in Probes) p.Sample();
        }
    }

    private sealed class Probe(Device device,SensorType type,int index,string name,float? next) : ISensor
    {
        internal Knob? Knob;
        internal float? Next=next;
        internal bool Skip;
        public IControl? Control=>Knob;
        public IHardware Hardware=>device;
        public Identifier Identifier=>new(device.Identifier,type.ToString(),index.ToString());
        public int Index=>index;
        public bool IsDefaultHidden=>false;
        public float? Max {get;private set;}
        public float? Min {get;private set;}
        public string Name {get;set;}=name;
        public IReadOnlyList<IParameter> Parameters=>[];
        public SensorType SensorType=>type;
        public float? Value {get;private set;}
        public IEnumerable<SensorValue> Values=>[];
        public TimeSpan ValuesTimeWindow {get;set;}
        public void ResetMin()=>Min=null;
        public void ResetMax()=>Max=null;
        public void ClearValues()=>Value=null;
        public void Accept(IVisitor visitor)=>visitor.VisitSensor(this);
        public void Traverse(IVisitor visitor) { foreach(var p in Parameters) p.Accept(visitor); }
        internal void Sample()
        {
            if(Skip) return;
            Value=Next;
            if(Value is not float value || !float.IsFinite(value)) return;
            Min=Math.Min(Min ?? value,value);
            Max=Math.Max(Max ?? value,value);
        }
    }

    private sealed class Knob(Probe sensor) : IControl
    {
        public int Writes,Restores;
        private readonly float? _original=sensor.Next;
        public ControlMode ControlMode {get;private set;}
        public Identifier Identifier=>new(sensor.Identifier,"control");
        public float MaxSoftwareValue {get;set;}=100;
        public float MinSoftwareValue {get;set;}
        public ISensor Sensor=>sensor;
        public float SoftwareValue {get;private set;}=100;
        public void SetDefault()
        {
            Restores++;
            sensor.Next=_original;
            ControlMode=ControlMode.Default;
        }
        public void SetSoftware(float value)
        {
            Writes++;
            sensor.Next=SoftwareValue=value;
            ControlMode=ControlMode.Software;
        }
    }

    private sealed class ScanSet(FanDiscovery scan) : IHardwareSet
    {
        public bool OtherApp {get;set;}
        public IReadOnlyList<IOutput> Outputs=>scan.Outputs;
        public Temperature[] Temperatures=>scan.Temperatures;
        public void Refresh()=>scan.Refresh(FanDiscovery.Update,[],[]);
        public void Dispose()
        {
            foreach(var fan in Outputs.Where(f=>f.Owned)) fan.Auto();
        }
    }

    private sealed class Driver : INvidiaDriver,IGraphicsFans
    {
        internal readonly int[] Modes=[0,0];
        internal readonly int[] Speeds=[55,65];
        private readonly int[] _before=new int[2];
        internal int Result,Restores,Writes;
        internal float? Core=52;
        internal bool SensorLost,PartialFailure;
        private readonly NvidiaFan[] _fans;
        public Driver()=>_fans=[new(this,0,25),new(this,1,55)];
        public int? Policy(uint fan)=>Modes[fan];
        public int Set(uint fan,uint percent)
        {
            Writes++;
            if(Modes[fan]==0) _before[fan]=Speeds[fan];
            if(Result!=0)
            {
                if(PartialFailure) Modes[fan]=1;
                return Result;
            }
            Speeds[fan]=(int)percent;
            Modes[fan]=1;
            return 0;
        }
        public int Default(uint fan)
        {
            Restores++;
            if(Result!=0) return Result;
            Modes[fan]=0;
            Speeds[fan]=_before[fan];
            return 0;
        }
        public (float? Degrees,GraphicsReading[] Fans) Read()=>(Core,
            _fans.Select((fan,i)=>new GraphicsReading(SensorLost ? null : 1200+i*50,Speeds[i],fan,
                !SensorLost && fan.Available)).ToArray());
    }

    private static void DiscoveryTests()
    {
        var cpu=new Device(HardwareType.Cpu,"Intel Core","/intelcpu/0");
        var package=cpu.Temp(2,"CPU Package",57);
        var hot=cpu.Temp(3,"P-Core #1",60);
        cpu.Temp(4,"E-Core #1",52);
        cpu.Temp(5,"P-Core #1 Distance to TjMax",105);
        cpu.Temp(6,"CPU Core Max Limit",114);
        var chip=new Device(HardwareType.SuperIO,"Nuvoton","/lpc/nct6798d/0");
        chip.Temp(1,"Auxiliary",104);
        chip.Temp(2,"CPU Socket",41);
        chip.Temp(7,"Motherboard",38);
        var fan=chip.Fan(6,"Chassis Fan #7",1320,56);
        var pump=chip.Fan(2,"AIO Pump Fan",2850,95);
        var off=chip.Fan(4,"Fan #5",0,52);
        var other=chip.Fan(0,"CPU Fan",1600,64,"System Fan");
        var it=new Device(HardwareType.SuperIO,"ITE","/lpc/it8688e/0");
        var second=it.Fan(6,"CPU Fan",1420,60);
        var ec=new Device(HardwareType.EmbeddedController,"Laptop fan","/ec/1");
        ec.Add(SensorType.Fan,0,"CPU Fan",2110);
        var root=new Device(HardwareType.Motherboard,"Board","/motherboard"){Children=[chip,it,ec]};
        IHardware[] hardware=HardwareInventory.Walk([cpu,root,chip]).ToArray();
        Test(hardware.Length==5,"Every board chip appears once, even through two paths");
        var scan=new FanDiscovery(hardware,action=>action());
        using var loop=new ControlLoop(new ScanSet(scan));
        var frame=loop.Tick(null,0);
        Test(frame.Fans.Length==5 && frame.Fans.Count(f=>f.Ready)==2 && frame.Fans.Select(f=>f.Id).Distinct().Count()==5,
            "Reads two board chips, fan 7 and a laptop controller without counting an empty header");
        Test(frame.Temperatures!.Any(t=>t.Name=="Processor" && t.Celsius==57) &&
            frame.Temperatures!.Any(t=>t.Name=="Hottest core" && t.Celsius==60) &&
            frame.Temperatures!.All(t=>t.Celsius<=60),"Intel cores and package ignore distances, limits and unused inputs");
        Test(frame.Temperatures!.Any(t=>t.Part==Part.Socket && t.Celsius==41) &&
            frame.Temperatures!.Any(t=>t.Part==Part.Board && t.Celsius==38),"Board temperature labels override pin positions");
        Test(frame.Message==null && !frame.NeedsAttention && !frame.MonitoringOnly && frame.Plugs!.Length==0,
            "No graphics card and mixed locked controls are valid");
        Test(fan.Writes+second.Writes+pump.Writes+off.Writes+other.Writes==0,"Scanning never changes a speed");
        foreach(var locked in frame.Fans.Where(f=>f.ViewOnly))
        {
            loop.Tick(new("set",locked.Id,60),100);
            loop.Tick(new("full",locked.Id,100),200);
        }
        Test(pump.Writes+other.Writes+off.Writes==0,"No pump, ambiguous header or read-only controller accepts a command");
        var chassis=frame.Fans.Single(f=>f.Rpm==1320);
        loop.Tick(new("set",chassis.Id,66),300);
        Test(fan.Writes==1 && fan.SoftwareValue==66 && second.Writes==0,"A command stays on the correct chip and index");
        var tach=chip.Probes.Single(p=>p.Index==6 && p.SensorType==SensorType.Fan);
        tach.Skip=true;
        frame=loop.Tick(null,1300);
        Test(fan.Restores==1 && !frame.Controlling && frame.NeedsAttention &&
            frame.Fans.Single(f=>f.Id==chassis.Id) is {Rpm:null,Lost:true},
            "A cached RPM cannot keep manual control active");
        tach.Skip=false;
        frame=loop.Tick(null,2300);
        Test(!frame.NeedsAttention && frame.Fans.Single(f=>f.Id==chassis.Id).Ready,"The same fan recovers after a fresh reading");
        var processor=frame.Fans.Single(f=>f.Rpm==1420);
        loop.Tick(new("set",processor.Id,70),2500);
        cpu.Offline=true;
        frame=loop.Tick(null,3500);
        Test(second.Restores==1 && frame.Fans.All(f=>!f.Ready) && frame.Temperatures!.Single(t=>t.Part==Part.Processor).Celsius==null,
            "Missing CPU data releases board controls but keeps other sensors visible");
        cpu.Offline=false;
        hot.Next=87;
        frame=loop.Tick(null,36000);
        Test(fan.SoftwareValue==100 && second.SoftwareValue==100 && pump.Writes==0 && other.Writes==0,
            "A hot Intel core raises cooling only on supported fans");
        loop.Tick(new("reset"),37000);
        hot.Next=60;
        package.Next=null;
        frame=loop.Tick(null,38000);
        Test(frame.Temperatures!.Single(t=>t.Part==Part.Processor).Celsius==60,"Core fallback works without a package reading");

        var laptop=new FanDiscovery([ec],null);
        using var lockedLoop=new ControlLoop(new ScanSet(laptop));
        var lockedFrame=lockedLoop.Tick(null,0);
        Test(lockedFrame.MonitoringOnly && !lockedFrame.NeedsAttention && lockedFrame.Fans.Single().Rpm==2110,
            "A laptop can monitor a locked fan without false alarms");
        Test(WidgetReadings.Sources([],lockedFrame.Fans).Select(s=>s.Id).SequenceEqual(["rpm."+lockedFrame.Fans[0].Id]),
            "The widget offers only measurements this fan reports");

        var amd=new Device(HardwareType.Cpu,"AMD Ryzen","/amdcpu/1");
        amd.Temp(0,"Core (Tctl/Tdie)",58);
        amd.Temp(1,"CCD1 (Tdie)",55);
        var oldBoard=new Device(HardwareType.SuperIO,"NCT6779D","/lpc/nct6779d/0");
        for(int i=0;i<5;i++) oldBoard.Fan(i,"Fan #"+(i+1),i==1 ? 1700 : 0,75);
        var graphics=new Device(HardwareType.GpuAmd,"Radeon","/gpu-amd/0");
        graphics.Temp(0,"GPU Core",48);
        graphics.Temp(7,"GPU Hot Spot",54);
        graphics.Fan(0,"GPU Fan",0,0);
        var original=new FanDiscovery([amd,oldBoard,graphics],action=>action());
        using var originalLoop=new ControlLoop(new ScanSet(original));
        frame=originalLoop.Tick(null,0);
        Test(frame.Fans.Select(f=>f.Id).SequenceEqual([2,100]) && frame.Plugs!.Select(p=>p.Id).SequenceEqual([1,3,4,5]) &&
            frame.Temperatures!.Select(t=>t.Id).SequenceEqual(["processor","cores0","graphics","hotspot"]),
            "The original PC keeps its fan IDs, zero-RPM GPU, readings and four optional plugs");
        Test(!frame.Fans[1].Ready && frame.Fans[1].Graphics,"A missing Radeon driver never enables a guessed fan control");
        var untrusted=new Device(HardwareType.SuperIO,"Unsupported","/lpc/unknown/0");
        var untrustedControl=untrusted.Fan(0,"Fan #1",2400,50);
        var active=new Device(HardwareType.SuperIO,"Fintek","/lpc/f71889/0");
        var foreign=active.Fan(0,"CPU Fan",2300,55);
        var invalid=active.Fan(1,"Case Fan",1450,46);
        invalid.MinSoftwareValue=99.5f;
        foreign.SetSoftware(67);
        var newBoard=active.Fan(2,"Case Fan #2",1100,58);
        using var dual=new ControlLoop(new ScanSet(new FanDiscovery([cpu,amd,active,untrusted],a=>a())));
        frame=dual.Tick(null,0);
        var adjustable=frame.Fans.Single(f=>f.Ready);
        Test(adjustable.Rpm==1100 && frame.Fans.Count(f=>f.ViewOnly)==3 &&
            foreign.Writes==1 && untrustedControl.Writes==0 && invalid.Writes==0,
            "Unknown chips, invalid ranges and externally managed fans stay read-only");
        dual.Tick(new("set",adjustable.Id,60),100);
        amd.Offline=true;
        frame=dual.Tick(null,1100);
        Test(newBoard.Restores==1 && !frame.Controlling && frame.Fans.All(f=>!f.Ready),
            "Losing one processor on a dual-socket PC releases the board fans");
        amd.Offline=false;
        MultiGpuTests(cpu,amd,graphics);
        InventoryTests(cpu,root,graphics);
    }

    private static void MultiGpuTests(Device cpu,Device amd,Device graphics)
    {
        var nv=new Device(HardwareType.GpuNvidia,"NVIDIA GeForce RTX","/gpu-nvidia/0");
        nv.Temp(0,"GPU Core",50);
        var spot=nv.Temp(2,"GPU Hot Spot",62);
        var intel=new Device(HardwareType.GpuIntel,"Intel Arc","/gpu-intel/0");
        intel.Temp(0,"GPU Core",52);
        intel.Add(SensorType.Fan,0,"GPU Fan",1200);
        var driver=new Driver();
        var scan=new FanDiscovery([cpu,amd,nv,graphics,intel],null,nvidia:new(){[nv]=driver});
        using var loop=new ControlLoop(new ScanSet(scan));
        var frame=loop.Tick(null,0);
        var first=frame.Fans[0];
        var second=frame.Fans[1];
        Test(frame.Fans.Length==4 && frame.Fans.All(f=>f.Graphics) && frame.Fans.Select(f=>f.Id).Distinct().Count()==4 &&
            frame.Fans.Count(f=>f.ViewOnly)==2 && first.Id==100 && first.Min==45 && second.Min==55 &&
            frame.Fans.Any(f=>f.Name=="Graphics 3 fans" && f.ViewOnly && f.Rpm==1200),
            "Three different graphics cards and two NVIDIA fans are identified separately");
        Test(frame.Temperatures!.Count(t=>t.Part==Part.Processor)==2 &&
            frame.Temperatures!.Count(t=>t.Part==Part.Graphics)==3 &&
            frame.Temperatures!.Single(t=>t.Id=="graphics").Celsius==52 &&
            frame.Temperatures!.Select(t=>t.Id).Distinct().Count()==frame.Temperatures!.Length,
            "Two processors and three graphics cards have unique readings");
        loop.Tick(new("set",second.Id,50),200);
        Test(driver.Writes==0,"A driver-specific minimum cannot be bypassed");
        frame=loop.Tick(new("set",second.Id,66),300);
        Test(driver.Modes.SequenceEqual([0,1]) && driver.Speeds[1]==66 && frame.Controlling,
            "The chosen graphics fan alone changes speed");
        driver.SensorLost=true;
        frame=loop.Tick(null,1200);
        Test(driver.Restores==1 && !frame.Controlling && frame.Fans.All(f=>!f.Ready),
            "Missing driver feedback returns the correct fan to Auto");
        driver.SensorLost=false;
        loop.Tick(new("set",first.Id,70),1700);
        spot.Skip=true;
        frame=loop.Tick(null,2500);
        Test(driver.Restores==2 && !frame.Controlling && frame.Fans.All(f=>!f.Ready),
            "Losing a previously detected hot spot releases the graphics control");
        spot.Skip=false;
        driver.Modes[0]=1;
        int writes=driver.Writes;
        frame=loop.Tick(new("set",first.Id,70),3500);
        Test(driver.Writes==writes && frame.Fans[0].ViewOnly && driver.Restores==2,
            "A graphics fan already managed by another program stays untouched");
        driver.Modes[0]=0;
        loop.Tick(new("set",first.Id,70),4000);
        driver.Result=3;
        frame=loop.Tick(new("auto",first.Id),5000);
        Test(frame.Controlling && frame.NeedsAttention && !frame.Fans[0].Ready,
            "An unsuccessful return to Auto keeps ownership and shows a warning");
        driver.Result=0;
        frame=loop.Tick(null,6000);
        Test(!frame.Controlling && driver.Modes[0]==0,"Auto is retried until confirmed");
        driver.Result=3;
        loop.Tick(new("set",first.Id,65),7000);
        frame=loop.Tick(null,8000);
        Test(frame.Fans[0].ViewOnly && !frame.Controlling && frame.Fans[1].Ready,
            "Driver refusal locks only the affected fan");

        driver.PartialFailure=true;
        frame=loop.Tick(new("set",second.Id,74),9000);
        Test(frame.NeedsAttention && frame.Controlling,"A failed driver call that changed the policy still triggers Auto");
        driver.Result=0;
        frame=loop.Tick(null,10000);
        Test(!frame.Controlling && driver.Modes[1]==0,"An incomplete driver change cannot leave a manual policy behind");

        var coreOnly=new Device(HardwareType.GpuNvidia,"NVIDIA GeForce","/gpu-nvidia/1");
        var singleDriver=new Driver {Core=86};
        using var single=new ControlLoop(new ScanSet(new FanDiscovery([coreOnly],null,nvidia:new(){[coreOnly]=singleDriver})));
        frame=single.Tick(null,0);
        Test(frame.Fans.All(f=>f.Extra) && singleDriver.Speeds.All(s=>s==100),
            "A card that never reports a hot spot can cool using its core temperature");
        singleDriver.Core=null;
        frame=single.Tick(null,1000);
        Test(!frame.Controlling && singleDriver.Restores==2 && singleDriver.Speeds.SequenceEqual([55,65]),
            "A missing driver temperature releases all owned fans");
        singleDriver.Core=50;
        var video=coreOnly.Temp(3,"GPU Memory Junction",96);
        frame=single.Tick(new("set",100,50),32000);
        Test(frame.Fans.All(f=>f.Extra) && singleDriver.Speeds.All(s=>s==100) &&
            frame.Temperatures!.Single(t=>t.Part==Part.GraphicsMemory).Level==Heat.Hot,
            "Hot video memory overrides a low manual setting and boosts the other fan on Auto");
        video.Skip=true;
        frame=single.Tick(null,33000);
        Test(!frame.Controlling && frame.NeedsAttention && singleDriver.Restores==4,
            "Graphics fans return to Auto if a detected memory sensor stops reporting");
    }

    private static void InventoryTests(Device cpu,Device root,Device graphics)
    {
        var windows=new DeviceInfo[]{new("Processor","Intel Core"),new("Graphics","Radeon"),
            new("Graphics","Radeon"),new("Motherboard","Board"),new("Memory","32 GB"),new("Drive","SSD")};
        var devices=HardwareInventory.Merge(HardwareInventory.FromSensors([cpu,root,graphics]),windows);
        Test(devices.Select(d=>d.Kind).SequenceEqual(["Processor","Graphics 1","Graphics 2","Motherboard","Memory","Drive"]),
            "The local hardware list merges Windows data and preserves identical graphics cards");
        Test(HardwareInventory.Merge([],windows).Length==6 && HardwareInventory.Merge([],[]).Length==0,
            "Windows-only and empty hardware lists do not require a driver");
        var models=HardwareInventory.Merge([new("Graphics","AMD Radeon (TM) Graphics"),new("Graphics","GeForce RTX 4070")],
            [new("Graphics","AMD Radeon Graphics"),new("Graphics","GeForce RTX 4070 Ti")]);
        Test(models.Length==3 && models[2].Name.EndsWith("Ti"),"Trademark variants merge without hiding a different card");
        var disk=new Device(HardwareType.Storage,"NVMe","/storage/0");
        disk.Temp(0,"Composite Temperature",40);
        disk.Temp(1,"Temperature #1",48);
        disk.Temp(10,"Warning Temperature",76);
        disk.Temp(11,"Critical Temperature",90);
        var ram=new Device(HardwareType.Memory,"Memory","/memory/dimm/0");
        var module=ram.Temp(0,"DIMM #1",42);
        ram.Temp(1,"Temperature Sensor Resolution",1);
        ram.Temp(4,"Thermal Sensor Critical Limit",90);
        FanDiscovery.Update(disk);
        FanDiscovery.Update(ram);
        var extra=new List<Temperature>();
        ExtraThermometers.AddDrive(disk,0,1,extra);
        ExtraThermometers.AddMemory(ram,0,extra);
        Test(extra.Select(t=>t.Celsius).SequenceEqual([40f,48f,42f]),
            "Drive alert thresholds and memory sensor limits never appear as live heat");
        module.Skip=true;
        FanDiscovery.Update(ram);
        extra.Clear();
        ExtraThermometers.AddMemory(ram,0,extra);
        Test(extra.Count==0,"Failed memory reads do not repeat the previous temperature");
        var hub=new Device(HardwareType.Cooler,"Aqua Computer","/hub/0");
        hub.Add(SensorType.Fan,0,"Fan",1240);
        hub.Add(SensorType.Fan,1,"Pump",2400);
        hub.Temp(1,"Water Temperature",31);
        hub.Temp(2,"Auxiliary",100);
        var fans=new List<HubReading>();
        var temps=new List<Temperature>();
        FanDiscovery.Update(hub);
        CoolingHubs.AddReadings(hub,0,fans,temps);
        var scan=new FanDiscovery([],null);
        scan.Refresh(FanDiscovery.Update,temps.ToArray(),fans.ToArray());
        Test(scan.Outputs.Count==2 && scan.Outputs.All(f=>!f.Supported) &&
            scan.Outputs[1].Name.Contains("pump") && scan.Temperatures.Single().Part==Part.Coolant,
            "A USB hub reports fan and pump speeds and coolant without offering a slider");
        hub.Probes[0].Next=0;
        hub.Add(SensorType.Fan,2,"Unused",0);
        FanDiscovery.Update(hub);
        fans.Clear();
        temps.Clear();
        CoolingHubs.AddReadings(hub,0,fans,temps);
        scan.Refresh(FanDiscovery.Update,temps.ToArray(),fans.ToArray());
        Test(scan.Outputs.Count==2 && scan.Outputs[0].Now.Rpm==0 && scan.Outputs[1].Now.Rpm==2400,
            "A stopped USB fan reads zero while an unused port stays hidden");
        using var only=new ControlLoop(new ScanSet(new FanDiscovery([cpu],null)));
        var frame=only.Tick(null,0) with {Devices=devices};
        var copy=JsonSerializer.Deserialize<Snapshot>(JsonSerializer.Serialize(frame))!;
        Test(copy.HasReadings && !copy.NeedsAttention && copy.MonitoringOnly &&
            copy.Devices!.SequenceEqual(devices) && copy.Fans.Length==0,
            "A fanless device shows temperatures and passes its inventory to the desktop");
        using var empty=new ControlLoop(new ScanSet(new FanDiscovery([],null)));
        var none=empty.Tick(null,0);
        Test(none.NeedsAttention && !none.HasReadings && none.Fans.Length==0 && !none.Controlling,
            "An unsupported PC never gets invented readings or controls");
    }

    private static void WindowsInventoryCheck()
    {
        Console.WriteLine("Motherboard helper missing / "+HardwareInventory.MissingPawnIO());
        var devices=HardwareInventory.Merge([],HardwareInventory.FromWindows());
        foreach(var d in devices) Console.WriteLine(d.Kind+" / "+d.Name);
        Test(devices.Any(d=>d.Kind.StartsWith("Processor")) && devices.Any(d=>d.Kind=="Memory"),
            "Windows reports the local processor and memory");
    }
}
