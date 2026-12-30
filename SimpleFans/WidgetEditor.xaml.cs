using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;

namespace SimpleFans;

public sealed class WidgetChoices : Border
{
    private readonly UniformGrid _buttons=new(){ Rows=1 };
    public event RoutedEventHandler? Changed;
    public WidgetChoices()
    {
        SetResourceReference(StyleProperty,"Pill");
        VerticalAlignment=VerticalAlignment.Center;
        Child=_buttons;
    }
    public string Items
    {
        get=>string.Join("|",_buttons.Children.Cast<RadioButton>().Select(b=>b.Content));
        set
        {
            foreach(var label in value.Split('|'))
            {
                var button=new RadioButton { Content=label,IsChecked=_buttons.Children.Count==0 };
                button.SetResourceReference(StyleProperty,"Segment");
                button.Click+=(_,e)=>Changed?.Invoke(this,e);
                _buttons.Children.Add(button);
            }
        }
    }
    internal int Index
    {
        get=>_buttons.Children.Cast<RadioButton>().TakeWhile(b=>b.IsChecked!=true).Count();
        set=>((RadioButton)_buttons.Children[value]).IsChecked=true;
    }
}

public partial class WidgetEditor : UserControl
{
    private bool _loading=true,_moving,_dark;
    private WidgetOptions _options=new();
    private WidgetSource[] _sources=[];
    private readonly WidgetStrip _preview=new(){MaxWidth=490,MaxHeight=240};
    private readonly Dictionary<WidgetInk,Ellipse> _dots=[];
    internal event Action<WidgetOptions>? Edited;
    internal event Action<bool>? ShowChanged,MoveRequested;

