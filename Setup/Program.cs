using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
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
    private static void Protected(FileSystemInfo path)
    {
        path.Refresh();
        Check(path.Exists && !path.Attributes.HasFlag(FileAttributes.ReparsePoint),"Unexpected file location");
        FileSystemSecurity security=path is DirectoryInfo d ? d.GetAccessControl() : ((FileInfo)path).GetAccessControl();
        const FileSystemRights changes=FileSystemRights.Write | FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        bool Trusted(SecurityIdentifier sid)=>
            sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) ||
            sid.Value=="S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        Check(security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && Trusted(owner),
            $"Unexpected owner of {path.Name}");
        foreach(FileSystemAccessRule rule in security.GetAccessRules(true,true,typeof(SecurityIdentifier)))
        {
            if(rule.AccessControlType!=AccessControlType.Allow ||
                rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly) || (rule.FileSystemRights & changes)==0) continue;
            Check(Trusted((SecurityIdentifier)rule.IdentityReference),"Installation would allow unprivileged writes");
        }
    }
    private static void PlaceProgram()
    {
        using var embedded=Assembly.GetExecutingAssembly().GetManifestResourceStream("ProgramFile")!;
        var expected=SHA256.HashData(embedded);
        embedded.Position=0;
        var folder=new DirectoryInfo(Folder);
        if(!folder.Exists) folder.Create();
        Protected(folder);
        if(!File.Exists(InstalledFile))
        {
            using var stream=new FileStream(InstalledFile,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            embedded.CopyTo(stream);
            stream.Flush(true);
        }
        Protected(new FileInfo(InstalledFile));
        using var read=File.OpenRead(InstalledFile);
        Check(SHA256.HashData(read).AsSpan().SequenceEqual(expected),"A different version is already installed");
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
    [STAThread]
    public static int Main()
    {
        try
        {
            using var account=WindowsIdentity.GetCurrent();
            var id=account.User ?? throw new InvalidOperationException("Couldn’t find your Windows account.");
            Check(new WindowsPrincipal(account).IsInRole(WindowsBuiltInRole.Administrator),
                "Run setup as an administrator.");
            if(MessageBox.Show(
                $"Install Simple Fans in Program Files and start it when {account.Name} signs in?",
                Name,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                return 0;

            PlaceProgram();
            dynamic task=Register(id.Value);
            using var here=Process.GetCurrentProcess();
            var running=Process.GetProcessesByName("SimpleFans");
            bool open=running.Any(p=>p.SessionId==here.SessionId);
            foreach(var p in running) p.Dispose();
            if(!open) task.Run(null);
            MessageBox.Show("Simple Fans will start on Auto when you sign in.",Name,
                MessageBoxButton.OK,MessageBoxImage.Information);
            return 0;
        }
        catch(Exception e)
        {
            MessageBox.Show(e.Message,Name,MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
}
