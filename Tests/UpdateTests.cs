using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimpleFans;
internal static partial class TestRunner
{
    private sealed class Server(Func<Uri,HttpResponseMessage> send):HttpMessageHandler
    {
        public int Requests {get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Requests++;
            return Task.FromResult(send(req.RequestUri!));
        }
    }
    private static HttpResponseMessage Response(byte[] data)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
    private static HttpResponseMessage Go(string url)
    {
        var redirect=new HttpResponseMessage(HttpStatusCode.Found);
        redirect.Headers.Location=new Uri(url);
        return redirect;
    }
    private static async Task UpdateTests()
    {
        var old=new Version(1,2,9);
        var current=new Version(1,2,10);
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pub=key.ExportSubjectPublicKeyInfo();
        byte[] app=Encoding.ASCII.GetBytes("Sample portable file");
        byte[] setup=Encoding.ASCII.GetBytes("Sample setup file");
        const string url="https://github.com/mitchellcirey/SimpleFans/releases/download/v1.2.10/";
        static string Hash(byte[] data)=>Convert.ToHexStringLower(SHA256.HashData(data));
        var canonical=$"mitchellcirey/SimpleFans/1\nv1.2.10\nSimpleFans.exe {app.Length} {Hash(app)}\nSetUpSimpleFans.exe {setup.Length} {Hash(setup)}";
        var signature=Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes(canonical),HashAlgorithmName.SHA256));
        static object Asset(string file,byte[] data)=>new {
            name=file,size=data.Length,state="uploaded",digest="sha256:"+Hash(data),browser_download_url=url+file
        };
        string notes="Release notes\n\n<!-- SimpleFans-v1 "+signature+" -->";
        string json=JsonSerializer.Serialize(new {
            tag_name="v1.2.10",prerelease=false,draft=false,body=notes,
            assets=new[]{Asset("SimpleFans.exe",app),Asset("SetUpSimpleFans.exe",setup)}
        },new JsonSerializerOptions {Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        NewRelease? Read(string text,Version v)=>ReleaseClient.Parse(Encoding.UTF8.GetBytes(text),v,pub);
        void Reject(string text,string label)
        {
            bool rejected=false;
            try {Read(text,old);}
            catch(Exception ex) when(ex is InvalidDataException or InvalidOperationException or JsonException or FormatException)
            { rejected=true; }
            Test(rejected,label);
        }
        Test(Read(json,current)==null && Read(json,new Version(2,0,0))==null,"Current or older releases are skipped");
        Test(Read(json.Replace("\"draft\":false","\"draft\":true"),old)==null &&
             Read(json.Replace("\"prerelease\":false","\"prerelease\":true"),old)==null,"Never offers drafts or previews");
        Reject(json.Replace("v1.2.10","v1.2.10-beta"),"Rejects a nonstandard tag");
        Reject(json.Replace("v1.2.10","v1.2.11"),"Rejects relabelled versions");
        Reject(json.Replace("github.com/","github.com.invalid/"),"Rejects unrelated asset hosts");
        Reject(json.Replace("SimpleFans-v1","other"),"No download without publisher signature");
        Reject(json.Replace(Hash(app),Hash(setup)),"Changing one digest invalidates both files");
        Reject(json.Replace("\"size\":"+setup.Length,"\"size\":535000000"),"Rejects oversized downloads");
        Reject(json.Replace("\"state\":\"uploaded\"","\"state\":\"open\""),"Rejects unfinished uploads");
        using(var embedded=ECDsa.Create())
        {
            var pinned=ReleaseClient.PublicKey();
            embedded.ImportSubjectPublicKeyInfo(pinned,out int used);
            Test(used==pinned.Length && embedded.KeySize==256,"The release public key loads");
            bool rejected=false;
            try { ReleaseClient.Parse(Encoding.UTF8.GetBytes(json),old,pinned); }
            catch(InvalidDataException) {rejected=true;}
            Test(rejected,"A different publisher cannot sign an update");
        }
        long before=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var server=new Server(u=>u.AbsoluteUri switch {
            _ when u.GetLeftPart(UriPartial.Path)==ReleaseClient.Latest &&
                u.Query.StartsWith("?check=",StringComparison.Ordinal) &&
                long.TryParse(u.Query[7..],out long stamp) && stamp>=before &&
                stamp<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()=>Response(Encoding.UTF8.GetBytes(json)),
            url+"SimpleFans.exe"=>Go("https://release-assets.githubusercontent.com/asset"),
            "https://release-assets.githubusercontent.com/asset"=>Response(app),
            url+"SetUpSimpleFans.exe"=>Response(setup),
            _=>throw new InvalidDataException()
        });
        using var client=new ReleaseClient(server,pub);
        var token=CancellationToken.None;
        var release=await client.LatestAsync(old,token) ?? throw new Exception();
        Test(release.Version==current && server.Requests==1,"Fresh check finds the next patch from 1.2.9 to 1.2.10");
        var folder=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"update-tests",Guid.NewGuid().ToString("N")));
        var portable=await UpdateDownload.Save(client,release,false,folder.FullName,token);
        Test(File.ReadAllBytes(portable.PathOnDisk).SequenceEqual(app) && !portable.Installed,
            "Portable app follows a GitHub redirect and saves only the verified file");
        var installed=await UpdateDownload.Save(client,release,true,folder.FullName,token);
        Test(installed.Installed && File.ReadAllBytes(installed.PathOnDisk).SequenceEqual(setup),
            "Installed app downloads the matching installer");
        var cached=await UpdateDownload.Save(client,release,true,folder.FullName,token);
        Test(cached==installed && server.Requests==4,"Verified download reused");
        File.WriteAllText(portable.PathOnDisk,"unrelated");
        var other=await UpdateDownload.Save(client,release,false,folder.FullName,token);
        Test(other.PathOnDisk!=portable.PathOnDisk && File.ReadAllText(portable.PathOnDisk)=="unrelated",
            "Does not overwrite an existing user file");
        async Task Failed(Func<HttpResponseMessage> reply,string label,CancellationToken cancel=default)
        {
            using var wrong=new ReleaseClient(new Server(_=>reply()),pub);
            var sub=folder.CreateSubdirectory(Guid.NewGuid().ToString("N"));
            bool error=false;
            try {await UpdateDownload.Save(wrong,release,false,sub.FullName,cancel);}
            catch(Exception ex) when(ex is IOException or InvalidDataException or HttpRequestException or OperationCanceledException)
            {error=true;}
            Test(error && !sub.EnumerateFiles().Any(),label);
        }
        await Failed(()=>Response(new byte[app.Length]),"No executable after digest failure");
        await Failed(()=>Response(app[..^2]),"No executable after truncated download");
        await Failed(()=>Response(new byte[app.Length+1]),"Extra data rejected");
        await Failed(()=>Go("http://release-assets.githubusercontent.com/file"),"Rejects an insecure redirect");
        await Failed(()=>Go("https://github.com.invalid/asset"),"Rejects a lookalike domain");
        await Failed(()=>Go("https://release-assets.githubusercontent.com/loop"),"Redirect loop stops");
        await Failed(()=>new(HttpStatusCode.TooManyRequests),"Temporary API errors leave no partial files");
        await Failed(()=>Response(app),"Cancellation leaves no partial files",new CancellationToken(true));
        try {portable.LaunchSetup();Test(false,"Unexpected execution");}
        catch(InvalidOperationException) {Test(true,"Portable download is never launched as an installer");}
    }
    private static async Task LiveRelease()
    {
        // Read-only integration test. Neither download is launched.
        using var client=new ReleaseClient();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var release=await client.LatestAsync(new Version(0,0,0),timeout.Token) ?? throw new InvalidDataException();
        Test(release.Version>new Version(0,0,0),"Published signature and both asset descriptions are valid");
        var folder=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"release-check"));
        foreach(bool installed in new[]{false,true})
        {
            var result=await UpdateDownload.Save(client,release,installed,folder.FullName,timeout.Token);
            using var file=File.OpenRead(result.PathOnDisk);
            Test((installed ? release.Setup : release.App).Matches(file),"Verified "+Path.GetFileName(result.PathOnDisk));
        }
        Test(await client.LatestAsync(release.Version,timeout.Token)==null,"Same version will not re-download");
    }
}
