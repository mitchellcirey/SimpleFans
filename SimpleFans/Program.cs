using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace SimpleFans;

internal static class Program
{
    private const string BringForward=@"Local\SimpleFans.Show.09DD6EED";
    private const string Single=@"Local\SimpleFans.Window.09DD6EED";
    [DllImport("kernel32.dll")] private static extern bool SetDefaultDllDirectories(uint flags);
    public static bool Ending;
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            SetDefaultDllDirectories(0x800); // System32 only for native dependencies
            if(args.Length==2 && args[0]=="--watch" && int.TryParse(args[1],out int parent))
                return Worker.Run(parent);
            bool tray=args is ["--tray"];
            if(args.Length!=0 && !tray) return 1;
            // A double-click anywhere, including the original download, reopens
            // the running window even when its only visible surface is the tray.
            using var single=new Mutex(true,Single,out bool first);
            if(!first)
            {
                if(!tray) Activate();
                return 0;
            }
            using var reopen=new EventWaitHandle(false,EventResetMode.AutoReset,BringForward);
            var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
            app.SessionEnding+=(_,_)=>Ending=true;
            var window=new MainWindow();
            app.MainWindow=window;
            var registration=ThreadPool.RegisterWaitForSingleObject(reopen,(_,_)=>{
                if(!app.Dispatcher.HasShutdownStarted)
                    app.Dispatcher.BeginInvoke(window.Reveal);
            },null,Timeout.Infinite,false);
            try
            {
                if(!tray) return app.Run(window);
                app.Startup+=(_,_)=>window.StartInTray();
                return app.Run();
            }
            finally { registration.Unregister(null); }
        }
        catch
        {
            if(args.Length==0)
                MessageBox.Show("Simple Fans couldn’t start. Please reopen it.","Simple Fans",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
    private static void Activate()
    {
        for(int i=0;i<20;i++)
        {
            if(EventWaitHandle.TryOpenExisting(BringForward,out var request))
            {
                using(request) request.Set();
                return;
            }
            Thread.Sleep(50);
        }
    }
}
