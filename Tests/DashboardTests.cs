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
            selected.IsChecked==true && new FrameworkElement[]{w.HomePage,w.SettingsPage,w.AiPage,w.HardwarePage,w.OtherPanel,w.Editor,w.NotesPage}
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
            var desktop=frame with { Devices=[
                new("Processor","AMD Ryzen 7 7800X3D 8-Core Processor"),
                new("Graphics 1","NVIDIA GeForce RTX 4070 Ti SUPER"),
                new("Graphics 2","AMD Radeon Graphics"),
                new("Motherboard","B650 GAMING X AX"),
                new("Memory","32 GB"),
                new("Drive","Samsung SSD 990 PRO 2TB")
            ] };
            w.Present(desktop);
            w.HardwareNav.IsChecked=true;
            Picture(content,716,1,"hardware");
            Test(Page(w.HardwareNav,w.HardwarePage) && w.DetectedDevices.Items.Count==6 && w.ScanAgain.IsEnabled &&
                w.FanSummary.Text.Contains("2 adjustable") && w.DeviceStatus.Visibility==Visibility.Collapsed,
                "Hardware lists available controls and models and offers a new scan on Auto");
            w.Present(desktop with {NeedsHelper=true,Devices=[..desktop.Devices!,
                new("Drive 2","Western Digital PC SN740 SDDPNQD-1T00-1001 NVMe SSD 1 TB")]});
            Picture(content,520,1,"hardware-small");
            Picture(content,420,1,"hardware-narrow");
            Test(Children<TextBlock>(w.DetectedDevices).Single(t=>t.Text=="Motherboard").ActualHeight<23,
                "On narrow screens the model wraps underneath its label without splitting the label");
            Test(w.HelperHint.Visibility==Visibility.Visible && w.DetectedDevices.Items.Count==7,
                "A missing motherboard helper gets installation guidance on Hardware");
            w.Present(desktop with {Controlling=true});
            Test(w.HelperHint.Visibility==Visibility.Collapsed,"The driver tip disappears after detection");
            Test(!w.ScanAgain.IsEnabled && w.ScanHint.Text.Contains("Auto"),"Scanning waits for a return to Auto");
            w.Present(desktop with {Temperatures=[initial[0] with {Celsius=90}]});
            Test(!w.ScanAgain.IsEnabled && w.ScanHint.Text.Contains("temperatures") && w.HealthText.Text=="Hot",
                "Scanning cannot interrupt cooling at high temperature");
            var readOnly=desktop with {Fans=frame.Fans.Select(f=>f with
                {Ready=false,ViewOnly=true,Note="View only",Rpm=1230,Actual=null}).ToArray()};
            w.Present(readOnly);
            Test(w.ScanAgain.IsEnabled && w.FanSummary.Text.Contains("2 view only"),"View-only fans can be rescanned");
            w.HomeNav.IsChecked=true;
            Picture(content,716,1,"locked");
            Test(fans.All(f=>f.ModeBlock.Visibility==Visibility.Collapsed && f.ViewOnlyLabel.Visibility==Visibility.Visible &&
                f.Percent.Text.EndsWith("RPM") && f.Speed.Visibility==Visibility.Collapsed) && w.HealthText.Text=="View only" &&
                w.Alert.Visibility==Visibility.Collapsed,"Locked fans show RPM without controls or a false alarm");
            w.Present(frame);
            Test(fans.All(f=>f.ModeBlock.Visibility==Visibility.Visible && f.Speed.IsEnabled),
                "Controls can appear when scanning finds a supported driver");
            var notes=PatchNotes.Load();
            Test(notes[0].Version==ReleaseClient.Current && notes.Length>=6 &&
                notes.Select(n=>n.Version).Distinct().Count()==notes.Length &&
                notes.All(n=>n.Sections.All(s=>s.Title is "UI & HUD" or "Systems" or "Bug Fixes")),
                "Every published version has offline notes with user-facing headings");
            w.NotesNav.IsChecked=true;
            Picture(content,716,1,"patch-notes");
            var versions=w.NoteVersions.Children.Cast<RadioButton>().ToArray();
            Test(Page(w.NotesNav,w.NotesPage) && versions.Length==notes.Length &&
                versions[0].IsChecked==true && w.NotesError.Visibility==Visibility.Collapsed &&
                w.Scroll.ScrollableHeight==0,"Current notes open first and fit in the window");
            for(int i=0;i<versions.Length;i++)
            {
                versions[i].IsChecked=true;
                content.UpdateLayout();
                var visible=Children<TextBlock>(w.NoteSections).Select(t=>t.Text);
                var expected=notes[i].Sections.SelectMany(s=>s.Changes.Prepend(s.Title));
                Test(versions.Count(v=>v.IsChecked==true)==1 && Equals(versions[i].Content,notes[i].Version.ToString()) &&
                    visible.SequenceEqual(expected),"Patch notes display the full entry for "+notes[i].Version);
            }
            w.SettingsNav.IsChecked=true;
            Picture(content,716,1,"settings");
            Test(Page(w.SettingsNav,w.SettingsPage),"Settings opens without overlapping Home");
            Test(w.ManageApps.IsEnabled && w.ManageApps.ActualHeight>=26 &&
                w.SharingSummary.Text=="Temperatures only" && Equals(w.AiNav.Content,"SF MCP"),
                "Settings links directly to SF MCP");
            w.ManageApps.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Picture(content,716,1,"sf-mcp");
            var switches=Children<CheckBox>(w.AppRows).ToArray();
            Test(Page(w.AiNav,w.AiPage) && switches.Length==6 && switches.All(s=>s.IsChecked==false) &&
                switches.Select(s=>(AiApp)s.Tag).SequenceEqual(Enum.GetValues<AiApp>()) && w.Scroll.ScrollableHeight==0,
                "All six connections fit and start off on a new installation");
            long now=Environment.TickCount64;
            w.Present(frame,now);
            Test(w.CopyTemps.IsEnabled && w.CopyText(now) is string copy && copy.Contains("Processor") &&
                copy.Contains("°F") && copy.Contains("°C") && !copy.Contains("RPM") && !copy.Contains("NVIDIA") &&
                w.CopyText(now+3501)==null && w.CopyText(now-1)==null,
                "Copy works with sharing off, includes only temperatures and refuses stale or future data");
            w.Present(frame with {Temperatures=[]});
            Test(!w.CopyTemps.IsEnabled && w.CopyText(Environment.TickCount64)==null,"Missing data disables copying");
            w.Present(frame);
            w.ShowSharingState([AiApp.Codex,AiApp.ClaudeDesktop,AiApp.Antigravity]);
            Picture(content,716,1,"ai-active");
            Test(switches.Count(s=>s.IsChecked==true)==3 && w.SharingSummary.Text=="Sharing with 3 apps",
                "Independent app sharing status is visible in Settings");
            w.ShowSharingState([AiApp.Codex],connecting:true);
            Test(switches[0].IsEnabled && switches.Skip(1).All(s=>!s.IsEnabled),
                "During setup an active connection can still be switched off");
            w.ShowSharingState([],connecting:true);
            Test(switches.All(s=>!s.IsEnabled),"Turning it off cannot start a second setup at the same time");
            w.ShowSharingState([AiApp.Codex]);
            Test(switches.All(s=>s.IsEnabled),"Connections are available again after setup");
            w.Notice(AiApp.GrokBuild,MainWindow.SetupMessage(CodexSetupResult.ProfileMissing),true);
            Picture(content,440,1,"ai-small");
            Test(switches[0].IsChecked==true && switches.Skip(1).All(s=>s.IsChecked==false) &&
                switches.All(s=>s.ActualWidth>=40) && w.SharingSummary.Text=="Sharing with Codex",
                "A missing app leaves Codex available and keeps every switch accessible");
            w.LightChoice.IsChecked=true;
            Picture(content,640,1,"ai-light");
            w.Notice(AiApp.GrokBuild);
            w.DarkChoice.IsChecked=true;
            w.SettingsNav.IsChecked=true;
            Picture(content,640,1,"settings-connected");
            w.ShowSharingState([]);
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
            w.NotesNav.IsChecked=true;
            Picture(content,640,1,"patch-notes-light");
            Test(Page(w.NotesNav,w.NotesPage) && versions[0].IsChecked==true && w.HealthText.Text=="Hot",
                "Patch notes reopen on the installed version without hiding a heat warning");
            double fullHeight=w.Body.Height;
            w.Body.Height=320;
            Picture(content,520,1,"patch-notes-small");
            w.NavScroll.ScrollToEnd();
            Picture(content,520,1,"patch-notes-scrolled");
            Test(w.NotesNav.ActualWidth>=120,"Patch notes label fits beside the small-screen scrollbar");
            Test(w.NavScroll.ScrollableHeight>0 && w.NavScroll.VerticalOffset>0 &&
                w.HealthPart.ActualHeight>0 && w.HealthPart.TranslatePoint(new Point(),content).Y+
                w.HealthPart.ActualHeight<=w.Body.Height-32,"Short screens keep heat warnings separate from navigation");
            w.Body.Height=fullHeight;
            w.Present(frame with {Temperatures=changed});
            Test(Page(w.NotesNav,w.NotesPage) && w.HealthText.Text!="Hot","Heat warnings update while reading notes");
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
            w.Present(frame with {Fans=[],Plugs=[]});
            Picture(content,640,1,"fanless");
            Test(w.FanPanel.Visibility==Visibility.Collapsed && w.OtherNav.Visibility==Visibility.Collapsed &&
                w.HealthText.Text=="View only" && Readings(initial),"A fanless PC shows only supported readings");
            w.Present(frame);
            Picture(content,716,1,"restored");
        }
        finally
        {
            for(int i=0;i<fans.Length;i++) fans[i].SendRequest=handlers[i];
        }
    }
}