    public WidgetEditor()
    {
        InitializeComponent();
        PreviewHost.Child=_preview;
        AddCorners();
        AddSwatches();
    }
    internal void LoadOptions(WidgetOptions options,bool enabled)
    {
        _loading=true;
        _options=options;
        ShowSwitch.IsChecked=enabled;
        PlacementRow.IsEnabled=enabled;
        PlacementRow.Opacity=enabled ? 1 : .5;
        SizeControl.Value=options.Size;
        PickFont.Index=(int)options.Font;
        Layout.Index=options.Stacked ? 1 : 0;
        Bold.IsChecked=options.Bold;
        Shadow.IsChecked=options.Shadow;
        FrameSwitch.IsChecked=options.Border;
        Fade.IsChecked=options.Fade;
        Units.Index=(int)options.Unit;
        Names.Index=(int)options.Names;
        Selection.Index=options.Pick ? 1 : 0;
        FillControl.Value=options.Filled ? options.Opacity : 0;
        UpdateCaptions();
        BuildReadings();
        _loading=false;
    }
    private void UpdateCaptions()
    {
        SizeNumber.Text=_options.Size.ToString();
        FillNumber.Text=_options.Filled ? _options.Opacity+"%" : "Clear";
        SmartHint.Visibility=_options.Pick ? Visibility.Collapsed : Visibility.Visible;
        ReadingsList.Visibility=_options.Pick ? Visibility.Visible : Visibility.Collapsed;
        foreach(Button b in Corners.Children)
        {
            bool current=(Placement)b.Tag==_options.Position.Corner;
            b.SetResourceReference(BackgroundProperty,current ? "Selected" : "ControlBg");
            b.SetResourceReference(ForegroundProperty,current ? "Accent" : "TextSoft");
        }
        foreach(var (role,dot) in _dots)
            dot.Fill=new SolidColorBrush(_options.ColorFor(role,_dark));
    }
    private void Apply(WidgetOptions next)
    {
        if(_loading || next==_options) return;
        _options=next;
        UpdateCaptions();
        Edited?.Invoke(next);
    }
    internal void Preview(Temperature[] sensors,FanView[] fans,bool useF,bool dark,string empty)
    {
        if(_dark!=dark) { _dark=dark; UpdateCaptions(); }
        var sources=WidgetReadings.Sources(sensors,fans).ToArray();
        if(!_sources.SequenceEqual(sources))
        {
            _sources=sources;
            BuildReadings();
        }
        _preview.Update(sensors,useF,dark,_options,empty,fans);
    }
    private void ShowClicked(object sender,RoutedEventArgs e)=>ShowChanged?.Invoke(ShowSwitch.IsChecked==true);
    private void SectionChanged(object sender,RoutedEventArgs e)
    {
        StylePanel.Visibility=Section.Index==0 ? Visibility.Visible : Visibility.Collapsed;
        ReadingsPanel.Visibility=Section.Index==1 ? Visibility.Visible : Visibility.Collapsed;
        ColorsPanel.Visibility=Section.Index==2 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Edit(object sender,RoutedEventArgs e)
    {
        if(_loading) return;
        bool namesChanged=(WidgetNames)Names.Index!=_options.Names;
        Apply(_options with
        {
            Size=(int)SizeControl.Value,Font=(WidgetFont)PickFont.Index,Stacked=Layout.Index==1,
            Bold=Bold.IsChecked==true,Shadow=Shadow.IsChecked==true,Border=FrameSwitch.IsChecked==true,
            Fade=Fade.IsChecked==true,Unit=(WidgetUnit)Units.Index,Names=(WidgetNames)Names.Index,
            Filled=FillControl.Value>0,Opacity=FillControl.Value>0 ? (int)FillControl.Value : _options.Opacity
        });
        if(namesChanged) BuildReadings();
    }
    private void SelectReadings(object sender,RoutedEventArgs e)
    {
        var ids=_options.Sensors;
        if(Selection.Index==1 && ids.Length==0)
        {
            ids=_sources.Where(s=>s.Primary).Select(s=>s.Id).ToArray();
            if(ids.Length==0) ids=_sources.Take(2).Select(s=>s.Id).ToArray();
        }
        Apply(_options with {Pick=Selection.Index==1,Sensors=ids});
        BuildReadings();
    }
    private void ResetClick(object sender,RoutedEventArgs e)
    {
        MoveRequested?.Invoke(false);
        LoadOptions(new(),ShowSwitch.IsChecked==true);
        Edited?.Invoke(_options);
    }

    private void MoveClick(object sender,RoutedEventArgs e)=>MoveRequested?.Invoke(!_moving);
    internal void SetMoving(bool active)
    {
        _moving=active;
        MoveCaption.Text=active ? "Cancel" : "Move widget";
        MoveHint.Text=active ? "Drag the widget. Release to lock." : "";
        Corners.Visibility=active ? Visibility.Collapsed : Visibility.Visible;
    }
    private void AddCorners()
    {
        foreach(var corner in new[]{Placement.TopLeft,Placement.TopRight,Placement.BottomLeft,Placement.BottomRight})
        {
            var icon=new Grid {Width=21,Height=15};
            var edge=new Border {BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(3)};
            var mark=new Border {Width=8,Height=5,Margin=new Thickness(3),CornerRadius=new CornerRadius(1),
                HorizontalAlignment=corner is Placement.TopLeft or Placement.BottomLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment=corner is Placement.TopLeft or Placement.TopRight ? VerticalAlignment.Top : VerticalAlignment.Bottom};
            icon.Children.Add(edge);
            icon.Children.Add(mark);
            string name=corner switch {Placement.TopLeft=>"Top left",Placement.TopRight=>"Top right",
                Placement.BottomLeft=>"Bottom left",_=>"Bottom right"};
            var b=ActionButton(icon,name);
            edge.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("Foreground"){Source=b});
            mark.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Foreground"){Source=b});
            b.Tag=corner;
            b.Margin=new Thickness(5,0,0,0);
            b.Click+=(_,_)=>Apply(_options with {Position=new(corner,_options.Position.Screen)});
            Corners.Children.Add(b);
        }
    }
    private static Button ActionButton(object content,string name)
    {
        var button=new Button {Content=content,ToolTip=name};
        button.SetResourceReference(StyleProperty,"Action");
        AutomationProperties.SetName(button,name);
        return button;
    }
    private void AddSwatches()
    {
        foreach(var ink in Enum.GetValues<WidgetInk>())
        {
            var row=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left};
            var dot=new Ellipse {Width=18,Height=18,StrokeThickness=1,Margin=new Thickness(0,0,9,0)};
            dot.SetResourceReference(Shape.StrokeProperty,"TrackBase");
            _dots.Add(ink,dot);
            row.Children.Add(dot);
            row.Children.Add(new TextBlock {Text=ink.ToString(),FontSize=13,VerticalAlignment=VerticalAlignment.Center});
            var button=ActionButton(row,"Choose "+ink.ToString().ToLowerInvariant()+" color");
            button.SetResourceReference(BackgroundProperty,"ControlBg");
            button.Padding=new Thickness(13,10,5,10);
            button.Margin=new Thickness(4);
            button.Click+=(_,_)=>PickColor(ink);
            Swatches.Children.Add(button);
        }
    }
    private sealed class Owner(nint handle) : Forms.IWin32Window {public nint Handle=>handle;}
    private void PickColor(WidgetInk ink)
    {
        var c=_options.ColorFor(ink,_dark);
        using var picker=new Forms.ColorDialog {FullOpen=true,Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B)};
        var window=Window.GetWindow(this);
        if(window==null || picker.ShowDialog(new Owner(new WindowInteropHelper(window).Handle))!=Forms.DialogResult.OK) return;
        SetColor(ink,picker.Color.ToArgb()&0xFFFFFF);
    }
    internal void SetColor(WidgetInk ink,int color)
    {
        var next=_options with {Colors=new(_options.Colors){[ink]=color}};
        if(ink==WidgetInk.Background) next=next with {Filled=true};
        if(ink==WidgetInk.Border) next=next with {Border=true};
        Apply(next);
        _loading=true;
        FrameSwitch.IsChecked=next.Border;
        FillControl.Value=next.Filled ? next.Opacity : 0;
        _loading=false;
    }
    private void ClearColors(object sender,RoutedEventArgs e)=>Apply(_options with {Colors=new()});
}
