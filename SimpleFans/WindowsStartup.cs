using System.IO;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace SimpleFans;

// Only toggle the protected application entry installed for this user.
// An unrelated task or a copy in a user-writable folder is never enabled.
internal static class WindowsStartup
{
    public const string Name = "Simple Fans";
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name);
    public static readonly string InstalledFile = Path.Combine(Folder,"SimpleFans.exe");
    public static bool IsInstalledCopy => string.Equals(Environment.ProcessPath,InstalledFile,StringComparison.OrdinalIgnoreCase);
    private static bool SameApp()
    {
        if(IsInstalledCopy) return true;
        if(!File.Exists(InstalledFile) || Environment.ProcessPath==null) return false;
        using var installed=File.OpenRead(InstalledFile);
        using var running=File.OpenRead(Environment.ProcessPath);
        return SHA256.HashData(running).AsSpan().SequenceEqual(SHA256.HashData(installed));
    }
    public static bool? Current(bool? enable=null)
    {
        dynamic? service=null, root=null, task=null;
        try
        {
            if(enable.HasValue && !SameApp()) return null;
            service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!);
            service!.Connect();
            root=service.GetFolder(@"\");
            task=root.GetTask(Name);
            dynamic def=task.Definition;
            dynamic actions=def.Actions;
            if((int)actions.Count!=1 || (int)def.Triggers.Count!=1 || (int)def.Triggers[1].Type!=9 ||
                (int)def.Principal.LogonType!=3 || (int)def.Principal.RunLevel!=1) return null;
            dynamic action=actions[1];
            if((int)action.Type!=0 || !string.Equals((string)action.Path,InstalledFile,StringComparison.OrdinalIgnoreCase) ||
                (string)action.Arguments!="--tray" || !string.Equals((string)action.WorkingDirectory,Folder,StringComparison.OrdinalIgnoreCase))
                return null;
            using var me=WindowsIdentity.GetCurrent();
            var sid=me.User;
            if(sid==null) return null;
            bool Me(string user)=>string.Equals(user,sid.Value,StringComparison.OrdinalIgnoreCase) ||
                string.Equals(user,me.Name,StringComparison.OrdinalIgnoreCase) ||
                ((SecurityIdentifier)new NTAccount(user).Translate(typeof(SecurityIdentifier))).Equals(sid);
            if(!Me((string)def.Principal.UserId) || !Me((string)def.Triggers[1].UserId)) return null;
            if(enable.HasValue) task.Enabled=enable.Value;
            return (bool)task.Enabled;
        }
        catch { return null; }
        finally
        {
            if(task is object t) Marshal.ReleaseComObject(t);
            if(root is object r) Marshal.ReleaseComObject(r);
            if(service is object s) Marshal.ReleaseComObject(s);
        }
    }
}
