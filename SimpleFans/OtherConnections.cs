using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleFans;

public partial class MainWindow
{
    private readonly Dictionary<int,ConnectionRow> _connections=[];
    private sealed record ConnectionRow(RadioButton Auto,RadioButton Full,TextBlock Note)
    {
        public int Pending;
    }
    private void OtherExpanded(object? sender,RoutedEventArgs args)
    {
        // Keep the newly revealed switches in view on smaller screens.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>Other.BringIntoView()));
    }
    private ConnectionRow AddConnection(int id)
    {
        var line=new DockPanel {Margin=new Thickness(0,4,0,4)};
        var options=new StackPanel {Orientation=Orientation.Horizontal};
        var background=new Border {Padding=new Thickness(2),CornerRadius=new CornerRadius(7),
            Background=new SolidColorBrush(Color.FromRgb(232,238,246)),Child=options};
        DockPanel.SetDock(background,Dock.Right);
        line.Children.Add(background);
        var label=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
        label.Children.Add(new TextBlock {Text=$"Plug {id}",FontWeight=FontWeights.SemiBold});
        var note=new TextBlock {FontSize=12,Foreground=new SolidColorBrush(Color.FromRgb(169,68,10)),
            TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
        label.Children.Add(note);
        line.Children.Add(label);
        Connections.Children.Add(line);
        RadioButton Button(string title)
        {
            var button=new RadioButton {Content=title,Style=(Style)FindResource("Units"),MinWidth=62,FontSize=13};
            AutomationProperties.SetName(button,$"Plug {id} {title}");
            options.Children.Add(button);
            return button;
        }
        var row=new ConnectionRow(Button("Auto"),Button("Full speed"),note);
        row.Auto.Click+=(_,_)=>row.Pending=Submit("auto",id,0);
        row.Full.Click+=(_,_)=>row.Pending=Submit("full",id,100);
        return row;
    }
    private void ShowConnections(PlugView[] plugs,int serial)
    {
        if(!_connections.Keys.SequenceEqual(plugs.Select(f=>f.Id)))
        {
            _connections.Clear();
            Connections.Children.Clear();
            foreach(var plug in plugs) _connections.Add(plug.Id,AddConnection(plug.Id));
        }
        OtherPanel.Visibility=plugs.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        int full=plugs.Count(x=>x.Full);
        Other.Header=full==0 ? "Other fan connections" : $"Other fan connections · {full} on full";
        foreach(var plug in plugs)
        {
            var row=_connections[plug.Id];
            if(serial<row.Pending && plug.Ready) continue;
            row.Auto.IsChecked=!plug.Full;
            row.Full.IsChecked=plug.Full;
            row.Auto.IsEnabled=plug.Ready || plug.Full;
            row.Full.IsEnabled=plug.Ready;
            row.Note.Text=plug.Note ?? "";
            row.Note.Visibility=plug.Note==null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
