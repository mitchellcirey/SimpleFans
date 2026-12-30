using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace SimpleFans;

public partial class WidgetEditor
{
    private void BuildReadings()
    {
        ReadingsList.Children.Clear();
        if(!_options.Pick) return;
        if(_sources.Length==0)
        {
            ReadingsList.Children.Add(new TextBlock {Text="Waiting for readings…",Margin=new Thickness(0,5,0,10)});
            return;
        }
        var sources=_sources.ToDictionary(s=>s.Id);
        var enabled=_options.Sensors.Where(sources.ContainsKey).ToArray();
        foreach(var id in enabled.Concat(sources.Keys.Except(enabled)))
        {
            var sensor=sources[id];
            int index=Array.IndexOf(enabled,id);
            bool selected=index>=0;
            var row=new DockPanel {Height=39};
            var toggle=new CheckBox {IsChecked=selected,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
            toggle.SetResourceReference(StyleProperty,"Switch");
            AutomationProperties.SetName(toggle,"Show "+sensor.Name);
            toggle.Click+=(_,_)=>{
                var ids=_options.Sensors.Where(sources.ContainsKey).ToList();
                if(toggle.IsChecked==true) ids.Add(id); else ids.Remove(id);
                Apply(_options with {Sensors=ids.ToArray()});
                BuildReadings();
            };
            row.Children.Add(toggle);
            if(selected)
            {
                foreach(int step in new[]{1,-1})
                {
                    var path=new System.Windows.Shapes.Path {Data=Geometry.Parse(step>0 ? "M1 2 L6 7 11 2" : "M1 7 L6 2 11 7"),
                        StrokeThickness=1.6,Width=12,Height=9};
                    path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"TextSoft");
                    var move=ActionButton(path,"Move "+sensor.Name+(step<0 ? " up" : " down"));
                    move.IsEnabled=index+step>=0 && index+step<enabled.Length;
                    move.Height=29;
                    DockPanel.SetDock(move,Dock.Right);
                    move.Click+=(_,_)=>{
                        var ids=enabled.ToArray();
                        (ids[index],ids[index+step])=(ids[index+step],ids[index]);
                        Apply(_options with {Sensors=ids});
                        BuildReadings();
                    };
                    row.Children.Add(move);
                }
                var alias=new TextBox { MinWidth=90,MaxWidth=150,FontSize=13,VerticalContentAlignment=VerticalAlignment.Center,
                    MaxLength=22,Padding=new Thickness(7,2,7,2),Margin=new Thickness(6,5,6,5),
                    Text=_options.Labels.GetValueOrDefault(id,""),ToolTip="Custom name for "+sensor.Name };
                alias.SetResourceReference(BackgroundProperty,"ControlBg");
                alias.SetResourceReference(ForegroundProperty,"TextMain");
                alias.SetResourceReference(BorderBrushProperty,"Line");
                alias.SetResourceReference(TextBox.CaretBrushProperty,"TextMain");
                AutomationProperties.SetName(alias,"Custom name for "+sensor.Name);
                var field=new Grid {Width=150,Visibility=_options.Names==WidgetNames.Off ? Visibility.Collapsed : Visibility.Visible};
                var hint=new TextBlock {Text="Rename…",FontSize=12,IsHitTestVisible=false,
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,0,0)};
                hint.SetResourceReference(TextBlock.ForegroundProperty,"TextDim");
                field.Children.Add(alias);
                field.Children.Add(hint);
                void Hint()=>hint.Visibility=alias.Text.Length==0 && !alias.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
                alias.IsKeyboardFocusedChanged+=(_,_)=>Hint();
                Hint();
                alias.TextChanged+=(_,_)=>{
                    Hint();
                    var labels=new Dictionary<string,string>(_options.Labels);
                    string name=alias.Text.Trim();
                    if(name.Length==0) labels.Remove(id); else labels[id]=name;
                    Apply(_options with { Labels=labels });
                };
                DockPanel.SetDock(field,Dock.Right);
                row.Children.Add(field);
            }
            var title=new TextBlock { Text=sensor.Name,FontSize=13,VerticalAlignment=VerticalAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=sensor.Name };
            title.SetResourceReference(TextBlock.ForegroundProperty,selected ? "TextMain" : "TextDim");
            row.Children.Add(title);
            ReadingsList.Children.Add(row);
        }
    }
}
