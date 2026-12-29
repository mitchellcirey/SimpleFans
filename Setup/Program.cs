using System.Diagnostics;
using System.IO;
using System.Reflection;
using static SimpleFans.InstallFiles;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Windows;
using static SimpleFans.WindowsStartup;

namespace SimpleFans;

internal static class Install
{
    private static void Check(bool result,string info)
    {
        if(!result) throw new InvalidOperationException(info);
    }
    private static dynamic Register(string accountId)
    {
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
        service.Connect();
        dynamic root=service.GetFolder(@"\");
        dynamic? task=null;
        try { task=root.GetTask(Name); }
        catch(Exception ex) when(ex.HResult==unchecked((int)0x80070002)) { }
        if(task==null)
        {
            dynamic def=service.NewTask(0);
            def.RegistrationInfo.Description="Opens Simple Fans in the notification area on Auto when you sign in.";
            def.RegistrationInfo.Author=Name;
            def.Principal.UserId=accountId;
            def.Principal.LogonType=3;
            def.Principal.RunLevel=1;
            dynamic settings=def.Settings;
            settings.Enabled=true;
            settings.Hidden=false;
            settings.AllowDemandStart=true;
            settings.AllowHardTerminate=false;
            settings.DisallowStartIfOnBatteries=false;
            settings.StopIfGoingOnBatteries=false;
            settings.RunOnlyIfIdle=false;
            settings.RunOnlyIfNetworkAvailable=false;
            settings.StartWhenAvailable=true;
            settings.MultipleInstances=2;
            settings.ExecutionTimeLimit="PT0S";
            settings.RestartInterval="PT1M";
            settings.RestartCount=3;
            settings.Priority=6;
            dynamic trigger=def.Triggers.Create(9);
            trigger.UserId=accountId;
            trigger.Enabled=true;
            dynamic action=def.Actions.Create(0);
            action.Path=InstalledFile;
            action.Arguments="--tray";
            action.WorkingDirectory=Folder;
            // Create only. Never replace an existing Windows task.
            task=root.RegisterTaskDefinition(Name,def,2,accountId,null,3,null);
        }
        else if(Current()==false) task.Enabled=true;
        dynamic saved=task!.Definition;
        dynamic stored=saved.Settings;
        Check(Current()==true && (bool)saved.Triggers[1].Enabled && !(bool)stored.Hidden &&
            (string)stored.ExecutionTimeLimit=="PT0S" && (int)stored.MultipleInstances==2 &&
            (int)stored.RestartCount==3 && !(bool)stored.StopIfGoingOnBatteries &&
            !(bool)stored.DisallowStartIfOnBatteries && !(bool)stored.RunOnlyIfIdle &&
            !(bool)stored.RunOnlyIfNetworkAvailable,"The saved startup entry did not pass verification");
        return task;
    }
    private static void WaitForApp(int pid)
    {
        var folder=Path.Combine(Folder,"Updates");
        Check(string.Equals(Path.GetDirectoryName(Environment.ProcessPath),folder,StringComparison.OrdinalIgnoreCase),
            "Open the update from Simple Fans.");
        Protected(new DirectoryInfo(Folder));
        Protected(new DirectoryInfo(folder));
        Protected(new FileInfo(Environment.ProcessPath!));
        Protected(new FileInfo(InstalledFile));
        try
        {
            using var previous=Process.GetProcessById(pid);
            if(!previous.HasExited)
                Check(previous.WaitForExit(15000),"Simple Fans is still open.");
        }
        catch(ArgumentException) { } // The previous app already exited.
        for(int i=0;i<30 && Running();i++) Thread.Sleep(150);
        Check(!Running(),"Exit Simple Fans and try again.");
    }
    private static void StartTray()
    {
        using var child=Process.Start(new ProcessStartInfo(InstalledFile) {
            UseShellExecute=false,Arguments="--tray",WorkingDirectory=Folder
        }) ?? throw new IOException("Couldn’t restart Simple Fans.");
        Check(!child.WaitForExit(3000),"Simple Fans didn’t start.");
    }
    private static Version FileVersion(FileVersionInfo info) =>
        new(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart);
    internal static void PlaceProgram(bool update,Action launch)
    {
        using var embedded=Assembly.GetExecutingAssembly().GetManifestResourceStream("ProgramFile")!;
        byte[] expected=SHA256.HashData(embedded);
        var folder=new DirectoryInfo(Folder);
        if(!folder.Exists && !update) folder.Create();
        Protected(folder);
        bool replace=File.Exists(InstalledFile);
        if(replace)
        {
            Protected(new FileInfo(InstalledFile));
            bool same;
            using(var read=File.OpenRead(InstalledFile))
                same=SHA256.HashData(read).AsSpan().SequenceEqual(expected);
            if(same) {launch();return;}
            var old=FileVersionInfo.GetVersionInfo(InstalledFile);
            var version=Assembly.GetExecutingAssembly().GetName().Version!;
            Check(old.ProductName=="Simple Fans" && FileVersion(old)<version,
                "A different or newer copy is already installed.");
        }
        else Check(!update,"The installed app is missing.");
        Check(!Running(),"Right-click the fan by the clock, choose Exit Simple Fans, then try again.");
        string staging=Path.Combine(Folder,$"SimpleFans-{Guid.NewGuid():N}.tmp");
        string backup=Path.Combine(Folder,$"SimpleFans-{Guid.NewGuid():N}.bak");
        bool created=false,swapped=false;
        try
        {
            using(var temp=new FileStream(staging,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                created=true;
                embedded.Position=0;
                embedded.CopyTo(temp);
                temp.Flush(true);
                temp.Position=0;
                Check(SHA256.HashData(temp).AsSpan().SequenceEqual(expected),"File verification failed.");
            }
            Protected(new FileInfo(staging));
            var info=FileVersionInfo.GetVersionInfo(staging);
            Check(info.ProductName=="Simple Fans" && FileVersion(info)==Assembly.GetExecutingAssembly().GetName().Version,
                "Setup and app versions don’t match.");
            if(replace) File.Replace(staging,InstalledFile,backup);
            else File.Move(staging,InstalledFile);
            created=false;
            swapped=true;
            Protected(new FileInfo(InstalledFile));
            using(var file=File.OpenRead(InstalledFile))
                Check(SHA256.HashData(file).AsSpan().SequenceEqual(expected),"File verification failed.");
            launch();
        }
        catch
        {
            if(swapped && replace && !Running()) File.Replace(backup,InstalledFile,null);
            throw;
        }
        finally
        {
            if(created) try { File.Delete(staging); } catch { }
        }
        if(replace) try { File.Delete(backup); } catch { }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        bool update=false;
        try
        {
            using var account=WindowsIdentity.GetCurrent();
            var id=account.User ?? throw new InvalidOperationException("Couldn’t find your Windows account.");
            Check(new WindowsPrincipal(account).IsInRole(WindowsBuiltInRole.Administrator),
                "Run setup as an administrator.");
            if(args is ["--update",var raw] && int.TryParse(raw,out int pid) && pid>0)
            {
                WaitForApp(pid);
                update=true;
                // A confirmed app update preserves the user's startup preference.
                PlaceProgram(true,StartTray);
                return 0;
            }
            if(args.Length!=0) return 1;
            if(MessageBox.Show(
                $"Install Simple Fans in Program Files and start it when {account.Name} signs in?",
                Name,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                return 0;

            PlaceProgram(false,()=>{
                dynamic task=Register(id.Value);
                if(!Running()) task.Run(null);
            });
            MessageBox.Show("Simple Fans will start on Auto when you sign in.",Name,
                MessageBoxButton.OK,MessageBoxImage.Information);
            return 0;
        }
        catch(Exception e)
        {
            if(update && !Running() && File.Exists(InstalledFile))
            {
                try
                {
                    Protected(new DirectoryInfo(Folder));
                    Protected(new FileInfo(InstalledFile));
                    StartTray();
                }
                catch { }
            }
            MessageBox.Show(e.Message,Name,MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
}
