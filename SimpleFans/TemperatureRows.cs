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
    }
}

internal sealed class TemperatureRow
{
    private static SolidColorBrush ColorBrush(byte r,byte g,byte b)
    {
        var brush=new SolidColorBrush(Color.FromRgb(r,g,b));
        brush.Freeze();
        return brush;
    }
    private static readonly Brush Label=ColorBrush(47,65,86),Green=ColorBrush(0,113,77),
        Amber=ColorBrush(143,72,0),Red=ColorBrush(185,29,45),Quiet=ColorBrush(99,113,131),
        AmberFill=ColorBrush(255,235,196),GreenDot=ColorBrush(20,150,107),
        OrangeDot=ColorBrush(208,110,0),RedLabel=ColorBrush(168,23,38);
    public Grid View {get;}=new() {Height=32,Background=Brushes.Transparent};
    private readonly TextBlock _name=new() {VerticalAlignment=VerticalAlignment.Center, FontSize=14,
        TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly TextBlock _reading=new() { VerticalAlignment=VerticalAlignment.Center,
        FontSize=15,FontWeight=FontWeights.SemiBold, TextAlignment=TextAlignment.Right,MinWidth=53 };
    private readonly TextBlock _state=new() { VerticalAlignment=VerticalAlignment.Center,
        FontSize=13,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,7,0) };
    private readonly Border _badge=new(){HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,
        Padding=new Thickness(9,3,9,4),Margin=new Thickness(0,0,-9,0),CornerRadius=new CornerRadius(6)};
    private readonly Ellipse _dot=new(){ Width=7,Height=7,VerticalAlignment=VerticalAlignment.Center,
        Margin=new Thickness(0,0,10,0),HorizontalAlignment=HorizontalAlignment.Left };
    public TemperatureRow()
    {
        View.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        View.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        View.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Grid.SetColumn(_name,1); Grid.SetColumn(_badge,2);
        var group=new StackPanel { Orientation=Orientation.Horizontal };
        group.Children.Add(_state); group.Children.Add(_reading);
        _badge.Child=group;
        View.Children.Add(_dot); View.Children.Add(_name); View.Children.Add(_badge);
        Typography.SetNumeralAlignment(_reading,FontNumeralAlignment.Tabular);
    }
    public void Show(Temperature t,bool useF)
    {
        _name.Text=t.Name;
        _name.Foreground=t.Level==Heat.Hot ? RedLabel : Label;
        _reading.Text=t.Value(useF);
        _state.Text=t.Level switch { Heat.Warm=>"Warm", Heat.Hot=>"Hot", _=>"" };
        _state.Visibility=_state.Text.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        _name.FontWeight=t.Level==Heat.Hot ? FontWeights.SemiBold : FontWeights.Normal;
        _dot.Fill=t.Level switch {Heat.Normal=>GreenDot,Heat.Warm=>OrangeDot,Heat.Hot=>Red,_=>Quiet};
        _reading.Foreground=_state.Foreground=t.Level switch {
            Heat.Normal=>Green,Heat.Warm=>Amber,Heat.Hot=>Brushes.White,_=>Quiet };
        _badge.Background=t.Level switch {Heat.Warm=>AmberFill,Heat.Hot=>Red,_=>Brushes.Transparent};
        var (warm,hot)=t.Limits;
        View.ToolTip= t.Level==Heat.Missing ? "Waiting for a reading." :
            $"Warm at {Temperature.Display(warm,useF)} · Hot at {Temperature.Display(hot,useF)}";
        AutomationProperties.SetName(_reading,t.Name+" "+t.Level+" "+_reading.Text);
        AutomationProperties.SetLiveSetting(_state,AutomationLiveSetting.Polite);
    }
}
