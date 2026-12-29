using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SimpleFans;

internal sealed record UpdateDownload(NewRelease Release,string PathOnDisk,bool Installed)
{
    internal static readonly string ProtectedFolder=Path.Combine(WindowsStartup.Folder,"Updates");
    [DllImport("shell32.dll",ExactSpelling=true)]
    private static extern int SHGetKnownFolderPath(in Guid id,uint flags,nint token,out nint path);
    private static string Downloads()
    {
        var id=new Guid("374DE290-123F-4565-9164-39C4925E467B");
        int result=SHGetKnownFolderPath(in id,0,0,out nint location);
        try
        {
            Marshal.ThrowExceptionForHR(result);
            var path=Marshal.PtrToStringUni(location) ?? throw new IOException();
            if(!Path.IsPathFullyQualified(path) || new Uri(path).IsUnc) throw new IOException();
            return path;
        }
        finally { Marshal.FreeCoTaskMem(location); }
    }
    internal static async Task<UpdateDownload?> Check(CancellationToken token)
    {
        using var client=new ReleaseClient();
        var release=await client.LatestAsync(ReleaseClient.Current,token).ConfigureAwait(false);
        if(release==null) return null;
        bool installed=WindowsStartup.IsInstalledCopy;
        if(installed)
        {
            InstallFiles.Protected(new DirectoryInfo(WindowsStartup.Folder));
            InstallFiles.Protected(new FileInfo(WindowsStartup.InstalledFile));
            InstallFiles.Protected(Directory.CreateDirectory(ProtectedFolder));
        }
        return await Save(client,release,installed,installed ? ProtectedFolder : Downloads(),token)
            .ConfigureAwait(false);
    }

    internal static async Task<UpdateDownload> Save(ReleaseClient client,NewRelease release,bool installed,
        string directory,CancellationToken token)
    {
        var asset=installed ? release.Setup : release.App;
        string stem=Path.GetFileNameWithoutExtension(asset.Name)+"-"+release.Version;
        string destination=Path.Combine(directory,stem+".exe");
        // Never overwrite existing user files, including a different file of the same name.
        for(int i=1;File.Exists(destination);i++)
        {
            token.ThrowIfCancellationRequested();
            var info=new FileInfo(destination);
            if(!info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.Length==asset.Size)
            {
                using var old=info.OpenRead();
                if(asset.Matches(old)) return new(release,destination,installed);
            }
            if(i>12) throw new IOException();
            destination=Path.Combine(directory,$"{stem} ({i}).exe");
        }
        string temp=Path.Combine(directory,$".SimpleFans-{Guid.NewGuid():N}.partial");
        bool created=false;
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,
                65536,FileOptions.Asynchronous))
            {
                created=true;
                await client.DownloadAsync(asset,file,token).ConfigureAwait(false);
                file.Flush(true);
                if(!installed && OperatingSystem.IsWindows() &&
                    new DriveInfo(Path.GetPathRoot(temp)!).DriveFormat=="NTFS")
                    File.WriteAllText(temp+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp,destination);
            created=false;
            return new(release,destination,installed);
        }
        finally { if(created) try {File.Delete(temp);} catch(IOException) { } }
    }
    public void RevealFile()
    {
        if(Installed || !File.Exists(PathOnDisk)) return;
        var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe")) { UseShellExecute=false,Arguments="/select,\""+PathOnDisk+"\"" };
        Process.Start(start)?.Dispose();
    }
    // This is only called in response to an explicit installation confirmation.
    public void LaunchSetup()
    {
        if(!Installed || !WindowsStartup.IsInstalledCopy || Release.Version<=ReleaseClient.Current ||
            !string.Equals(Path.GetDirectoryName(PathOnDisk),ProtectedFolder,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        InstallFiles.Protected(new DirectoryInfo(WindowsStartup.Folder));
        InstallFiles.Protected(new DirectoryInfo(ProtectedFolder));
        InstallFiles.Protected(new FileInfo(PathOnDisk));
        using var locked=File.Open(PathOnDisk,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(!Release.Setup.Matches(locked)) throw new InvalidDataException();
        var start=new ProcessStartInfo(PathOnDisk) {
            UseShellExecute=false,WorkingDirectory=ProtectedFolder,CreateNoWindow=true
        };
        start.ArgumentList.Add("--update");
        start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var setup=Process.Start(start) ?? throw new IOException();
    }
}
