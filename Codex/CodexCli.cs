using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SimpleFans;

internal static class CodexCli
{
    // The desktop app ships its own CLI, even when "codex" isn't on PATH.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern unsafe int GetPackagesByPackageFamily(string family,ref uint count,
        [Out] nint[]? names,ref uint length,char* buffer);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int GetPackagePathByFullName(string name,ref uint length,StringBuilder path);

    internal static unsafe string? Desktop()
    {
        const string family="OpenAI.Codex_2p2nqsd0c76g0";
        const int insufficientBuffer=122;
        uint count=0,length=0;
        int result=GetPackagesByPackageFamily(family,ref count,null,ref length,null);
        if(result==0 && count==0) return null;
        if(result!=insufficientBuffer) throw new Win32Exception(result);
        var names=new nint[count];
        fixed(char* buffer=new char[length])
        {
            result=GetPackagesByPackageFamily(family,ref count,names,ref length,buffer);
            if(result!=0) throw new Win32Exception(result);
            for(int i=0;i<count;i++)
            {
                var name=Marshal.PtrToStringUni(names[i])!;
                var folder=new StringBuilder(32768);
                uint capacity=(uint)folder.Capacity;
                result=GetPackagePathByFullName(name,ref capacity,folder);
                if(result!=0) throw new Win32Exception(result);
                string file=Path.Combine(folder.ToString(),"app","resources","codex.exe");
                if(File.Exists(file)) return file;
            }
        }
        return null;
    }

    internal static string? Find()
    {
        if(Desktop() is string app) return app;
        foreach(var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            var folder=entry.Trim().Trim('"');
            if(!Path.IsPathFullyQualified(folder)) continue;
            var file=Path.Combine(folder,"codex.exe");
            if(File.Exists(file)) return file;
        }
        return null;
    }

    internal static async Task<(int Code,string Output,string Error)> Run(string exe,string[] args,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(exe) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,
            WorkingDirectory=AppContext.BaseDirectory
        };
        foreach(string arg in args) start.ArgumentList.Add(arg);
        using var process=Process.Start(start) ?? throw new IOException("Could not start Codex.");
        process.StandardInput.Close();
        var output=process.StandardOutput.ReadToEndAsync(token);
        var error=process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            return (process.ExitCode,await output,await error);
        }
        catch(OperationCanceledException)
        {
            if(!process.HasExited) process.Kill();
            throw;
        }
    }
}
