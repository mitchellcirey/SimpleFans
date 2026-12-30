using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SimpleFans;

public partial class MainWindow
{
    private bool _useFahrenheit=!RegionInfo.CurrentRegion.IsMetric;
    private Temperature[] _lastTemperatures=[];
    private readonly Dictionary<string,TemperatureRow> _temperatureRows=[];

    private void ChangeUnits(object sender,RoutedEventArgs args)
    {
        _useFahrenheit=Fahrenheit.IsChecked==true;
        ShowTemperatures(_lastTemperatures);
        SaveAppearance();
        RefreshHealth();
    }
    internal void ShowTemperatures(Temperature[] temperatures)
    {
        _lastTemperatures=temperatures;
        if(!_temperatureRows.Keys.SequenceEqual(temperatures.Select(t=>t.Id)))
        {
            TemperatureRows.Children.Clear();
            _temperatureRows.Clear();
            foreach(var t in temperatures)
            {
                var row=new TemperatureRow();
                TemperatureRows.Children.Add(row.View);
                _temperatureRows.Add(t.Id,row);
            }
        }
        foreach(var t in temperatures) _temperatureRows[t.Id].Show(t,_useFahrenheit);
        TemperaturePanel.Visibility=temperatures.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshWidget();
    }
}

internal sealed class TemperatureRow
{
    private Temperature? _last;
    private bool _lastFahrenheit;
    public Grid View {get;}=new() {Height=32,Background=Brushes.Transparent};
    private readonly TextBlock _name=new() {VerticalAlignment=VerticalAlignment.Center,FontSize=13,
        TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly TextBlock _reading=new() {VerticalAlignment=VerticalAlignment.Center,
        FontSize=14,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Right,MinWidth=50};
    private readonly TextBlock _state=new() {FontSize=12,FontWeight=FontWeights.SemiBold};
    private readonly Border _badge=new(){VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(8,2,8,3),
        Margin=new Thickness(0,0,6,0),CornerRadius=new CornerRadius(11)};
    private readonly Ellipse _dot=new(){Width=7,Height=7,VerticalAlignment=VerticalAlignment.Center,
        Margin=new Thickness(0,0,10,0),HorizontalAlignment=HorizontalAlignment.Left };
    private readonly Border _meter=new(){Width=120,Height=4,VerticalAlignment=VerticalAlignment.Center,
        Margin=new Thickness(12,0,12,0),CornerRadius=new CornerRadius(2)};
    private readonly Border _fill=new(){HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(2)};

    public TemperatureRow()
    {
        View.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        View.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        View.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        View.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        _meter.SetResourceReference(Border.BackgroundProperty,"TrackBase");
        _meter.Child=_fill;
        _badge.Child=_state;
        var group=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        group.Children.Add(_badge); group.Children.Add(_reading);
        Grid.SetColumn(_name,1); Grid.SetColumn(_meter,2); Grid.SetColumn(group,3);
        View.Children.Add(_dot); View.Children.Add(_name); View.Children.Add(_meter); View.Children.Add(group);
        Typography.SetNumeralAlignment(_reading,FontNumeralAlignment.Tabular);
        AutomationProperties.SetLiveSetting(_state,AutomationLiveSetting.Polite);
        View.SizeChanged+=(_,e)=>_meter.Visibility=e.NewSize.Width<410 ? Visibility.Collapsed : Visibility.Visible;
    }
    private void SetLevel(Heat level)
    {
        string color=level switch {
            Heat.Normal=>"Good",Heat.Warm=>"WarmText",Heat.Hot=>"HotText",_=>"TextDim" };
        _name.SetResourceReference(TextBlock.ForegroundProperty,level==Heat.Hot ? "HotText" : "TextMain");
        _name.FontWeight=level==Heat.Hot ? FontWeights.SemiBold : FontWeights.Normal;
        _dot.SetResourceReference(Shape.FillProperty,color);
        _reading.SetResourceReference(TextBlock.ForegroundProperty,color);
        _fill.SetResourceReference(Border.BackgroundProperty,color);
        _fill.Opacity=level==Heat.Normal ? 0.75 : 1;
        _meter.Opacity=level==Heat.Missing ? 0 : 1;
        _state.Text=level switch { Heat.Warm=>"Warm",Heat.Hot=>"Hot",_=>"" };
        _badge.Visibility=_state.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        if(level is Heat.Warm or Heat.Hot)
        {
            _state.SetResourceReference(TextBlock.ForegroundProperty,color);
            _badge.SetResourceReference(Border.BackgroundProperty,level==Heat.Hot ? "HotBg" : "WarmBg");
        }
    }
    public void Show(Temperature t,bool useF)
    {
        if(t==_last && useF==_lastFahrenheit) return;
        if(_last?.Level!=t.Level) SetLevel(t.Level);
        var (warm,hot)=t.Limits;
        if(_last?.Level!=t.Level || _last?.Part!=t.Part || useF!=_lastFahrenheit)
            View.ToolTip=t.Level==Heat.Missing ? "Waiting for a reading." :
                $"Warm at {Temperature.Display(warm,useF)} · Hot at {Temperature.Display(hot,useF)}";
        // A full bar means this part reached its own Hot threshold, in either display unit.
        double width=t.Level==Heat.Missing ? 0 :
            Math.Floor(_meter.Width*Math.Clamp(t.Celsius.GetValueOrDefault()/hot,0,1));
        if(_fill.Width!=width) _fill.Width=width;
        string reading=t.Value(useF);
        if(_name.Text!=t.Name || _reading.Text!=reading || _last?.Level!=t.Level)
        {
            _name.Text=t.Name;
            _reading.Text=reading;
            AutomationProperties.SetName(_reading,t.Name+" "+t.Level+" "+reading);
        }
        _last=t;
        _lastFahrenheit=useF;
    }
}
