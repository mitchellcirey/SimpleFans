using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;

namespace SimpleFans;

internal static partial class TestRunner
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    private static extern nint SendMessage(nint hwnd,uint message,nint wParam,nint lParam);
    private static void CheckTitleBar(MainWindow window)
    {
        var handle=new WindowInteropHelper(window).Handle;
        nint Hit(FrameworkElement element)
        {
            var at=element.PointToScreen(new Point(element.ActualWidth/2,element.ActualHeight/2));
            return SendMessage(handle,0x84,0,((int)at.Y<<16)|((int)at.X&0xFFFF));
        }
        Test(Hit(window.GoldLogo)==2 && Hit(window.CloseButton)==1 && Hit(window.MinimizeButton)==1,
            "The logo can drag the window and both caption buttons receive clicks");
    }
    private static void Dashboard(MainWindow w,FrameworkElement content,Snapshot frame)
    {
        static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i);
                if(child is T control) yield return control;
                foreach(var nested in Children<T>(child)) yield return nested;
            }
        }
        bool Page(RadioButton selected,FrameworkElement visible) =>
            selected.IsChecked==true && new FrameworkElement[]{w.HomePage,w.SettingsPage,w.OtherPanel}
                .All(p=>p.Visibility==(p==visible ? Visibility.Visible : Visibility.Collapsed));
        Color Canvas()=>w.Body.Background is SolidColorBrush brush ? brush.Color :
            throw new InvalidOperationException("Dashboard background missing.");
        bool Readings(Temperature[] temperatures) =>
            Children<TextBlock>(w.TemperatureRows).Select(t=>t.Text).Where(t=>t.Contains('°')).Order()
                .SequenceEqual(temperatures.Select(t=>t.Value(w.Fahrenheit.IsChecked==true)).Order());
        if(frame.Temperatures is not {Length:7} initial) throw new ArgumentException("Expected seven readings.");
        var fans=Children<FanRow>(w.Rows).ToArray();
        var handlers=fans.Select(f=>f.SendRequest).ToArray();
        var speeds=fans.Select(f=>f.Percent.Text).ToArray();
        var dark=Canvas();
        int commands=0;
        foreach(var fan in fans) fan.SendRequest=(_,_,_)=>++commands;
        try
        {
            Test(Page(w.HomeNav,w.HomePage) && w.DarkChoice.IsChecked==true && dark.R<128 &&
                w.VersionLabel.Text.Contains(ReleaseClient.Current.ToString()) && Readings(initial),
                "Dark Home shows the running version and all live readings");
            w.SettingsNav.IsChecked=true;
            Picture(content,716,1,"settings");
            Test(Page(w.SettingsNav,w.SettingsPage),"Settings opens without overlapping Home");
            WidgetPageTests(w,content);
            w.SettingsNav.IsChecked=true;
            w.LightChoice.IsChecked=true;
            Picture(content,716,1,"settings-light");
            Test(Canvas().R>dark.R && w.DarkChoice.IsChecked==false,"Light mode changes the dashboard background");

            // A new reading while Settings is open must reach Home without switching pages.
            var changed=initial.ToArray();
            changed[0]=initial[0] with {Celsius=initial[0].Celsius-5};
            w.Present(frame with {Temperatures=changed});
            Test(Page(w.SettingsNav,w.SettingsPage),"Live updates leave Settings open");
            var hot=changed.ToArray();
            hot[0]=hot[0] with {Celsius=90};
            w.Present(frame with {Temperatures=hot});
            Picture(content,716,1,"settings-hot");
            Test(w.HealthText.Text=="Hot" && w.HealthPart.Text.Contains(hot[0].Name) &&
                w.HealthPart.Text.Contains(hot[0].Value(w.Fahrenheit.IsChecked==true)),
                "A temperature warning remains visible away from Home");
            w.Present(frame with {Temperatures=changed});
            w.HomeNav.IsChecked=true;
            Picture(content,716,1,"light");
            Test(Page(w.HomeNav,w.HomePage) && Readings(changed) && w.LightChoice.IsChecked==true,
                "Light Home shows the latest temperatures");
            w.SettingsNav.IsChecked=true;
            w.DarkChoice.IsChecked=true;
            w.OtherNav.IsChecked=true;
            w.Present(frame);
            Picture(content,716,1,"other");
            var choices=Children<RadioButton>(w.Connections).Where(b=>b.IsChecked==true).ToArray();
            Test(Page(w.OtherNav,w.OtherPanel) && w.Connections.Children.Count==4 &&
                choices.Length==4 && choices.All(b=>Equals(b.Content,"Auto")),
                "Other connections opens with all four plugs on Auto");
            w.HomeNav.IsChecked=true;
            Picture(content,640,1,"compact");
            Test(fans.Length==2 && fans.All(f=>f.ActualWidth>150 && f.AutoOption.IsChecked==true) &&
                fans.Select(f=>f.Percent.Text).SequenceEqual(speeds) && commands==0,
                "Navigation and theme changes preserve Auto and issue no fan commands");
            Picture(content,716,1,"home");
            Test(Page(w.HomeNav,w.HomePage) && w.DarkChoice.IsChecked==true && Canvas()==dark && Readings(initial),
                "Dark Home and all original readings restored");
            Test(w.Scroll.ScrollableHeight==0,"All seven readings fit on Home");
            double height=w.Body.Height;
            w.Body.Height=390;
            Picture(content,716,1,"short");
            w.Scroll.ScrollToEnd();
            Picture(content,716,1,"scrolled");
            Test(w.Scroll.VerticalOffset>0 && w.VersionLabel.ActualWidth>0 &&
                w.HealthText.Text=="Live","Small screens can scroll and keep the status and footer");
            w.Body.Height=height;
            w.Scroll.ScrollToTop();
            Picture(content,716,1,"restored");
        }
        finally
        {
            for(int i=0;i<fans.Length;i++) fans[i].SendRequest=handlers[i];
        }
    }
}
