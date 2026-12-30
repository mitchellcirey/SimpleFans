using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SimpleFans;

internal static partial class TestRunner
{
    private static Temperature[] WidgetSample()=>[
        new("processor","Processor",Part.Processor,60),
        new("graphics","Graphics card",Part.Graphics,46)
    ];
    private static void SwitchWidget(MainWindow window,bool show)
    {
        window.WidgetSwitch.IsChecked=show;
        window.WidgetSwitch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    private static void WidgetPictures()
    {
        var strip=new WidgetStrip();
        var sample=WidgetSample();
        double Draw(string name,bool clear=true)
        {
            strip.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            var width=Math.Ceiling(strip.DesiredSize.Width);
            var bitmap=Picture(strip,width,1,name);
            var pixel=new byte[4];
            void Sample(int x,int y)=>bitmap.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
            Sample(5,15);
            Test(pixel[3]==(clear ? 0 : 255),"Background opacity for "+name);
            Sample(0,15);
            Test(pixel[3]>0,"Visible border for "+name);
            Test(width<=310 && strip.ActualHeight<=32,"Compact layout for "+name);
            return width;
        }
        void Preview(Brush background,string name,bool dark=true,bool hot=false)
        {
            var preview=new WidgetStrip();
            var readings=WidgetSample();
            if(hot) readings[0]=readings[0] with { Celsius=91 };
            preview.Update(readings,true,dark);
            var scene=new Border {Background=background,Padding=new Thickness(12),Child=preview};
            scene.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            Picture(scene,Math.Ceiling(scene.DesiredSize.Width),1,name);
            scene.Child=null;
        }
        strip.Update(sample,true,true);
        var normal=Draw("widget");
        Preview(Brushes.White,"widget-on-white");
        Preview(Brushes.Black,"widget-on-black");
        Preview(Brushes.SlateGray,"widget-on-gray");
        Test(strip.Summary=="Processor 140°F, Graphics 115°F" && !strip.Hot,"Normal widget shows both values");
        strip.Update([sample[0]],true,true);
        Test(Draw("widget-one")<normal && !strip.Summary.Contains("Graphics"),"A single reading shrinks the widget");
        strip.Update([sample[0] with { Celsius=91 },sample[1]],true,true);
        Draw("widget-hot");
        Preview(Brushes.White,"widget-hot-on-white",hot:true);
        Test(strip.Hot && strip.Summary.Contains("Hot 196°F"),"Overheating is labeled as well as colored");
        strip.Update([sample[0] with { Celsius=76 },sample[1] with { Celsius=78 }],false,false,true);
        Draw("widget-light",false);
        Test(!strip.Hot && strip.Summary.Contains("Warm 76°C") && strip.Background is SolidColorBrush b &&
            b.Color==Colors.White,"The widget follows the light theme and Celsius");
        Preview(Brushes.Black,"widget-light-on-black",dark:false);
        strip.Update(sample,true,true,true);
        Draw("widget-filled",false);
        strip.Update([],true,true,false,"Readings lost");
        Test(Draw("widget-lost")<normal && strip.Summary=="Readings lost","No old values after a disconnect");
        Test(TemperatureWidget.Anchor(0,0,1920,1040,220,31,1)==(1690,38) &&
            TemperatureWidget.Anchor(36,48,2560,1440,330,47,1.5)==(2215,105) &&
            TemperatureWidget.Anchor(-1600,-900,0,0,440,62,2)==(-460,-824),
            "The widget stays below the title buttons at different screen scales and offsets");
        Test(TemperatureWidget.VisibilityAt(false,false)==1 &&
            TemperatureWidget.VisibilityAt(true,false)<TemperatureWidget.VisibilityAt(true,true) &&
            TemperatureWidget.VisibilityAt(true,true)<1,"The widget dims near the pointer while keeping a hot warning legible");
    }
}
