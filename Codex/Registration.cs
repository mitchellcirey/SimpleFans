using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using static SimpleFans.CodexSetupResult;

namespace SimpleFans;

internal static class Registration
{
    // Run by the Windows desktop at the user's normal privilege level. Never
    // run a user-installed CLI or edit a client profile from the elevated app.
    internal static async Task<int> Connect(Guid id,AiApp app)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var result=new NamedPipeClientStream(".",CodexSetup.Pipe(id),PipeDirection.Out,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Anonymous);
        try
        {
            await result.ConnectAsync(2500,timeout.Token);
            var status=await Register(app,timeout.Token);
            await result.WriteAsync(new byte[]{(byte)status});
            return status is Added or AlreadyAdded ? 0 : 1;
        }
        catch(Exception ex) when(ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            Trace.TraceError("No Simple Fans setup window available. "+ex.Message);
            return 1;
        }
    }

    private static async Task<CodexSetupResult> Register(AiApp app,CancellationToken token)
    {
        using var identity=WindowsIdentity.GetCurrent();
        if(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return Elevated;
        try
        {
            var reader=Environment.ProcessPath ?? throw new InvalidOperationException("No reader path.");
            if(!Path.GetFileName(reader).Equals(CodexSetup.FileName,StringComparison.OrdinalIgnoreCase)) return Failed;
            if(app!=AiApp.Codex) return AiRegistration.Add(app,reader,AiProfiles.Current(),token);
            if(CodexCli.Find() is not string exe) return CodexMissing;
            return await Add(reader,args=>CodexCli.Run(exe,args,token));
        }
        catch(OperationCanceledException) { return TimedOut; }
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or InvalidDataException)
        { Trace.TraceError($"Invalid {app} settings ({ex.GetType().Name})."); return InvalidConfig; }
        catch(Exception ex) when(ex is Win32Exception or IOException or UnauthorizedAccessException)
        { Trace.TraceError($"Could not configure {app} ({ex.GetType().Name})."); return Failed; }
    }

    private static async Task<CodexSetupResult> Add(string reader,
        Func<string[],Task<(int Code,string Output,string Error)>> run)
    {
        // Query only our own entry. Do not log CLI output or rewrite config.toml.
        async Task<CodexSetupResult?> Get()
        {
            var (code,output,error)=await run(["mcp","get","simplefans","--json"]);
            if(code!=0)
                return error.Trim().EndsWith("No MCP server named 'simplefans' found.",StringComparison.Ordinal)
                    ? null : InvalidConfig;
            using var doc=JsonDocument.Parse(output);
            var item=doc.RootElement;
            if(item.GetProperty("name").GetString()!="simplefans") return InvalidConfig;
            if(!item.GetProperty("enabled").GetBoolean() ||
                (item.TryGetProperty("disabled_tools",out var blocked) && blocked.ValueKind==JsonValueKind.Array &&
                    blocked.EnumerateArray().Any(t=>t.GetString()=="read_temperatures")) ||
                (item.TryGetProperty("enabled_tools",out var allowed) && allowed.ValueKind==JsonValueKind.Array &&
                    !allowed.EnumerateArray().Any(t=>t.GetString()=="read_temperatures"))) return Disabled;
            var transport=item.GetProperty("transport");
            if(transport.GetProperty("type").GetString()!="stdio" ||
                transport.GetProperty("command").GetString() is not string path ||
                !Path.IsPathFullyQualified(path) ||
                !string.Equals(Path.GetFileName(path),CodexSetup.FileName,StringComparison.OrdinalIgnoreCase) ||
                transport.GetProperty("args").GetArrayLength()!=0) return Conflict;
            // Keep working manual registrations in place. Repair a moved reader.
            return File.Exists(path) ? AlreadyAdded : null;
        }

        var saved=await Get();
        if(saved.HasValue) return saved.Value;
        var added=await run(["mcp","add","simplefans","--",reader]);
        if(added.Code!=0) return Failed;
        return await Get()==AlreadyAdded ? Added : Failed;
    }
}
