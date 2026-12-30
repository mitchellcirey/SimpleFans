using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SimpleFans;

// This view only receives the dashboard's snapshot. It never polls the hardware.
internal sealed class WidgetStrip : Border
{
    // A narrow stroke behind the glyphs keeps text legible on both white and black
    // windows. The real text remains available to Windows accessibility tools.
    private sealed class Label : Decorator
    {
        private static readonly DependencyProperty OutlineProperty=DependencyProperty.Register(
            "Outline",typeof(Pen),typeof(Label),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
        private readonly TextBlock _text;
        public Label(double size,FontWeight weight,bool number=false)
        {
            Child=_text=new TextBlock {FontSize=size,FontWeight=weight};
            if(number)
            {
                _text.HorizontalAlignment=HorizontalAlignment.Right;
                Typography.SetNumeralAlignment(_text,FontNumeralAlignment.Tabular);
            }
            SetResourceReference(OutlineProperty,"Outline");
        }
        public void Color(string key)=>_text.SetResourceReference(TextBlock.ForegroundProperty,key);
        public string Text
        {
            set
            {
                if(_text.Text==value) return;
                _text.Text=value;
                InvalidateVisual();
            }
        }
        protected override void OnRender(DrawingContext dc)
        {
            if(GetValue(OutlineProperty) is not Pen {Thickness:>0} pen || _text.Text.Length==0) return;
            var face=new Typeface(_text.FontFamily,_text.FontStyle,_text.FontWeight,_text.FontStretch);
            var text=new FormattedText(_text.Text,_text.Language.GetSpecificCulture(),_text.FlowDirection,face,
                _text.FontSize,pen.Brush,null,TextFormattingMode.Display,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var offset=VisualTreeHelper.GetOffset(_text);
            dc.DrawGeometry(pen.Brush,pen,text.BuildGeometry(new Point(offset.X,offset.Y)));
        }
    }

    private sealed class Slot : StackPanel
    {
        private readonly Label _label=new(13,FontWeights.SemiBold);
        private readonly Label _value=new(14,FontWeights.Bold,true);
        private readonly Label _warning=new(12,FontWeights.Bold);
        private readonly Border _badge=new() { CornerRadius=new CornerRadius(4),
            Padding=new Thickness(4,1,4,2),Margin=new Thickness(5,0,0,0) };
        private WidgetReading? _last;
        public Slot()
        {
            Orientation=Orientation.Horizontal;
            _label.Color("TextSoft");
            _badge.Child=_warning;
            _value.Margin=new Thickness(5,0,0,1);
            foreach(FrameworkElement element in new FrameworkElement[]{_label,_badge,_value})
            {
                element.VerticalAlignment=VerticalAlignment.Center;
                Children.Add(element);
            }
        }
        public void Set(WidgetReading reading,bool useF)
        {
            if(_last==reading) return;
            if(_last?.Label!=reading.Label) _label.Text=reading.Label;
            if(_last?.Level!=reading.Level)
            {
                bool hot=reading.Level==Heat.Hot;
                string color=hot ? "HotText" : reading.Level==Heat.Warm ? "WarmText" : "Good";
                _value.Color(color);
                _warning.Color(color);
                _warning.Text=hot ? "Hot" : "Warm";
                _badge.SetResourceReference(Border.BackgroundProperty,hot ? "HotBg" : "WarmBg");
                _badge.Visibility=reading.Level>=Heat.Warm ? Visibility.Visible : Visibility.Collapsed;
            }
            _value.MinWidth=useF ? 38 : 32;
            _value.Text=reading.Value;
            _last=reading;
        }
    }
    private readonly Slot _left=new(),_right=new();
    private readonly Border _divider=new(){ Width=1,Height=14,Margin=new Thickness(10,0,10,0) };
    private readonly Label _notice=new(12,FontWeights.SemiBold){VerticalAlignment=VerticalAlignment.Center};
    private bool? _dark,_filled;
    internal bool Hot {get;private set;}
    internal string Summary {get;private set;}="";

    internal WidgetStrip()
    {
        CornerRadius=new CornerRadius(9);
        BorderThickness=new Thickness(1);
        Padding=new Thickness(10,0,10,0);
        Height=31;
        UseLayoutRounding=true;
        SnapsToDevicePixels=true;
        TextElement.SetFontFamily(this,new FontFamily("Segoe UI"));
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        SetResourceReference(BackgroundProperty,"TopBar");
        SetResourceReference(BorderBrushProperty,"TrackBase");
        _divider.SetResourceReference(BackgroundProperty,"TrackBase");
        _notice.Color("TextSoft");
        var row=new StackPanel {Orientation=Orientation.Horizontal};
        row.Children.Add(_left);
        row.Children.Add(_divider);
        row.Children.Add(_right);
        row.Children.Add(_notice);
        Child=new Viewbox {Child=row,MaxWidth=288,StretchDirection=StretchDirection.DownOnly};
    }

    private void ApplyStyle(bool dark,bool filled)
    {
        if(_dark==dark && _filled==filled) return;
        _dark=dark;
        _filled=filled;
        Appearance.Apply(Resources,dark);
        var outline=new Pen(dark ? Brushes.Black : Brushes.White,filled ? 0 : 2) {LineJoin=PenLineJoin.Round};
        outline.Freeze();
        Resources["Outline"]=outline;
        if(!filled)
        {
            // Leave the entire interior clear, including the space behind warnings.
            Resources["TopBar"]=Resources["WarmBg"]=Resources["HotBg"]=Brushes.Transparent;
            Resources["TextSoft"]=Resources["TextMain"];
            Resources["TrackBase"]=Brushes.Gray;
        }
    }
    internal void Update(Temperature[] sensors,bool useF,bool dark,bool filled=false,string empty="No readings")
    {
        ApplyStyle(dark,filled);
        var readings=WidgetReadings.Select(sensors,useF);
        _notice.Visibility=readings.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        _left.Visibility=readings.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        _right.Visibility=_divider.Visibility=readings.Length>1 ? Visibility.Visible : Visibility.Collapsed;
        if(readings.Length==0) _notice.Text=empty;
        if(readings.Length>0) _left.Set(readings[0],useF);
        if(readings.Length>1) _right.Set(readings[1],useF);
        bool hot=readings.Any(r=>r.Level==Heat.Hot);
        if(hot!=Hot)
        {
            Hot=hot;
            SetResourceReference(BorderBrushProperty,hot ? "HotText" : "TrackBase");
        }
        string summary=readings.Length==0 ? empty : string.Join(", ",readings.Select(r=>
            r.Level==Heat.Normal ? $"{r.Label} {r.Value}" : $"{r.Label} {r.Level} {r.Value}"));
        if(Summary==summary) return;
        Summary=summary;
        AutomationProperties.SetName(this,summary);
    }
}
