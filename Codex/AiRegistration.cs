using System.IO;
using System.Text;
using System.Text.Json;
using static SimpleFans.CodexSetupResult;

namespace SimpleFans;

// This code runs only inside the non-elevated reader. Keep existing bytes,
// including comments, credentials, formatting and unknown client options.
internal static class AiRegistration
{
    private const string Servers="mcpServers",Name="simplefans",Tool="read_temperatures";
    private static readonly JsonDocumentOptions Options=new()
        {CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true,AllowDuplicateProperties=false};

    internal static CodexSetupResult Add(AiApp app,string reader,AiProfiles profiles,CancellationToken token)
    {
        if(!Path.IsPathFullyQualified(reader) || Path.GetFileName(reader)!=CodexSetup.FileName || !File.Exists(reader))
            return Failed;
        try
        {
            if(profiles.Config(app) is not string path) return ProfileMissing;
            token.ThrowIfCancellationRequested();
            bool exists=File.Exists(path);
            if(exists && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return Conflict;
            using var input=exists ? new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete) : null;
            if(input?.Length>16*1024*1024) return InvalidConfig;
            byte[] before=input==null ? "{}"u8.ToArray() : new byte[input.Length];
            input?.ReadExactly(before);
            var result=Prepare(before,app,reader,out var updated);
            if(result!=Added) return result;
            if(Prepare(updated,app,reader,out _)!=AlreadyAdded) return InvalidConfig;

            token.ThrowIfCancellationRequested();
            var folder=Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp=Path.Combine(folder.FullName,".simplefans-"+Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    stream.Write(updated);
                    stream.Flush(true);
                }
                // An editor might have swapped in a new file while we were reading.
                // Never replace that newer version with our earlier snapshot.
                token.ThrowIfCancellationRequested();
                if(exists)
                {
                    if(!File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0 ||
                        !File.ReadAllBytes(path).AsSpan().SequenceEqual(before)) return ProfileBusy;
                    File.Replace(temp,path,null);
                }
                else File.Move(temp,path);
                created=false;
                return File.ReadAllBytes(path).AsSpan().SequenceEqual(updated) ? Added : ProfileBusy;
            }
            finally { if(created) File.Delete(temp); }
        }
        catch(Exception ex) when(ex is JsonException or InvalidDataException or InvalidOperationException or ArgumentException)
        { return InvalidConfig; }
        catch(IOException ex) when((ex.HResult&0xffff) is 32 or 33 or 80 or 183)
        { return ProfileBusy; }
    }

    private static bool Contains(JsonElement array,string key)
    {
        if(array.ValueKind!=JsonValueKind.Array) throw new InvalidDataException("Expected a list.");
        return array.EnumerateArray().Any(v=>v.GetString()==key);
    }
    private static bool Blocked(JsonElement item,string allow,string block,string name)=>
        item.TryGetProperty(block,out var excluded) && Contains(excluded,name) ||
        item.TryGetProperty(allow,out var included) && !Contains(included,name);

    private static CodexSetupResult Prepare(byte[] original,AiApp app,string reader,out byte[] updated)
    {
        updated=original;
        int bom=original.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        using var doc=JsonDocument.Parse(original.AsMemory(bom),Options);
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object) return InvalidConfig;
        if(root.TryGetProperty("disabledMcpServers",out var disabled) && Contains(disabled,Name)) return Disabled;
        if(app==AiApp.GeminiCli && root.TryGetProperty("mcp",out var policy) &&
            Blocked(policy,"allowed","excluded",Name)) return Disabled;
        if(root.EnumerateObject().Any(p=>p.Name!=Servers && p.Name.Equals(Servers,StringComparison.OrdinalIgnoreCase)))
            return InvalidConfig;
        bool hasServers=root.TryGetProperty(Servers,out var servers);
        if(hasServers && servers.ValueKind!=JsonValueKind.Object) return InvalidConfig;
        if(hasServers && servers.EnumerateObject().Any(p=>p.Name!=Name && p.Name.Equals(Name,StringComparison.OrdinalIgnoreCase)))
            return Conflict;
        string[] args=app.ReaderArgs();
        if(hasServers && servers.TryGetProperty(Name,out var item))
        {
            if(item.ValueKind!=JsonValueKind.Object) return Conflict;
            if((item.TryGetProperty("disabled",out var off) && off.GetBoolean()) ||
                (item.TryGetProperty("enabled",out var on) && !on.GetBoolean()) ||
                Blocked(item,"includeTools","excludeTools",Tool) || Blocked(item,"enabledTools","disabledTools",Tool))
                return Disabled;
            if(item.TryGetProperty("url",out _) || item.TryGetProperty("httpUrl",out _) ||
                (item.TryGetProperty("type",out var type) && type.GetString()!="stdio") ||
                !item.TryGetProperty("command",out var command) || command.GetString() is not string path ||
                !item.TryGetProperty("args",out var arguments) || arguments.ValueKind!=JsonValueKind.Array ||
                !arguments.EnumerateArray().Select(arg=>arg.GetString()).SequenceEqual(args)) return Conflict;
            if(string.Equals(reader,path,StringComparison.OrdinalIgnoreCase)) return AlreadyAdded;
            if(!Path.IsPathFullyQualified(path) || !Path.GetFileName(path).Equals(CodexSetup.FileName,StringComparison.OrdinalIgnoreCase)
                || File.Exists(path)) return Conflict;
            var (start,end)=Locate(original.AsSpan(bom),Servers,Name,"command");
            updated=Splice(original,bom+start,bom+end,JsonSerializer.Serialize(reader));
            return Added;
        }

        var entry=new Dictionary<string,object>();
        if(app is AiApp.ClaudeCode or AiApp.GrokBuild) entry["type"]="stdio";
        entry["command"]=reader;
        entry["args"]=args;
        string property=$"\"{Name}\": {JsonSerializer.Serialize(entry)}";
        string newline=original.AsSpan().IndexOf("\r\n"u8)>=0 ? "\r\n" : "\n";
        if(!hasServers) property=$"\"{Servers}\": {{{newline}    {property}{newline}  }}";
        int offset=bom+(hasServers ? Locate(original.AsSpan(bom),Servers) : Locate(original.AsSpan(bom))).End;
        string indent=hasServers ? "    " : "  ";
        bool others=(hasServers ? servers : root).EnumerateObject().Any();
        string suffix=others ? "," : newline+(hasServers ? "  " : "");
        updated=Splice(original,offset,offset,newline+indent+property+suffix);
        return Added;
    }

    // Return the exact UTF-8 span of the selected opening brace or command
    // string. Skip nested objects so a project-specific server stays untouched.
    private static (int Start,int End) Locate(ReadOnlySpan<byte> data,params string[] path)
    {
        var json=new Utf8JsonReader(data,new JsonReaderOptions
            {AllowTrailingCommas=Options.AllowTrailingCommas,CommentHandling=Options.CommentHandling});
        if(!json.Read()) throw new InvalidDataException();
        foreach(var key in path)
        {
            if(json.TokenType!=JsonTokenType.StartObject) throw new InvalidDataException();
            while(true)
            {
                if(!json.Read() || json.TokenType!=JsonTokenType.PropertyName) throw new InvalidDataException();
                bool match=json.ValueTextEquals(key);
                if(!json.Read()) throw new InvalidDataException();
                if(match) break;
                json.Skip();
            }
        }
        return ((int)json.TokenStartIndex,(int)json.BytesConsumed);
    }

    private static byte[] Splice(byte[] source,int start,int end,string value)
    {
        var text=Encoding.UTF8.GetBytes(value);
        var result=new byte[source.Length+text.Length-(end-start)];
        source.AsSpan(0,start).CopyTo(result);
        text.CopyTo(result,start);
        source.AsSpan(end).CopyTo(result.AsSpan(start+text.Length));
        return result;
    }
}
