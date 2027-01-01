using System.Diagnostics;
using System.Management;
using Microsoft.Win32;
using LibreHardwareMonitor.Hardware;

namespace SimpleFans;

// Model names are for the local Hardware page only. The temperature sharing
// contract intentionally has no field for inventory, IDs or serial numbers.
internal sealed record DeviceInfo(string Kind,string Name);

internal static class HardwareInventory
{
    internal static IEnumerable<IHardware> Walk(IEnumerable<IHardware> roots)
    {
        var seen=new HashSet<IHardware>(ReferenceEqualityComparer.Instance);
        var pending=new Queue<IHardware>(roots);
        while(pending.TryDequeue(out var node))
        {
            if(!seen.Add(node)) continue;
            yield return node;
            foreach(var child in node.SubHardware) pending.Enqueue(child);
        }
    }

    internal static bool Graphics(IHardware h)=>h.HardwareType is
        HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuNvidia;

    internal static bool MissingPawnIO()
    {
        try
        {
            using var service=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            return service==null;
        }
        catch(Exception ex) when(ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            Trace.TraceWarning("Could not check for the motherboard helper. "+ex.Message);
            return false;
        }
    }

    private static string Clean(string? value)
    {
        string text=string.Join(" ",(value ?? "").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        text=new string(text.Where(c=>!char.IsControl(c)).Take(96).ToArray());
        return text.ToUpperInvariant() is "UNKNOWN" or "DEFAULT STRING" or "TO BE FILLED BY O.E.M." or
            "SYSTEM PRODUCT NAME" or "BASE BOARD PRODUCT NAME" ? "" : text;
    }

    internal static DeviceInfo[] FromSensors(IEnumerable<IHardware> hardware)
    {
        var items=new List<DeviceInfo>();
        foreach(var h in hardware)
        {
            string? kind=h.HardwareType switch
            {
                HardwareType.Cpu=>"Processor",
                HardwareType.Motherboard=>"Motherboard",
                HardwareType.Storage=>"Drive",
                HardwareType.Cooler=>"Cooling",
                _ when Graphics(h)=>"Graphics",
                _=>null
            };
            if(kind!=null && Clean(h.Name) is {Length:>0} name) items.Add(new(kind,name));
        }
        return items.ToArray();
    }

    // Run separately from sensor updates. A missing Windows provider must not
    // interfere with fan control or with discovery of the other components.
    internal static DeviceInfo[] FromWindows()
    {
        var devices=new List<DeviceInfo>();
        bool Read(string query,string kind,Func<ManagementBaseObject,string?> model)
        {
            try
            {
                using var search=new ManagementObjectSearcher(query);
                search.Options.Timeout=TimeSpan.FromSeconds(4);
                using var rows=search.Get();
                foreach(ManagementBaseObject row in rows)
                {
                    using(row)
                    {
                        string name=Clean(model(row));
                        if(name.Length>0) devices.Add(new(kind,name));
                    }
                }
            }
            catch(Exception ex) { Trace.TraceWarning($"Windows could not identify {kind}. {ex.Message}"); return false; }
            return true;
        }
        Read("SELECT Name FROM Win32_Processor","Processor",r=>r["Name"] as string);
        Read("SELECT Name FROM Win32_VideoController","Graphics",r=>r["Name"] as string);
        Read("SELECT Manufacturer,Product FROM Win32_BaseBoard","Motherboard",
            r=>Clean(r["Manufacturer"] as string)+" "+Clean(r["Product"] as string));
        // TotalPhysicalMemory excludes memory reserved by the graphics card.
        // Prefer the installed capacity when the firmware reports every stick.
        ulong installed=0;
        bool complete=true;
        bool reported=Read("SELECT Capacity FROM Win32_PhysicalMemory","Memory",r=>
        {
            if(r["Capacity"] is ulong bytes && bytes>0) installed=checked(installed+bytes);
            else complete=false;
            return null;
        });
        if(reported && complete && installed>0) devices.Add(new("Memory",$"{installed/1073741824d:0.#} GB"));
        else Read("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem","Memory",
            r=>r["TotalPhysicalMemory"] is ulong bytes && bytes>0 ? $"{bytes/1073741824d:0.#} GB" : null);
        Read("SELECT Model FROM Win32_DiskDrive","Drive",r=>r["Model"] as string);
        return devices.ToArray();
    }

    private static string GraphicsModel(string name)=>Clean(name.Replace("(TM)","",StringComparison.OrdinalIgnoreCase)
        .Replace("(R)","",StringComparison.OrdinalIgnoreCase).Replace("™","").Replace("®",""));

    internal static DeviceInfo[] Merge(DeviceInfo[] sensors,DeviceInfo[] windows)
    {
        var result=new List<DeviceInfo>();
        foreach(string kind in new[]{"Processor","Graphics","Motherboard","Memory","Drive","Cooling"})
        {
            var detected=sensors.Where(d=>d.Kind==kind).ToList();
            var system=windows.Where(d=>d.Kind==kind).ToList();
            // Keep each physical card, including two identical cards. Prefer the
            // sensor order so Graphics 1 and Graphics 2 match the dashboard.
            if(detected.Count==0 || kind=="Drive" && system.Count>detected.Count) detected=system;
            else if(kind=="Graphics")
            {
                foreach(var d in detected)
                {
                    string model=GraphicsModel(d.Name);
                    int at=system.FindIndex(w=>GraphicsModel(w.Name).Equals(model,StringComparison.OrdinalIgnoreCase));
                    if(at>=0) system.RemoveAt(at);
                }
                detected.AddRange(system);
            }
            for(int i=0;i<detected.Count;i++)
                result.Add(detected.Count==1 ? detected[i] : detected[i] with {Kind=kind+" "+(i+1)});
        }
        return result.ToArray();
    }
}
