using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SimpleFans;

internal sealed record ReleaseFile(string Name,Uri Url,int Size,string Hash)
{
    public bool Matches(Stream file) =>
        file.Length==Size && Convert.ToHexStringLower(SHA256.HashData(file))==Hash;
    public string SignedLine => FormattableString.Invariant($"{Name} {Size} {Hash}");
}

internal sealed record NewRelease(Version Version,ReleaseFile App,ReleaseFile Setup);

internal sealed class ReleaseClient : IDisposable
{
    internal const string Repo="mitchellcirey/SimpleFans";
    internal const string Latest="https://api.github.com/repos/"+Repo+"/releases/latest";
    private const int MaxFile=128*1024*1024;
    private readonly HttpClient _http;
    private readonly byte[] _publicKey;
    internal static Version Current { get; } =
        Version.Parse(Assembly.GetExecutingAssembly().GetName().Version!.ToString(3));

    internal ReleaseClient() : this(new HttpClientHandler {
        AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false
    },PublicKey()) { }
    internal ReleaseClient(HttpMessageHandler handler,byte[] publicKey)
    {
        _http=new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(40) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleFans/"+Current);
        _publicKey=publicKey;
    }
    internal static byte[] PublicKey()
    {
        using var reader=new StreamReader(Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("SimpleFans.UpdateKey")!);
        return Convert.FromBase64String(reader.ReadToEnd());
    }
    public void Dispose()=>_http.Dispose();

    // Never follow a link supplied by a release description or run a command
    // from the network. Only the two product filenames at the fixed repo count.
    internal static NewRelease? Parse(byte[] json,Version current,byte[] key)
    {
        using var doc=JsonDocument.Parse(json,new JsonDocumentOptions {MaxDepth=24});
        var root=doc.RootElement;
        if(root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            return null;
        string tag=root.GetProperty("tag_name").GetString() ?? "";
        if(!Regex.IsMatch(tag,@"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z",RegexOptions.CultureInvariant) ||
            !Version.TryParse(tag[1..],out var version) || tag!="v"+version ||
            version.Major>65535 || version.Minor>65535 || version.Build>65535)
            throw new InvalidDataException();
        if(version<=current) return null;
        var assets=root.GetProperty("assets");
        ReleaseFile GetFile(string name)
        {
            var item=assets.EnumerateArray().Single(a=>a.GetProperty("name").GetString()==name);
            var url=new Uri($"https://github.com/{Repo}/releases/download/{tag}/{name}");
            string digest=item.GetProperty("digest").GetString() ?? "";
            int size=item.GetProperty("size").GetInt32();
            if(item.GetProperty("state").GetString()!="uploaded" || size is <=0 or >MaxFile ||
                item.GetProperty("browser_download_url").GetString()!=url.AbsoluteUri ||
                !Regex.IsMatch(digest,@"\Asha256:[a-f0-9]{64}\z",RegexOptions.CultureInvariant))
                throw new InvalidDataException();
            return new(name,url,size,digest[7..]);
        }
        var app=GetFile("SimpleFans.exe");
        var setup=GetFile("SetUpSimpleFans.exe");
        string notes=root.GetProperty("body").GetString() ?? "";
        var marker=Regex.Match(notes,@"<!-- SimpleFans-v1 ([A-Za-z0-9+/]{86}==) -->");
        if(!marker.Success) throw new InvalidDataException("Missing signature.");
        byte[] signed=Encoding.ASCII.GetBytes($"{Repo}/1\n{tag}\n{app.SignedLine}\n{setup.SignedLine}");
        using var verifier=ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(key,out int used);
        if(used!=key.Length || !verifier.VerifyData(signed,Convert.FromBase64String(marker.Groups[1].Value),
            HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new InvalidDataException("Invalid release signature.");
        return new(version,app,setup);
    }
    public async Task<NewRelease?> LatestAsync(Version current,CancellationToken token)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        // A cached "latest" response can hide a release that just went live.
        string stamp=DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var req=new HttpRequestMessage(HttpMethod.Get,Latest+"?check="+stamp);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        req.Headers.CacheControl=new(){NoCache=true,NoStore=true};
        using var response=await _http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,limit.Token)
            .ConfigureAwait(false);
        if(response.StatusCode!=HttpStatusCode.OK) throw new HttpRequestException();
        using var json=new MemoryStream();
        await CopyBounded(response.Content,json,1024*1024,limit.Token).ConfigureAwait(false);
        return Parse(json.ToArray(),current,_publicKey);
    }
    internal static bool AllowedRedirect(Uri uri) =>
        uri.IsAbsoluteUri && uri.Scheme==Uri.UriSchemeHttps && uri.IsDefaultPort &&
        uri.UserInfo.Length==0 && uri.Fragment.Length==0 &&
        uri.IdnHost is "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com";

    public async Task DownloadAsync(ReleaseFile asset,Stream target,CancellationToken token)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(4));
        Uri url=asset.Url;
        for(int hops=0;hops<=3;hops++)
        {
            using var response=await _http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,limit.Token)
                .ConfigureAwait(false);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var location=response.Headers.Location;
                if(location==null || !AllowedRedirect(location)) throw new InvalidDataException();
                url=location;
                continue;
            }
            if(response.StatusCode!=HttpStatusCode.OK) throw new HttpRequestException();
            await CopyBounded(response.Content,target,asset.Size,limit.Token).ConfigureAwait(false);
            await target.FlushAsync(limit.Token).ConfigureAwait(false);
            target.Position=0;
            if(!asset.Matches(target)) throw new InvalidDataException("Download verification failed.");
            return;
        }
        throw new InvalidDataException("Too many redirects.");
    }
    private static async Task CopyBounded(HttpContent content,Stream file,int max,CancellationToken token)
    {
        if(content.Headers.ContentLength>max) throw new InvalidDataException();
        await using var body=await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        byte[] buffer=new byte[65536];
        int remaining=max;
        while(true)
        {
            int n=await body.ReadAsync(buffer,token).ConfigureAwait(false);
            if(n==0) break;
            remaining-=n;
            if(remaining<0) throw new InvalidDataException();
            await file.WriteAsync(buffer.AsMemory(0,n),token).ConfigureAwait(false);
        }
    }
}
