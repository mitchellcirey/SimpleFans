using System.Text.Json;
using System.Windows.Media;

namespace SimpleFans;

internal enum Placement { TopLeft, TopRight, BottomLeft, BottomRight, Free }
internal enum WidgetNames { Full, Short, Off }
internal enum WidgetUnit { Home, Fahrenheit, Celsius }
internal enum WidgetFont { Segoe, Verdana, Mono }
internal enum WidgetInk { Names, Normal, Warm, Hot, Border, Background }

internal sealed record WidgetPosition(Placement Corner=Placement.TopRight,string Screen="",double X=1,double Y=0)
{
    internal WidgetPosition Validated() =>
        !Enum.IsDefined(Corner) || !double.IsFinite(X) || !double.IsFinite(Y) || Screen is not {Length:<=128}
            ? new() : this with { X=Math.Clamp(X,0,1),Y=Math.Clamp(Y,0,1) };
}

// These options only control presentation. Hardware and the heat thresholds are independent.
internal sealed record WidgetOptions
{
    public int Size {get;init;}=22;
    public bool Bold {get;init;}=true;
    public bool Stacked {get;init;}
    public bool Border {get;init;}=true;
    public bool Shadow {get;init;}=true;
    public bool Fade {get;init;}
    public bool Filled {get;init;}
    public int Opacity {get;init;}=90;
    public WidgetFont Font {get;init;}
    public WidgetUnit Unit {get;init;}
    public WidgetNames Names {get;init;}
    public WidgetPosition Position {get;init;}=new();
    public bool Pick {get;init;}
    public string[] Sensors {get;init;}=[];
    public Dictionary<string,string> Labels {get;init;}=new();
    public Dictionary<WidgetInk,int> Colors {get;init;}=new();

    public bool UseF(bool home)=>Unit==WidgetUnit.Home ? home : Unit==WidgetUnit.Fahrenheit;
    public Color ColorFor(WidgetInk ink,bool dark)
    {
        int rgb=Colors.TryGetValue(ink,out var picked) ? picked : ink switch
        {
            WidgetInk.Names=>dark ? 0xFFFFFF : 0x101823,
            WidgetInk.Normal=>dark ? 0x78EDC1 : 0x006448,
            WidgetInk.Warm=>dark ? 0xFFD26D : 0x834000,
            WidgetInk.Hot=>dark ? 0xFF848B : 0xB00E29,
            WidgetInk.Border=>dark ? 0x92959E : 0x647080,
            _=>dark ? 0x18191D : 0xFFFFFF
        };
        return Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    }

    internal string Serialize()=>JsonSerializer.Serialize(this);
    internal static WidgetOptions Load(string? json,bool previousBackground)
    {
        WidgetOptions fallback=new() {Filled=previousBackground,Opacity=previousBackground ? 100 : 90};
        if(json is not { Length:>0 and <=32768 }) return fallback;
        WidgetOptions? o;
        try { o=JsonSerializer.Deserialize<WidgetOptions>(json); }
        catch(JsonException) { return fallback; }
        if(o==null) return fallback;
        static bool Id(string? id)=>id is {Length:>0 and <=64} && !id.Any(char.IsControl);
        return o with
        {
            Size=Math.Clamp(o.Size,16,44),Opacity=Math.Clamp(o.Opacity,5,100),
            Font=Enum.IsDefined(o.Font) ? o.Font : WidgetFont.Segoe,
            Unit=Enum.IsDefined(o.Unit) ? o.Unit : WidgetUnit.Home,
            Names=Enum.IsDefined(o.Names) ? o.Names : WidgetNames.Full,
            Position=o.Position?.Validated() ?? new(),
            Sensors=(o.Sensors??[]).Where(Id).Distinct().Take(64).ToArray(),
            Labels=(o.Labels??new()).Where(p=>Id(p.Key) && p.Value is {Length:>0 and <=22} &&
                !p.Value.Any(char.IsControl)).Take(64).ToDictionary(),
            Colors=(o.Colors??new()).Where(p=>Enum.IsDefined(p.Key) && p.Value is >=0 and <=0xFFFFFF).ToDictionary()
        };
    }
}
