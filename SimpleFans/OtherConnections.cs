using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SimpleFans;

public partial class MainWindow
{
    private readonly Dictionary<int,ConnectionRow> _connections=[];
    private int _fullConnections=-1;
    private sealed record ConnectionRow(RadioButton Auto,RadioButton Full,TextBlock Note)
    {
        public int Pending;
    }
    private ConnectionRow AddConnection(int id)
    {
        var line=new DockPanel {Margin=new Thickness(0,6,0,6)};
        var options=new StackPanel {Orientation=Orientation.Horizontal};
        var background=new Border {Padding=new Thickness(3),CornerRadius=new CornerRadius(7),
            VerticalAlignment=VerticalAlignment.Center,Child=options};
        background.SetResourceReference(Border.BackgroundProperty,"ControlBg");
        DockPanel.SetDock(background,Dock.Right);
        line.Children.Add(background);
        var label=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
        var name=new TextBlock {Text=$"Plug {id}",FontWeight=FontWeights.SemiBold,FontSize=13};
        name.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        label.Children.Add(name);
        var note=new TextBlock {FontSize=12,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
        note.SetResourceReference(TextBlock.ForegroundProperty,"WarmText");
        label.Children.Add(note);
        line.Children.Add(label);
        var divider=new Border {Child=line,BorderThickness=new Thickness(0,Connections.Children.Count==0 ? 0 : 1,0,0)};
        divider.SetResourceReference(Border.BorderBrushProperty,"Line");
        Connections.Children.Add(divider);
        RadioButton Button(string title)
        {
            var button=new RadioButton {Content=title};
            button.SetResourceReference(FrameworkElement.StyleProperty,"Segment");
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
        if(plugs.Length==0 && OtherNav.IsChecked==true) HomeNav.IsChecked=true;
        OtherNav.Visibility=plugs.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        int full=plugs.Count(x=>x.Full);
        if(_fullConnections!=full)
        {
            _fullConnections=full;
            OtherHeading.Text=full==0 ? "Other fan connections" : $"Other fan connections · {full} at full speed";
            OtherNav.Content=full==0 ? "Other fans" : $"Other fans ({full})";
        }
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
