using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Controller.AeroCool;
using LibreHardwareMonitor.Hardware.Controller.AquaComputer;

namespace SimpleFans;

internal readonly record struct HubReading(int Id,string Name,int Rpm);
internal sealed record HubSnapshot(DeviceInfo[] Devices,HubReading[] Fans,Temperature[] Temperatures,long Tick);

// These two read-only USB probes do not switch cooling modes on discovery.
// The library's combined controller scan would also send commands to serial
// devices and initialize other controllers with preset speeds.
internal sealed class CoolingHubs : IDisposable
{
    private readonly CancellationTokenSource _stop=new();
    private volatile HubSnapshot _latest=new([],[],[],0);

    public CoolingHubs()
    {
        var token=_stop.Token;
        _=Task.Run(()=>Monitor(token));
    }
    private async Task Monitor(CancellationToken token)
    {
        var settings=new SessionDefaults();
        var hardware=new List<IHardware>();
        AquaComputerGroup? aqua=null;
        AeroCoolGroup? aero=null;
        try
        {
            try { aqua=new AquaComputerGroup(settings); hardware.AddRange(aqua.Hardware); }
            catch(Exception ex) { Trace.TraceWarning("Aqua Computer detection failed. "+ex.Message); }
            try { aero=new AeroCoolGroup(settings); hardware.AddRange(aero.Hardware); }
            catch(Exception ex) { Trace.TraceWarning("AeroCool detection failed. "+ex.Message); }
            if(hardware.Count==0) return;
            var devices=HardwareInventory.FromSensors(hardware);
            while(!token.IsCancellationRequested)
            {
                long tick=Environment.TickCount64;
                var fans=new List<HubReading>();
                var temps=new List<Temperature>();
                for(int i=0;i<hardware.Count;i++)
                {
                    var source=hardware[i];
                    try
                    {
                        FanDiscovery.Update(source);
                        AddReadings(source,i,fans,temps);
                    }
                    catch(Exception ex) { Trace.TraceWarning($"No reading from {source.Name}. {ex.Message}"); }
                }
                _latest=new(devices,fans.ToArray(),temps.ToArray(),tick);
                await Task.Delay(1000,token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { return; }
        catch(Exception ex) { Trace.TraceError("USB monitoring stopped. "+ex); }
        finally
        {
            try { aero?.Close(); }
            catch(Exception ex) { Trace.TraceError("AeroCool shutdown failed. "+ex.Message); }
            try { aqua?.Close(); }
            catch(Exception ex) { Trace.TraceError("Aqua Computer shutdown failed. "+ex.Message); }
        }
    }

    internal static void AddReadings(IHardware device,int index,List<HubReading> fans,List<Temperature> temps)
    {
        foreach(var sensor in device.Sensors.Where(s=>s.Index is >=0 and <256))
        {
            int id=index*256+sensor.Index;
            if(sensor.SensorType==SensorType.Fan && FanDiscovery.Read(sensor,30000) is int rpm &&
                !fans.Any(f=>f.Id==id))
            {
                string label=sensor.Name.Contains("pump",StringComparison.OrdinalIgnoreCase) ? "pump" : "fan";
                fans.Add(new(id,$"Hub {index+1} {label} {sensor.Index+1}",rpm));
            }
            if(sensor.SensorType==SensorType.Temperature && sensor.Name is "Coolant" or "Water Temperature" or "Internal Water")
                TemperatureList.Add(temps,"water."+id,"Coolant "+(index+1),Part.Coolant,TemperatureList.Fresh(sensor));
        }
    }
    internal HubSnapshot Latest()
    {
        var current=_latest;
        return Environment.TickCount64-current.Tick<=3500 ? current : new(current.Devices,[],[],0);
    }
    public void Dispose() { _stop.Cancel(); _stop.Dispose(); }
}
