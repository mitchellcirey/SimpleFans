using System.IO;
using System.Text;
using System.Text.Json;

namespace SimpleFans;

// Local MCP over stdio. Nothing here references the fan worker or the hardware library.
internal static class CodexServer
{
    private const string Tool="read_temperatures";
    private const string Modern="2026-07-28";
    private static readonly object Info=new {name="simplefans",version=typeof(CodexServer).Assembly.GetName().Version!.ToString(3)};
    private static readonly object Capabilities=new {tools=new {listChanged=false}};
    private static readonly string[] Protocols=["2025-11-25","2025-06-18","2025-03-26","2024-11-05"];
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private static object Error(object? id,int code,string message)=>new {jsonrpc="2.0",id,error=new {code,message}};
    private static object Result(object id,object result)=>new {jsonrpc="2.0",id,result};
    private static object[] Text(string message)=>[new {type="text",text=message}];
    private static bool ReadError(Exception e)=>e is IOException or UnauthorizedAccessException or TimeoutException
        or OperationCanceledException or InvalidDataException or JsonException;

    private static async Task<object?> Handle(JsonElement req,Func<Task<TemperatureReport>> read)
    {
        if(req.ValueKind!=JsonValueKind.Object || !req.TryGetProperty("jsonrpc",out var v) ||
            v.ValueKind!=JsonValueKind.String || v.GetString()!="2.0" || !req.TryGetProperty("method",out var method) ||
            method.ValueKind!=JsonValueKind.String)
            return Error(null,-32600,"Invalid request.");
        if(!req.TryGetProperty("id",out var id)) return null; // Notifications receive no response.
        if(id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) return Error(null,-32600,"Invalid id.");
        if(req.TryGetProperty("params",out var args) && args.ValueKind!=JsonValueKind.Object)
            return Error(id,-32602,"Expected an object.");
        string? Field(string name)=>args.ValueKind==JsonValueKind.Object && args.TryGetProperty(name,out var field) &&
            field.ValueKind==JsonValueKind.String ? field.GetString() : null;
        // Clients can either negotiate on initialize or probe with server/discover.
        if(args.ValueKind==JsonValueKind.Object && args.TryGetProperty("_meta",out var meta) &&
            meta.ValueKind==JsonValueKind.Object && meta.TryGetProperty("io.modelcontextprotocol/protocolVersion",out var requested))
        {
            if(requested.ValueKind!=JsonValueKind.String) return Error(id,-32602,"Expected a protocol version.");
            if(requested.GetString()!=Modern && !Protocols.Contains(requested.GetString()))
                return new {jsonrpc="2.0",id,error=new {code=-32022,message="Unsupported protocol version",
                    data=new {supported=new[]{Modern}.Concat(Protocols),requested}}};
        }
        switch(method.GetString())
        {
            case "server/discover":
                return Result(id,new {
                    supportedVersions=new[]{Modern}.Concat(Protocols),
                    capabilities=Capabilities,
                    _meta=new Dictionary<string,object>{{"io.modelcontextprotocol/serverInfo",Info}}
                });
            case "initialize":
                var version=Field("protocolVersion");
                return Result(id,new {
                    protocolVersion=version!=null && Protocols.Contains(version) ? version : Protocols[0],
                    capabilities=Capabilities,serverInfo=Info
                });
            case "ping": return Result(id,new {});
            case "tools/list":
                return Result(id,new {tools=new[]{new {
                    name=Tool,
                    description="Read this PC's current processor, graphics, motherboard, drive and other available temperatures from Simple Fans. Returns °F, °C and the app's warning levels. Does not control fans.",
                    inputSchema=new {type="object",properties=new {},additionalProperties=false},
                    annotations=new {readOnlyHint=true,destructiveHint=false,idempotentHint=true,openWorldHint=false}
                }}});
            case "tools/call":
                if(Field("name")!=Tool) return Error(id,-32602,"Unknown tool.");
                if(args.TryGetProperty("arguments",out var input) &&
                    (input.ValueKind!=JsonValueKind.Object || input.EnumerateObject().Any()))
                    return Error(id,-32602,"This tool takes no arguments.");
                try
                {
                    var report=await read();
                    return Result(id,new {content=Text(report.Format()),isError=false,
                        structuredContent=new {report.SampledAtUtc,report.Readings}});
                }
                catch(Exception e) when(ReadError(e))
                { return Result(id,new {content=Text(Reader.Describe(e)),isError=true}); }
            default: return Error(id,-32601,"Unknown method.");
        }
    }

    internal static async Task<string?> Reply(string line,Func<Task<TemperatureReport>> read)
    {
        if(line.Length>1024*1024) return JsonSerializer.Serialize(Error(null,-32600,"Request too large."));
        try
        {
            using var msg=JsonDocument.Parse(line);
            var response=await Handle(msg.RootElement,read);
            return response==null ? null : JsonSerializer.Serialize(response,Json);
        }
        catch(JsonException) { return JsonSerializer.Serialize(Error(null,-32700,"Invalid JSON.")); }
    }
    public static async Task<int> Main(string[] args)
    {
        var app=AiApp.Codex;
        if(args is ["--connect",var setup,..] && Guid.TryParseExact(setup,"N",out var id))
        {
            if(args.Length!=2 && (args.Length!=3 || !CodexSetup.TryApp(args[2],out app))) return 2;
            return await Registration.Connect(id,app);
        }
        if(args is ["--app",var name])
        {
            if(!CodexSetup.TryApp(name,out app)) return 2;
            args=[];
        }
        Console.InputEncoding=Console.OutputEncoding=new UTF8Encoding(false);
        var pipe=TemperatureReport.PipeFor(app);
        if(args is ["--read"])
        {
            try { Console.WriteLine((await Reader.Read(pipe)).Format()); return 0; }
            catch(Exception e) when(ReadError(e))
            { Console.Error.WriteLine(Reader.Describe(e)); return 1; }
        }
        if(args.Length!=0) { Console.Error.WriteLine("Use --read for a single reading or no arguments for MCP."); return 2; }
        while(await Console.In.ReadLineAsync() is string line)
        {
            var response=await Reply(line,()=>Reader.Read(pipe));
            if(response!=null) await Console.Out.WriteLineAsync(response);
        }
        return 0;
    }
}
