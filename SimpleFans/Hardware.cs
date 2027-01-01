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

internal readonly record struct Reading(int? Rpm,int? Percent,float? Degrees,float? HotSpot=null,float? VideoMemory=null);
internal interface IOutput
{
    int Id { get; }
    string Name { get; }
    bool Graphics { get; }
    bool Confirmed => true;
    bool NeedsHotSpot => Graphics;
    bool NeedsVideoMemory => false;
    bool AllowFullSpeedCheck => false;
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
    DeviceInfo[] Devices => [];
    bool NeedsHelper=>false;
    void Refresh();
}

internal sealed class HardwareSet : IHardwareSet
{
    private readonly Computer _computer=new(new SessionDefaults());
    private readonly FanDiscovery _scan;
    private readonly Mutex? _isa,_pci;
    private readonly Radeon? _radeon;
    private readonly NvidiaSession? _nvidia;
    private readonly Task<ExtraThermometers>? _discovery;
    private readonly Task<DeviceInfo[]> _windows=Task.Run(HardwareInventory.FromWindows);
    private readonly CoolingHubs _hubs=new();
    private readonly DeviceInfo[] _primary;
    private DeviceInfo[]? _previousWindows,_previousDrives,_previousHubs;
    private long _lastAppCheck=-10000;
    public bool OtherApp {get;private set;}
    public DeviceInfo[] Devices {get;private set;}=[];
    public bool NeedsHelper {get;}
    public Temperature[] Temperatures=>_scan.Temperatures;
    public IReadOnlyList<IOutput> Outputs=>_scan.Outputs;

    public HardwareSet()
    {
        try
        {
            bool open=TryEnable("hardware monitoring",_computer.Open);
            if(open)
            {
                TryEnable("motherboard",()=>_computer.IsMotherboardEnabled=true);
                TryEnable("processors",()=>_computer.IsCpuEnabled=true);
                TryEnable("graphics",()=>_computer.IsGpuEnabled=true);
                _isa=OpenBus(@"Global\Access_ISABUS.HTP.Method");
                _pci=OpenBus(@"Global\Access_PCI");
            }
            IHardware[] nodes=open ? HardwareInventory.Walk(_computer.Hardware).ToArray() : [];
            _primary=HardwareInventory.FromSensors(nodes);
            NeedsHelper=!nodes.Any(h=>h.HardwareType==HardwareType.SuperIO) && HardwareInventory.MissingPawnIO();
            var amd=new Dictionary<IHardware,IFanDrive>(ReferenceEqualityComparer.Instance);
            var cards=nodes.Where(h=>h.HardwareType==HardwareType.GpuAmd).ToArray();
            foreach(var gpu in cards)
            {
                if(cards.Count(c=>string.Equals(c.Name.Trim(),gpu.Name.Trim(),StringComparison.OrdinalIgnoreCase))!=1) continue;
                try
                {
                    _radeon=new Radeon(gpu.Name);
                    FanCurve existing=_radeon.Capture();
                    _radeon.Validate(existing);
                    _radeon.Validate(_radeon.Build(existing,_radeon.Minimum));
                    _radeon.Validate(_radeon.Build(existing,_radeon.Maximum));
                    amd.Add(gpu,_radeon);
                    break; // ADLX is process-wide. Other cards remain visible.
                }
                catch(Exception ex)
                {
                    Trace.TraceWarning("AMD fan tuning unavailable. "+ex.Message);
                    _radeon?.Dispose();
                    _radeon=null;
                }
            }
            _nvidia=new NvidiaSession(nodes);
            _scan=new FanDiscovery(nodes,_isa==null ? null : WithBus,amd,_nvidia.Cards);
            if(open) _discovery=Task.Run(()=>new ExtraThermometers(_computer));
        }
        catch { CloseDevices(); throw; }
    }

    private static bool TryEnable(string name,Action open)
    {
        try { open(); return true; }
        catch(Exception ex) { Trace.TraceWarning($"Unable to detect {name}. {ex.Message}"); return false; }
    }

    private static Mutex? OpenBus(string name)
    {
        try { return Mutex.OpenExisting(name); }
        catch(Exception ex) when(ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException)
        { Trace.TraceWarning("Sensor lock unavailable. "+ex.Message); return null; }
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
        catch(Exception ex) { Trace.TraceWarning("Cannot verify other fan software. "+ex.Message); return true; }
    }
    public static bool ConflictingApp() => Running("FanControl") || Running("MSIAfterburner") ||
        Running("ATuning") || Running("ArgusMonitor");
    private void Update(IHardware hardware)
    {
        var bus=hardware.HardwareType switch {
            HardwareType.SuperIO=>_isa, HardwareType.Cpu=>_pci, _=>null
        };
        if(bus==null) FanDiscovery.Update(hardware);
        else Locked(bus,()=>FanDiscovery.Update(hardware));
    }

    public void Refresh()
    {
        long now=Environment.TickCount64;
        if(now-_lastAppCheck>=1800)
        {
            OtherApp=ConflictingApp();
            _lastAppCheck=now;
        }
        var extras=_discovery?.IsCompletedSuccessfully==true ? _discovery.Result : null;
        extras?.BeginRead();
        var hub=_hubs.Latest();
        DeviceInfo[] windows=_windows.IsCompletedSuccessfully ? _windows.Result : [];
        DeviceInfo[] drives=extras?.Devices ?? [];
        if(_previousWindows!=windows || _previousDrives!=drives || _previousHubs!=hub.Devices)
        {
            Devices=HardwareInventory.Merge([.._primary,..drives,..hub.Devices],windows);
            (_previousWindows,_previousDrives,_previousHubs)=(windows,drives,hub.Devices);
        }
        _scan.Refresh(Update,[..extras?.Latest() ?? [],..hub.Temperatures],hub.Fans);
    }

    public void Dispose()
    {
        foreach(var port in _scan.Outputs)
        {
            for(int i=0;i<3 && port.Owned;i++)
                try { port.Auto(); }
                catch(Exception ex) { Trace.TraceError($"Could not restore {port.Name}. {ex.Message}"); Thread.Sleep(120); }
        }
        CloseDevices();
    }

    private void CloseDevices()
    {
        try { _radeon?.Dispose(); }
        catch(Exception ex) { Trace.TraceError("AMD shutdown failed. "+ex.Message); }
        _nvidia?.Dispose();
        _hubs.Dispose();
        try
        {
            if(_discovery?.IsFaulted==true) Trace.TraceWarning("Extra sensors unavailable. "+_discovery.Exception);
            if(_discovery==null || _discovery.IsFaulted ||
                (_discovery.Wait(1500) && _discovery.Result.WaitForCompletion())) _computer.Close();
        }
        catch(Exception ex) { Trace.TraceError("Sensor shutdown failed. "+ex.Message); }
        _isa?.Dispose(); _pci?.Dispose();
    }
}
