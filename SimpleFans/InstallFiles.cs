using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SimpleFans;

// Only install or launch updates in folders with administrator-only write access.
internal static class InstallFiles
{
    public static bool Running()
    {
        // A standalone download might have a version suffix or a different name.
        if(Mutex.TryOpenExisting(@"Local\SimpleFans.Window.09DD6EED",out var window))
        {
            window.Dispose();
            return true;
        }
        var apps=Process.GetProcessesByName("SimpleFans");
        try { return apps.Any(p=>!p.HasExited); }
        finally {foreach(var app in apps) app.Dispose();}
    }
    private static void Check(bool result,string info)
    {
        if(!result) throw new InvalidOperationException(info);
    }
    public static void Protected(FileSystemInfo path)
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
}
