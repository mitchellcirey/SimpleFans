using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SimpleFans;
internal static partial class TestRunner
{
    private static int _total;
    private static void Test(bool ok,string name)
    {
        _total++;
        if(!ok) throw new Exception("FAILED: "+name);
        Console.WriteLine("PASS "+name);
    }
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--watch")
        {
            // Never send a test speed to the computer's real fans.
            if(args.Length==2 && int.TryParse(args[1],out var pid))
                return Worker.Run(pid,new FakeSet { Temperatures=WidgetSample() });
            return 1;
        }
        try
        {
            if(args is ["--connect",var nonce] && Guid.TryParseExact(nonce,"N",out var id))
                return DesktopLaunchCheck(id);
            if(args.Contains("traytest")) return TrayCheck();
            if(args.Contains("inventory")) WindowsInventoryCheck();
            else if(args.Contains("ai")) AiConnectionTests().GetAwaiter().GetResult();
            else if(args.Contains("codex-setup")) CodexSetupTests().GetAwaiter().GetResult();
            else if(args.Contains("codex")) CodexTests().GetAwaiter().GetResult();
            else if(args.Contains("updates")) UpdateTests().GetAwaiter().GetResult();
            else if(args.Contains("live-release")) LiveRelease().GetAwaiter().GetResult();
            else if(args.Contains("link")) LinkCheck();
            else if(args.Contains("guard")) GuardCheck();
            else
            {
                Logic();
                DiscoveryTests();
                MoreConnections();
                Automatic();
                WidgetReadingTests();
                Pictures();
            }
            Console.WriteLine($"Passed {_total} checks");
            return 0;
        }
        catch(Exception ex) {Console.WriteLine(ex);return 1;}
    }
    private static int TrayCheck()
    {
        var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
        var window=new MainWindow(updates:false) {WindowStartupLocation=WindowStartupLocation.Manual,
            Left=-12000,Top=-12000,ShowActivated=false,ShowInTaskbar=false};
        app.MainWindow=window;
        int code=1;
        app.Startup+=async (_,_)=>{
            try
            {
                window.StartInTray();
                var sw=Stopwatch.StartNew();
                while(sw.ElapsedMilliseconds<9000 && window.Rows.Children.Count<2) await Task.Delay(100);
                Test(!window.IsVisible && window.Rows.Children.Count==2,
                    "Auto starts monitoring without showing the window");
                await Task.Delay(250);
                var widget=app.Windows.OfType<TemperatureWidget>().Single();
                CheckWidgetWindow(widget,window);
                Test(window.WidgetSwitch.IsChecked==true && widget.Strip.Summary.Contains("Processor") &&
                    widget.Strip.Summary.Contains("Graphics"),"Tray startup shows both live widget readings by default");
                window.Reveal();
                await Task.Delay(300);
                CheckTitleBar(window);
                var row=(FanRow)window.Rows.Children[0];
                Test(window.IsVisible && row.AutoOption.IsChecked==true && window.Connections.Children.Count==4,
                    "Tray opens the fan controls in Auto");
                row.Speed.Value=84;
                row.ManualOption.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Task.Delay(600);
                window.MinimizeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Task.Delay(150);
                Test(!window.IsVisible && widget.IsVisible,"Minimize leaves the temperature widget up");
                SwitchWidget(window,false);
                Test(!widget.IsVisible && !app.Windows.OfType<TemperatureWidget>().Any(),"The switch closes the widget");
                await Task.Delay(8700);
                Test(!app.Windows.OfType<TemperatureWidget>().Any(),"New readings respect a disabled widget");
                Test(!window.IsVisible && row.ManualOption.IsChecked==true && window.FanPanel.IsEnabled,
                    "Minimize keeps the worker alive past the safety timeout");
                window.Reveal();
                await Task.Delay(200);
                Test(window.IsVisible && window.WindowState==WindowState.Normal,"Reopen restores the window");
                SwitchWidget(window,true);
                widget=app.Windows.OfType<TemperatureWidget>().Single();
                window.Fahrenheit.IsChecked=true;
                window.Fahrenheit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Test(widget.Strip.Summary.Contains("140°F"),"Re-enabling the widget displays current values immediately");
                window.Celsius.IsChecked=true;
                window.Celsius.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Test(widget.Strip.Summary.Contains("60°C"),"Changing units also changes the widget");
                window.LightChoice.IsChecked=true;
                Test(window.WidgetBackgroundSwitch.IsChecked==false &&
                    widget.Strip.Background==Brushes.Transparent,"The widget has no background by default");
                window.WidgetBackgroundSwitch.IsChecked=true;
                window.WidgetBackgroundSwitch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Test(widget.Strip.Background is SolidColorBrush light && light.Color==Colors.White,
                    "Show background fills the widget with the current theme");
                window.DarkChoice.IsChecked=true;
                Test(widget.Strip.Background is SolidColorBrush dark && dark.Color.R<128,
                    "Changing the dashboard theme also updates the open widget");
                window.WidgetBackgroundSwitch.IsChecked=false;
                window.WidgetBackgroundSwitch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Test(widget.Strip.Background==Brushes.Transparent,"The same switch clears the widget background immediately");
                await CheckWidgetMove(window,widget);
                window.CloseButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Task.Delay(200);
                Test(!window.IsVisible && row.ManualOption.IsChecked==true && !app.Dispatcher.HasShutdownStarted,
                    "X hides, preserving the current speed");
                Test(widget.IsVisible && !widget.IsActive,"X leaves the widget up without taking focus");
                window.Reveal();
                row.AutoOption.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Task.Delay(450);
                Test(row.AutoOption.IsChecked==true && row.Speed.IsEnabled,"Still responds to Auto after restoring twice");
                SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle,0x218,4,0);
                Test(widget.Strip.Summary=="Checking…","Sleep clears the last live numbers");
                SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle,0x218,18,0);
                sw.Restart();
                await Task.Delay(250);
                while(sw.ElapsedMilliseconds<9000 && !widget.Strip.Summary.Contains("60°C")) await Task.Delay(100);
                Test(widget.Strip.Summary.Contains("60°C") && app.Windows.OfType<TemperatureWidget>().Single()==widget,
                    "Wake restores the readings in the same widget");
                window.CloseButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                code=0;
            }
            catch(Exception ex) {Console.WriteLine(ex);}
            finally { window.Quit(); }
        };
        app.Run();
        Test(app.Dispatcher.HasShutdownFinished || app.Windows.Count==0,"Tray Exit closes the application");
        Console.WriteLine($"Completed {_total} checks");
        return code;
    }
    private static void GuardCheck()
    {
        // Exercise the same child process and serialized inputs, with no live drivers.
        using var p=Process.Start(new ProcessStartInfo(Environment.ProcessPath!) {
            Arguments="--watch "+Environment.ProcessId,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true})!;
        Snapshot Next() => JsonSerializer.Deserialize<Snapshot>(p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(6)).GetAwaiter().GetResult()!)!;
        var initial=Next();
        Test(initial.Fans.Length==2 && initial.Fans.All(t=>!t.Target.HasValue),"Worker starts in Auto");
        p.StandardInput.WriteLine(JsonSerializer.Serialize(new Request("set",2,84,1))); p.StandardInput.Flush();
        var manual=Next();
        Test(manual.Fans[0].Target==84 && manual.Serial==1,"Manual command received by simulated controller");
        var clock=Stopwatch.StartNew();
        do {manual=Next();} while(manual.Fans[0].Target!=null && clock.ElapsedMilliseconds<11000);
        Test(manual.Fans[0].Target==null && clock.ElapsedMilliseconds is >5000 and <11000,
             "Worker releases the fan if the window hangs");
        p.StandardInput.WriteLine(JsonSerializer.Serialize(new Request("ping",0,0,2))); p.StandardInput.Flush();
        p.StandardInput.WriteLine(JsonSerializer.Serialize(new Request("set",2,80,3))); p.StandardInput.Flush();
        var again=Next();
        Test(again.Fans[0].Target==80,"Control resumes on a fresh action");
        p.StandardInput.Close();
        Test(p.WaitForExit(4500) && p.ExitCode==0,"Disconnected window releases manual speeds before exit");
    }
    private static void LinkCheck()
    {
        using var link=new WorkerLink();
        int frames=0;
        using var done=new ManualResetEventSlim();
        link.Changed+=s=>{
            Console.WriteLine(JsonSerializer.Serialize(s));
            if(Interlocked.Increment(ref frames)==3) done.Set();
        };
        link.Lost+=c=> {Console.WriteLine("Lost "+c); done.Set();};
        Test(link.Start(),"Monitor launched");
        for(int n=0;n<12 && !done.Wait(1000);n++) link.Send("ping");
        Test(frames>=3,"Received three frames");
        Test(link.Stop()==0,"Closed monitor normally");
    }
    private sealed class Fake(int id) : IOutput
    {
        public int Id=>id;
        public bool Graphics=>id==100;
        public bool AllowFullSpeedCheck=>!Graphics;
        public string Name=>Graphics ? "Graphics fans" : id==2 ? "PC fans" : $"Fan {id}";
        public bool Confirmed {get;set;}=true;
        public int Min=>Graphics?30:45;
        public int Max=>100;
        public bool Supported {get;set;}=true;
        public bool Owned {get;private set;}
        public Reading Now {get;set;}=id==100 ? new(0,0,47,52) : new(1930,84,61);
        public int Writes, Resets, Failures;
        public int? Applied;
        public bool SetFails;
        public void Set(int value)
        {
            Owned=true;Writes++;Applied=value;
            if(SetFails) throw new IOException();
        }
        public void Auto()
        {
            Resets++;
            if(Failures-->0) throw new IOException();
            Owned=false;Applied=null;
        }
    }
    private sealed class FakeSet : IHardwareSet
    {
        public Temperature[] Temperatures {get;init;}=[];
        public Fake Pc=new(2),Gpu=new(100);
        public Fake[] Others=[..new[]{1,3,4,5}.Select(i=>new Fake(i){Confirmed=false,Now=new(0,50,60)})];
        public IReadOnlyList<IOutput> Outputs=>[Pc,Gpu,..Others];
        public bool OtherApp {get;set;}
        public bool RefreshFails;
        public void Refresh(){if(RefreshFails) throw new IOException();}
        public void Dispose() {}
    }
    private static void MoreConnections()
    {
        var set=new FakeSet();
        using var loop=new ControlLoop(set);
        var f=loop.Tick(null,1);
        Test(f.Plugs is { Length:4 } && f.Plugs.All(x=>!x.Full && x.Ready) && f.Fans.Length==2,
            "Four unused connections do not increase the detected fan count");
        loop.Tick(new("set",1,60),1000);
        loop.Tick(new("set",3,100),1100);
        loop.Tick(new("full",5,60),1200);
        loop.Tick(new("full",2,100),1300);
        Test(set.Outputs.Cast<Fake>().All(d=>d.Writes==0),"No slider or invalid command sets an unmeasured output");
        var plug=set.Others[1];
        f=loop.Tick(new("full",3,100),1400);
        Test(f.Controlling && f.Plugs!.Single(p=>p.Full).Id==3 && plug.Applied==100 &&
            set.Outputs.Count(x=>x.Owned)==1,"Full speed on one requested connection only");
        f=loop.Tick(null,4500);
        Test(!plug.Owned && !f.Controlling && f.Plugs![1].Note!=null,"No full-speed response restores original setting");
        loop.Tick(new("full",3,100),5000);
        plug.Now=new(0,100,60);
        f=loop.Tick(null,10500);
        Test(f.Plugs![1].Full && plug.Owned,"Full speed needs no invented RPM");
        loop.Tick(new("auto",3),11000);
        Test(!plug.Owned,"Other connections go back to Auto");
        loop.Tick(new("full",3,100),11500);
        plug.Now=new(0,100,null);
        f=loop.Tick(null,12000);
        Test(!f.Controlling && !f.Plugs![1].Ready,"A missing temperature releases full speed");
        plug.Now=new(0,50,60);
        loop.Tick(new("full",3,100),12500);
        set.OtherApp=true;
        Test(!loop.Tick(null,13000).Controlling,"Other software releases all connections");
        set.OtherApp=false;
        loop.Tick(new("full",3,100),13500);
        plug.Confirmed=true;
        plug.Now=new(1300,100,60);
        f=loop.Tick(null,14000);
        Test(f.Fans.Length==3 && f.Plugs!.Length==3 && f.Fans[2].Target==100,"New speed reading moves fan to main controls");
        loop.Tick(new("reset"),15000);
        Test(!loop.NeedsRestore,"Reset includes a newly detected fan");
    }
    private static void Automatic()
    {
        var set=new FakeSet();
        using var loop=new ControlLoop(set);
        var p=set.Pc;
        var g=set.Gpu;
        p.Now=new(1780,78,81);
        loop.Tick(null,1000);
        loop.Tick(null,2000);
        Test(!loop.NeedsRestore,"Short warm spike stays on the built-in controls");
        var f=loop.Tick(null,3000);
        Test(f.Controlling && f.Fans[0].Target==null && f.Fans[0].Extra && p.Applied==100 &&
              !g.Owned && set.Others.All(x=>x.Writes==0),"Sustained heat boosts the correct group without leaving Auto");
        p.Now=new(2100,100,70);
        loop.Tick(null,4000);
        loop.Tick(null,15500);
        Test(p.Owned && p.Writes==1,"Avoids cycling fans as temperatures fall");
        f=loop.Tick(null,16000);
        Test(!p.Owned && !f.Controlling && p.Resets==1,"Built-in Auto resumes after cooling");
        g.Now=new(2400,70,76,101);
        f=loop.Tick(null,18000);
        Test(g.Applied==100 && !p.Owned && f.Fans[1].Extra,"Red graphics hot spot gets immediate extra cooling");
        loop.Tick(new("reset"),19000);
        loop.Tick(null,20000,false);
        loop.Tick(new("full",1,100),24000,false);
        Test(!loop.NeedsRestore,"No writes while sleeping or the window is unavailable");
        loop.Tick(new("ping"),25000);
        Test(g.Owned,"Hot graphics card can cool again after wake");
        g.Now=g.Now with {HotSpot=null};
        loop.Tick(null,26000);
        Test(!g.Owned,"Missing hot spot ends an Auto boost");
        g.Now=new(0,0,52,55);
        p.Now=new(2200,100,87);
        loop.Tick(null,28000);
        Test(!p.Owned,"No extra writes when the computer already runs at full speed");
        p.Now=new(1900,84,87);
        p.SetFails=true;
        loop.Tick(null,30000);
        loop.Tick(null,35000);
        Test(p.Writes==2 && !p.Owned,"Failed boost restores Auto and avoids repeated writes");
        p.SetFails=false;
        loop.Tick(null,62000);
        f=loop.Tick(new("set",2,58),63000);
        Test(p.Owned && p.Applied==100 && f.Fans[0].Target==58,"Hot manual transition never slows cooling");
    }
    private static void Logic()
    {
        foreach(Part part in Enum.GetValues<Part>())
        {
            var sample=new Temperature("X","X",part,null);
            var (warm,hot)=sample.Limits;
            Test(sample.Level==Heat.Missing && (sample with{Celsius=float.NaN}).Level==Heat.Missing &&
                (sample with{Celsius=0}).Level==Heat.Missing &&
                (sample with{Celsius=warm-1}).Level==Heat.Normal &&
                (sample with{Celsius=warm}).Level==Heat.Warm &&
                (sample with{Celsius=hot-.1f}).Level==Heat.Warm &&
                (sample with{Celsius=hot}).Level==Heat.Hot,part+" warning boundaries");
        }
        var list=new TemperatureList();
        var collect=new List<Temperature>();
        TemperatureList.Add(collect,"chip","Test",Part.Memory,float.NaN);
        TemperatureList.Add(collect,"missing","Test",Part.Memory,null);
        TemperatureList.Add(collect,"disk","Drive",Part.Drive,42);
        var values=list.Finish(collect.ToArray());
        Test(values.Length==1 && values[0].Value(false)=="42°C" && values[0].Value(true)=="108°F","No invalid RAM entries and correct unit conversion");
        Test(list.Finish([]).Single().Level==Heat.Missing,"Missing values cannot stay green");
        var set=new FakeSet(); var p=set.Pc; var g=set.Gpu;
        var loop=new ControlLoop(set);
        var frame=loop.Tick(null,0);
        Test(frame.Fans.Length==2 && frame.Fans.All(f=>f.Ready && !f.Target.HasValue),"Detection, including an idle graphics card");
        loop.Tick(new("auto",2),300);
        loop.Tick(new("set",42,75),400);
        loop.Tick(new("set",2,0),600);
        loop.Tick(new("set",2,44),700);
        loop.Tick(new("set",100,101),800);
        Test(p.Writes+g.Writes+p.Resets+g.Resets==0,"Startup, Auto and invalid commands never write");
        frame=loop.Tick(new("set",2,58),1000);
        Test(p.Owned && p.Applied==58 && !g.Owned && frame.Fans[0].Target==58,"Independent PC speed");
        p.Now=new(1300,58,62);
        loop.Tick(new("set",2,58),2000);
        Test(p.Writes==1,"No duplicate writes");
        p.Now=p.Now with {Degrees=81};
        frame=loop.Tick(null,3000);
        Test(p.Applied==100 && frame.Fans[0].Extra,"Hot PC raises speed");
        p.Now=new(2300,100,57);
        loop.Tick(null,5000);
        Test(p.Applied==100,"Holds higher speed while cooling");
        loop.Tick(null,13500);
        Test(p.Applied==58,"Resumes requested speed");
        loop.Tick(new("set",100,35),13700);
        Test(g.Applied==35 && p.Applied==58,"Both manual at once");
        g.Now=new(1550,42,67,104);
        loop.Tick(null,14000);
        Test(g.Applied==100,"High graphics hotspot overrides slow request");
        loop.Tick(new("auto",100),14100);
        Test(!g.Owned && p.Owned,"Individual return to Auto");
        p.Now=p.Now with {Degrees=null};
        loop.Tick(null,15000);
        Test(!p.Owned,"Missing temperature releases control");
        p.Now=new(1510,60,62);
        loop.Tick(new("set",2,70),16000);
        p.Now=p.Now with {Rpm=0};
        loop.Tick(null,17000);
        Test(!p.Owned,"Stopped PC fan gets Auto immediately");
        g.Now=new(0,0,45,51);
        loop.Tick(new("set",100,75),17300);
        loop.Tick(null,18700);
        Test(g.Owned,"Delayed graphics spin-up allowed");
        loop.Tick(null,25500);
        Test(!g.Owned,"Graphics stall releases control");
        p.Now=new(1200,52,60);
        loop.Tick(new("set",2,95),26000);
        loop.Tick(null,29200);
        loop.Tick(null,32400);
        Test(!p.Owned,"Ignored hardware writes roll back");
        p.SetFails=true;
        frame=loop.Tick(new("set",2,55),32500);
        Test(!p.Owned && frame.Fans[0].Note!=null,"Partial failure rolls back with message");
        p.SetFails=false;
        loop.Tick(new("set",2,76),32600);
        p.Failures=1;
        frame=loop.Tick(new("auto",2),32700);
        Test(!p.Owned && frame.Fans[0].Target==null,"Retries a busy Auto restore");
        loop.Tick(new("set",2,72),32800);
        set.OtherApp=true;
        frame=loop.Tick(new("set",100,76),32900);
        Test(!p.Owned && !g.Owned && frame.Fans.All(f=>!f.Ready),"Another controller disables writes");
        set.OtherApp=false;
        frame=loop.Tick(null,33000);
        Test(frame.Fans.All(f=>f.Ready),"Ready again after conflict clears");
        loop.Tick(new("set",2,60),33100);
        set.RefreshFails=true;
        try {loop.Tick(null,33200);} catch(IOException) {}
        Test(!p.Owned,"Sensor read failure restores Auto");
        set.RefreshFails=false;
        loop.Tick(new("set",2,65),33300); loop.Tick(new("set",100,55),33400);
        loop.Tick(new("reset"),33500);
        Test(!loop.NeedsRestore,"Sleep resets both");
        loop.Tick(new("set",2,60),33600); loop.Tick(new("set",100,70),33700);
        p.Failures=2;
        loop.Dispose();
        Test(!loop.NeedsRestore && !p.Owned && !g.Owned,"Exit restores both with bounded retries");
    }
    private static RenderTargetBitmap Picture(FrameworkElement content,double width,double scale,string name)
    {
        content.Measure(new Size(width, double.PositiveInfinity));
        content.Arrange(new Rect(0,0,width,content.DesiredSize.Height));
        content.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth*scale),(int)Math.Ceiling(content.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bmp.Render(content);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        var pictures=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"screenshots"));
        using var file=File.Create(Path.Combine(pictures.FullName,name+".png"));
        png.Save(file);
        return bmp;
    }
    private static void Pictures()
    {
        var app=new Application();
        WidgetPictures();
        var w=new MainWindow(true);
        var content=w.Body;
        w.Content=null;
        Picture(content,716,1,"waiting");
        var set=new FakeSet();
        using var loop=new ControlLoop(set);
        Snapshot frame=loop.Tick(null,0);
        w.Present(frame);
        Picture(content,716,1,"auto");
        Picture(content,716,1.5,"zoom");
        Temperature[] temps=[
            new("processor","Processor",Part.Processor,69.5f),new("cores","Processor cores",Part.Cores,63.3f),
            new("graphics","Graphics card",Part.Graphics,47),new("hotspot","Graphics hot spot",Part.HotSpot,47),
            new("socket","Processor base",Part.Socket,42.5f),new("board","Main board",Part.Board,35),
            new("disk","Storage drive",Part.Drive,43)];
        w.Present(frame with {Temperatures=temps});
        Picture(content,716,1,"temperatures");
        var version=typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
        Test(w.VersionLabel.Text=="Version "+version && version==ReleaseClient.Current.ToString() &&
            w.VersionLabel.ActualWidth>0 && w.VersionLabel.ActualHeight>0,
            "Footer version matches the running app and update checker");
        Dashboard(w,content,frame with {Temperatures=temps});
        Test(w.OtherPanel.Visibility==Visibility.Collapsed && w.OtherNav.Visibility==Visibility.Visible &&
            w.Connections.Children.Count==4,"Other connections stay off the main screen");
        w.OtherNav.IsChecked=true;
        Picture(content,716,1,"expanded");
        w.HomeNav.IsChecked=true;
        Test(w.TemperatureRows.Children.Count==7,"All seven temperature labels");
        w.Celsius.IsChecked=true;
        w.Celsius.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Picture(content,716,1,"celsius");
        temps[0]=temps[0] with{Celsius=79.25f};temps[2]=temps[2] with{Celsius=76};
        temps[3]=temps[3] with{Celsius=102};
        w.Present(frame with{Temperatures=temps});
        Picture(content,716,1,"warning");
        Picture(content,716,1.5,"large");
        w.Fahrenheit.IsChecked=true;
        w.Fahrenheit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Picture(content,716,1,"warning-f");
        Test(w.TemperatureRows.Children.Count==7 && temps[3].Level==Heat.Hot && !set.Pc.Owned && !set.Gpu.Owned,"Changing units preserves warning states and fan speeds");
        var p=(FanRow)w.Rows.Children[0]; var g=(FanRow)w.Rows.Children[1];
        Test(p.AutoOption.IsChecked==true && g.AutoOption.IsChecked==true && p.Percent.Text=="84%" && g.Percent.Text=="0%","Auto speeds are real readings");
        int serial=0; Request? submitted=null;
        p.SendRequest=g.SendRequest=(kind,id,speed)=>{submitted=new(kind,id,speed,++serial);return serial;};
        g.ManualOption.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Test(submitted?.Speed==30 && submitted.Id==100,"Manual on idle card uses minimum");
        w.Present(loop.Tick(submitted,500));
        Test(p.AutoOption.IsChecked==true && g.ManualOption.IsChecked==true,"Modes stay independent");
        Picture(content,716,1,"manual");
        g.Speed.Value=73;
        var dispatcher=new DispatcherFrame();
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(370)};
        timer.Tick+=(_,_)=>{timer.Stop();dispatcher.Continue=false;};timer.Start();
        Dispatcher.PushFrame(dispatcher);
        Test(submitted?.Speed==73 && submitted.Kind=="set","Slider submits a new speed");
        w.Present(loop.Tick(submitted,1000));
        g.AutoOption.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Test(submitted?.Kind=="auto" && submitted.Id==100,"Auto button submits only its own fan");
        w.Present(loop.Tick(submitted,1500));
        set.Pc.Now=new(2100,89,84);
        w.Present(loop.Tick(new("set",2,60,++serial),2000));
        Picture(content,716,1,"hot");
        Test(p.Note.Text.Contains("100%"),"Extra cooling visible");
        set.OtherApp=true;
        w.Present(loop.Tick(null,2500));
        Picture(content,716,1,"conflict");
        Test(!p.Speed.IsEnabled && !g.Speed.IsEnabled,"Controls disabled in conflict");
        set.OtherApp=false;
        w.Present(new([frame.Fans[1]],"Couldn’t find the PC fan.",++serial));
        Picture(content,716,1,"partial");
        w.Present(new([],"Couldn’t read the fans.",++serial));
        Picture(content,716,1,"none");
        Test(w.Retry.Visibility==Visibility.Visible && w.Rows.Children.Count==0,"No dummy controls if sensors unavailable");
        app.Shutdown();
    }
}
