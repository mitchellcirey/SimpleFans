using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace SimpleFans;

// The preview and floating window render the same dashboard readings at native size.
internal sealed class WidgetStrip : Border
{
    private sealed class Slot : Grid
    {
        private readonly TextBlock _label=new(),_value=new(),_warning=new();
        private readonly Border _rule=new(){Width=1,VerticalAlignment=VerticalAlignment.Center};
        private WidgetReading? _last;

        public Slot()
        {
            int column=0;
            foreach(var element in new FrameworkElement[]{_rule,_label,_warning,_value})
            {
                ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                FrameworkElement cell=element is TextBlock ? new Border {Child=element} : element;
                SetColumn(cell,column++);
                cell.VerticalAlignment=VerticalAlignment.Center;
                Children.Add(cell);
            }
            _value.TextAlignment=TextAlignment.Right;
            Typography.SetNumeralAlignment(_value,FontNumeralAlignment.Tabular);
        }
        public void Configure(WidgetStrip parent,WidgetOptions style,int index)
        {
            _last=null;
            var names=style.Names!=WidgetNames.Off;
            _rule.Visibility=index==0 || style.Stacked || !style.Border ? Visibility.Collapsed : Visibility.Visible;
            _rule.Height=style.Size*.85;
            _rule.Background=parent.Ink(WidgetInk.Border);
            _rule.Margin=new Thickness(2,0,12,0);
            _label.Visibility=names ? Visibility.Visible : Visibility.Collapsed;
            _label.Foreground=parent.Ink(WidgetInk.Names);
            _label.FontSize=Math.Round(style.Size*.79);
            _label.FontWeight=style.Bold ? FontWeights.SemiBold : FontWeights.Normal;
            _label.Margin=new Thickness(0,0,8,0);
            _warning.FontSize=Math.Round(style.Size*.75);
            _warning.FontWeight=FontWeights.Bold;
            _warning.Margin=new Thickness(0,0,7,0);
            _value.FontSize=style.Size;
            _value.FontWeight=style.Bold ? FontWeights.Bold : FontWeights.Normal;
            ColumnDefinitions[1].SharedSizeGroup=style.Stacked ? "PartNames" : null;
            ColumnDefinitions[3].SharedSizeGroup=style.Stacked ? "Numbers" : null;
            Margin=new Thickness(5,2,5,2);
            parent.Shadow(_label,WidgetInk.Names);
        }
        public void Set(WidgetStrip parent,WidgetReading reading)
        {
            if(reading==_last) return;
            if(_last?.Label!=reading.Label) _label.Text=reading.Label;
            if(_last?.Level!=reading.Level)
            {
                var ink=reading.Level switch
                {
                    Heat.Hot=>WidgetInk.Hot,Heat.Warm=>WidgetInk.Warm,
                    Heat.Missing=>WidgetInk.Names,_=>WidgetInk.Normal
                };
                _value.Foreground=_warning.Foreground=parent.Ink(ink);
                _warning.Text=reading.Level==Heat.Hot ? "Hot" : "Warm";
                _warning.Visibility=reading.Level>=Heat.Warm ? Visibility.Visible : Visibility.Collapsed;
                parent.Shadow(_value,ink);
                parent.Shadow(_warning,ink);
            }
            _value.Text=reading.Value;
            _last=reading;
        }
    }
    private readonly WrapPanel _row=new();
    private readonly List<Slot> _slots=[];
    private readonly TextBlock _notice=new(){FontWeight=FontWeights.SemiBold,Margin=new Thickness(5,2,5,2)};
    private readonly Dictionary<WidgetInk,SolidColorBrush> _inks=new();
    private WidgetOptions? _style;
    private bool _dark,_moving;
    private static readonly DropShadowEffect DarkShade=Shade(Colors.Black,3,1),LightShade=Shade(Colors.White,3,1);
    private static readonly DropShadowEffect DarkGlow=Shade(Colors.Black,3,0),LightGlow=Shade(Colors.White,3,0);
    internal bool Hot {get;private set;}
    internal string Summary {get;private set;}="";

