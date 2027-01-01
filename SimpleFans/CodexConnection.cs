using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace SimpleFans;

internal static class CodexConnection
{
    // The app and installer both carry this reader inside the signed update.
    // Install it only on request so even a moved portable app has a stable path.
    private static string InstallReader()
    {
        using var embedded=typeof(CodexConnection).Assembly.GetManifestResourceStream("SimpleFans.Codex")
            ?? throw new InvalidDataException("The bundled temperature reader is missing.");
        InstallFiles.Protected(Directory.CreateDirectory(WindowsStartup.Folder));
        // An older Codex client may still be using the original Codex subfolder.
        // Keep that working registration intact while adding the multi-app reader.
        var folder=Directory.CreateDirectory(Path.Combine(WindowsStartup.Folder,"SF MCP"));
        InstallFiles.Protected(folder);
        string file=Path.Combine(folder.FullName,CodexSetup.FileName);
        byte[] expected=SHA256.HashData(embedded);
        bool replacing=File.Exists(file);
        if(replacing)
        {
            InstallFiles.Protected(new FileInfo(file));
            using var existing=File.OpenRead(file);
            if(SHA256.HashData(existing).AsSpan().SequenceEqual(expected)) return file;
            var info=FileVersionInfo.GetVersionInfo(file);
            if(info.OriginalFilename!="SimpleFans.Codex.dll" || info.ProductName!="Simple Fans" ||
                new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart)>=ReleaseClient.Current)
                throw new InvalidDataException("A different file is using the reader location.");
        }
        string temp=Path.Combine(folder.FullName,Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                created=true;
                embedded.Position=0;
                embedded.CopyTo(output);
                output.Flush(true);
                output.Position=0;
                if(!SHA256.HashData(output).AsSpan().SequenceEqual(expected))
                    throw new InvalidDataException("Could not verify the temperature reader.");
            }
            InstallFiles.Protected(new FileInfo(temp));
            File.Move(temp,file,replacing);
            created=false;
        }
        finally { if(created) File.Delete(temp); }
        return file;
    }

    // Ask the interactive desktop to open the reader as the signed-in user.
    // Never launch a user app with the fan app’s administrator rights.
    internal static void OpenAsUser(string file,Guid id,AiApp app=AiApp.Codex)
    {
        const int desktopClass=8,needDispatch=1,hidden=0;
        var type=Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"),true)!;
        dynamic windows=Activator.CreateInstance(type)!;
        object location=0,root=0;
        int handle=0;
        dynamic? desktop=null,view=null,shell=null;
        try
        {
            desktop=windows.FindWindowSW(ref location,ref root,desktopClass,ref handle,needDispatch);
            if(desktop==null) throw new InvalidOperationException("Windows desktop is unavailable.");
            view=desktop.Document;
            shell=view.Application;
            string arguments="--connect "+id.ToString("N")+(app==AiApp.Codex ? "" : " "+app);
            shell.ShellExecute(file,arguments,Path.GetDirectoryName(file),"open",hidden);
        }
        finally
        {
            if(shell is object s) Marshal.ReleaseComObject(s);
            if(view is object v) Marshal.ReleaseComObject(v);
            if(desktop is object d) Marshal.ReleaseComObject(d);
            Marshal.ReleaseComObject((object)windows);
        }
    }

    internal static async Task<CodexSetupResult> Request(Action<Guid> open)
    {
        using var me=WindowsIdentity.GetCurrent();
        var sid=me.User ?? throw new InvalidOperationException("Missing Windows user.");
        var access=new PipeSecurity();
        access.SetOwner(sid);
        access.SetAccessRuleProtection(true,false);
        access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl,AccessControlType.Deny));
        // Windows checks the pipe attributes and owner even for a write-only client.
        const PipeAccessRights reply=PipeAccessRights.Write|PipeAccessRights.Synchronize|
            PipeAccessRights.ReadAttributes|PipeAccessRights.ReadPermissions;
        access.AddAccessRule(new PipeAccessRule(sid,reply,AccessControlType.Allow));
        var id=Guid.NewGuid();
        using var channel=NamedPipeServerStreamAcl.Create(CodexSetup.Pipe(id),PipeDirection.In,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous,1,0,access);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(28));
        open(id);
        try
        {
            await channel.WaitForConnectionAsync(timeout.Token);
            var answer=new byte[1];
            if(await channel.ReadAsync(answer,timeout.Token)!=1 || !Enum.IsDefined((CodexSetupResult)answer[0]))
                return CodexSetupResult.Failed;
            return (CodexSetupResult)answer[0];
        }
        catch(OperationCanceledException) { return CodexSetupResult.TimedOut; }
    }

    internal static Task<CodexSetupResult> Connect(AiApp app)=>Task.Run(async ()=>
    {
        string file=InstallReader();
        return await Request(id=>OpenAsUser(file,id,app));
    });
}
