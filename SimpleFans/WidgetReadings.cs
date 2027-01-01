namespace SimpleFans;

internal readonly record struct WidgetReading(string Label,string Value,Heat Level);
internal readonly record struct WidgetSource(string Id,string Name,bool Primary=false);

internal static class WidgetReadings
{
    internal static IEnumerable<WidgetSource> Sources(Temperature[] sensors,FanView[] fans)
    {
        foreach(var t in sensors) yield return new(t.Id,t.Name,t.Part is Part.Processor or Part.Graphics);
        foreach(var fan in fans)
        {
            if(!fan.ViewOnly || fan.Actual.HasValue) yield return new("fan."+fan.Id,fan.Name+" (%)");
            if(!fan.ViewOnly || fan.Rpm.HasValue) yield return new("rpm."+fan.Id,fan.Name+" (RPM)");
        }
    }

    internal static WidgetReading[] Select(Temperature[] temperatures,bool fahrenheit,WidgetOptions? options=null,
        FanView[]? fans=null)
    {
        WidgetReading Read(Temperature t)
        {
            string name=options?.Names==WidgetNames.Short ? ShortName(t) : Label(t);
            if(options!=null && options.Labels.TryGetValue(t.Id,out var custom)) name=custom;
            return new(name,t.Value(options?.UseF(fahrenheit) ?? fahrenheit),t.Level);
        }
        if(options?.Pick==true)
        {
            var chosen=new List<WidgetReading>();
            foreach(var id in options.Sensors)
            {
                if(temperatures.FirstOrDefault(t=>t?.Id==id) is {} sensor)
                {
                    chosen.Add(Read(sensor));
                    continue;
                }
                if(fans==null) continue;
                var fan=fans.FirstOrDefault(f=>id=="fan."+f.Id || id=="rpm."+f.Id);
                if(fan==null) continue;
                bool rpm=id.StartsWith("rpm.",StringComparison.Ordinal);
                int? value=rpm ? fan.Rpm : fan.Actual;
                var label=options.Labels.GetValueOrDefault(id,options.Names==WidgetNames.Short ?
                    fan.Name.Replace("Graphics","GPU").Replace(" fans","") : fan.Name);
                chosen.Add(new(label,value==null ? "—" : rpm ? $"{value} RPM" : $"{value}%",
                    value==null ? Heat.Missing : Heat.Normal));
            }
            return chosen.ToArray();
        }
        Temperature? processor=null,graphics=null,first=null,second=null;
        void Offer(Temperature? sensor)
        {
            if(sensor==null) return;
            if(Better(sensor,first)) { second=first; first=sensor; }
            else if(Better(sensor,second)) second=sensor;
        }

        // Give each main component one slot. A hotter warning on its secondary
        // sensor can replace the primary without pushing the other component out.
        foreach(var t in temperatures)
        {
            if(t is null || t.Level==Heat.Missing) continue;
            switch(t.Part)
            {
                case Part.Processor or Part.Cores:
                    if(Better(t,processor)) processor=t;
                    break;
                case Part.Graphics or Part.HotSpot:
                    if(Better(t,graphics)) graphics=t;
                    break;
                default: Offer(t); break;
            }
        }
        Offer(processor);
        Offer(graphics);
        if(first==null) return [];
        if(second==null) return [Read(first)];
        if(first==graphics && second==processor) (first,second)=(second,first);
        return [Read(first),Read(second)];
    }

    private static int Priority(Part part)=>part switch
    {
        Part.Processor or Part.Graphics=>2,
        Part.Cores or Part.HotSpot=>1,
        _=>0
    };

    private static bool Better(Temperature candidate,Temperature? current)
    {
        if(current==null) return true;
        if(candidate.Level!=current.Level) return candidate.Level>current.Level;
        int priority=Priority(candidate.Part)-Priority(current.Part);
        if(priority!=0) return priority>0;
        if(candidate.Celsius!=current.Celsius) return candidate.Celsius>current.Celsius;
        return string.CompareOrdinal(candidate.Id,current.Id)<0;
    }

    private static string Number(Temperature t)=>t.Name.Split(' ').Skip(1)
        .FirstOrDefault(word=>int.TryParse(word,out _)) is string index ? " "+index : "";
    internal static string ShortName(Temperature t)=>t.Part switch
    {
        Part.Processor=>"CPU"+Number(t), Part.Graphics=>"GPU"+Number(t),
        Part.Socket=>"Base"+Number(t), Part.Board=>"Board"+Number(t),
        Part.GraphicsMemory=>"VRAM"+Number(t), Part.HotSpot=>"Spot"+Number(t),
        Part.Memory=>t.Name.Replace("Memory","RAM",StringComparison.OrdinalIgnoreCase),
        _=>Label(t)
    };

    internal static string Label(Temperature t)
    {
        string name=t.Part switch
        {
            Part.Processor=>"Processor"+Number(t),
            Part.Graphics=>"Graphics"+Number(t),
            Part.Cores=>t.Name.Replace("Processor cores","Cores",StringComparison.OrdinalIgnoreCase),
            Part.HotSpot=>"Hot spot"+Number(t),
            Part.GraphicsMemory=>"Video memory"+Number(t),
            Part.Drive=>t.Name.Replace("Storage drive","Drive",StringComparison.OrdinalIgnoreCase),
            _=>t.Name
        };
        return name.Length<=14 ? name : name[..10]+"…"+name[^3..];
    }
}