    internal WidgetStrip()
    {
        UseLayoutRounding=true;
        SnapsToDevicePixels=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        Grid.SetIsSharedSizeScope(_row,true);
        _row.Children.Add(_notice);
        Child=_row;
    }
    private static DropShadowEffect Shade(Color color,double blur,double offset)
    {
        var effect=new DropShadowEffect {Color=color,BlurRadius=blur,ShadowDepth=offset,Direction=270,Opacity=1};
        effect.Freeze();
        return effect;
    }
    private SolidColorBrush Ink(WidgetInk role)=>_inks[role];
    private void Shadow(TextBlock text,WidgetInk role)
    {
        var c=Ink(role).Color;
        bool light=c.R*3+c.G*6+c.B>1300;
        text.Effect=_style!.Shadow ? (light ? DarkShade : LightShade) : null;
        if(text.Parent is Border cell)
            cell.Effect=_style.Shadow && (!_style.Filled || _style.Opacity<75) ? (light ? DarkGlow : LightGlow) : null;
    }
    private void Frame()
    {
        if(_style==null) return;
        BorderThickness=new Thickness(_moving || _style.Border ? 1 : 0);
        BorderBrush=_moving ? Brushes.Gold : Ink(Hot ? WidgetInk.Hot : WidgetInk.Border);
        Background=_style.Filled ? Ink(WidgetInk.Background) : Brushes.Transparent;
    }
    internal void Moving(bool moving)
    {
        _moving=moving;
        Frame();
    }
    private void Configure(WidgetOptions style,bool dark)
    {
        _dark=dark;
        _style=style;
        foreach(var role in Enum.GetValues<WidgetInk>())
        {
            var brush=new SolidColorBrush(style.ColorFor(role,dark));
            if(role==WidgetInk.Background) brush.Opacity=style.Opacity/100.0;
            brush.Freeze();
            _inks[role]=brush;
        }
        TextElement.SetFontFamily(this,new FontFamily(style.Font switch
        {
            WidgetFont.Verdana=>"Verdana",WidgetFont.Mono=>"Consolas",_=>"Segoe UI"
        }));
        CornerRadius=new CornerRadius(Math.Round(style.Size*.45));
        Padding=new Thickness(7,3,7,3);
        _row.Orientation=style.Stacked ? Orientation.Vertical : Orientation.Horizontal;
        _notice.Foreground=Ink(WidgetInk.Names);
        _notice.FontSize=Math.Round(style.Size*.82);
        Shadow(_notice,WidgetInk.Names);
        Frame();
        for(int i=0;i<_slots.Count;i++) _slots[i].Configure(this,style,i);
    }
    internal void Update(Temperature[] sensors,bool useF,bool dark,WidgetOptions style,string empty="No readings",FanView[]? fans=null)
    {
        if(_dark!=dark || _style!=style) Configure(style,dark);
        var readings=WidgetReadings.Select(sensors,useF,style,fans);
        if(readings.Length==0 && style.Pick && (sensors.Length>0 || fans?.Length>0))
            empty=style.Sensors.Length==0 ? "Pick readings" : "Unavailable";
        _notice.Visibility=readings.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        if(readings.Length==0) _notice.Text=empty;
        while(_slots.Count<readings.Length)
        {
            var slot=new Slot();
            slot.Configure(this,style,_slots.Count);
            _slots.Add(slot);
            _row.Children.Add(slot);
        }
        while(_slots.Count>readings.Length)
        {
            _row.Children.Remove(_slots[^1]);
            _slots.RemoveAt(_slots.Count-1);
        }
        for(int i=0;i<readings.Length;i++) _slots[i].Set(this,readings[i]);
        bool hot=readings.Any(r=>r.Level==Heat.Hot);
        if(hot!=Hot) { Hot=hot; Frame(); }
        string summary=readings.Length==0 ? empty : string.Join(", ",readings.Select(r=>
            r.Level==Heat.Normal ? $"{r.Label} {r.Value}" : $"{r.Label} {r.Level} {r.Value}"));
        if(Summary==summary) return;
        Summary=summary;
        AutomationProperties.SetName(this,summary);
    }
}
