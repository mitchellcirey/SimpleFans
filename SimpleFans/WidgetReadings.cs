namespace SimpleFans;

internal readonly record struct WidgetReading(string Label,string Value,Heat Level);

internal static class WidgetReadings
{
    internal static WidgetReading[] Select(Temperature[] temperatures,bool fahrenheit)
    {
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
        WidgetReading Read(Temperature t)=>new(Label(t),t.Value(fahrenheit),t.Level);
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

    private static string Label(Temperature t)
    {
        string name=t.Part switch
        {
            Part.Processor=>"Processor",
            Part.Graphics=>"Graphics",
            Part.Cores=>t.Name.Replace("Processor cores","Cores",StringComparison.OrdinalIgnoreCase),
            Part.HotSpot=>"Hot spot",
            Part.GraphicsMemory=>"Video memory",
            Part.Drive=>t.Name.Replace("Storage drive","Drive",StringComparison.OrdinalIgnoreCase),
            _=>t.Name
        };
        return name.Length<=14 ? name : name[..10]+"…"+name[^3..];
    }
}
