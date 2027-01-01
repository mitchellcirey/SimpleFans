using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using static SimpleFans.CodexSetupResult;

namespace SimpleFans;

internal static partial class TestRunner
{
    private static async Task AiConnectionTests()
    {
        var root=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"SF MCP Δ "+Guid.NewGuid().ToString("N")));
        try
        {
            var source=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","Codex",CodexSetup.FileName));
            var reader=Path.Combine(root.FullName,CodexSetup.FileName);
            File.Copy(source,reader);
            var profiles=new AiProfiles(root.FullName,Path.Combine(root.FullName,"Roaming"),Path.Combine(root.FullName,"Local"));
            var paths=new Dictionary<AiApp,string>
            {
                [AiApp.ClaudeDesktop]=Path.Combine(profiles.Roaming,"Claude","claude_desktop_config.json"),
                [AiApp.ClaudeCode]=Path.Combine(profiles.Home,".claude.json"),
                [AiApp.Antigravity]=Path.Combine(profiles.Home,".gemini","config","mcp_config.json"),
                [AiApp.GeminiCli]=Path.Combine(profiles.Home,".gemini","settings.json"),
                [AiApp.GrokBuild]=Path.Combine(profiles.Home,".cursor","mcp.json")
            };
            var clients=Enum.GetValues<AiApp>();
            Test(clients.Select(TemperatureReport.PipeFor).Distinct().Count()==6 &&
                TemperatureReport.PipeFor(AiApp.Codex)==TemperatureReport.PipeName &&
                clients.All(a=>CodexSetup.TryApp(a.ToString(),out var parsed) && a==parsed) &&
                !CodexSetup.TryApp("1",out _) && !CodexSetup.TryApp("Other",out _),
                "Only the six known app keys can select feeds and Codex keeps the existing address");
            Test(paths.Keys.All(a=>AiRegistration.Add(a,reader,profiles,default)==ProfileMissing) &&
                !Directory.EnumerateDirectories(root.FullName).Any(),"Missing profiles are never created");

            Directory.CreateDirectory(Path.Combine(profiles.Home,".claude"));
            Directory.CreateDirectory(Path.Combine(profiles.Home,".grok"));
            Directory.CreateDirectory(Path.Combine(profiles.Home,".gemini","config"));
            Directory.CreateDirectory(Path.Combine(profiles.Roaming,"Claude"));
            foreach(var (app,path) in paths)
            {
                CodexSetupResult Add()=>AiRegistration.Add(app,reader,profiles,default);
                Test(profiles.Config(app)==path && Add()==Added,$"{app} creates the correct user settings entry");
                var bytes=File.ReadAllBytes(path);
                using(var config=JsonDocument.Parse(bytes))
                {
                    var entry=config.RootElement.GetProperty("mcpServers").GetProperty("simplefans");
                    string exe=entry.GetProperty("command").GetString()!;
                    string[] args=entry.GetProperty("args").EnumerateArray().Select(arg=>arg.GetString()!).ToArray();
                    Test(exe==reader && args.SequenceEqual(["--app",app.ToString()]) &&
                        !entry.TryGetProperty("trust",out _) && !entry.TryGetProperty("url",out _) &&
                        (app is not (AiApp.ClaudeCode or AiApp.GrokBuild) || entry.GetProperty("type").GetString()=="stdio"),
                        $"{app} uses a local command with its own arguments and no approval bypass");
                    await ReaderStartup(exe,args,app);
                }
                Test(Add()==AlreadyAdded && bytes.SequenceEqual(File.ReadAllBytes(path)),
                    $"{app} reconnects without a second entry or rewriting the file");
            }
            await ReaderStartup(reader,[],AiApp.Codex);
            SettingsSafety(profiles,reader,paths[AiApp.GeminiCli]);
            var packaged=Path.Combine(profiles.Local,"Packages","Claude_test","LocalCache","Roaming","Claude");
            Directory.CreateDirectory(packaged);
            var desktop=profiles with {Roaming=Path.Combine(root.FullName,"other")};
            Test(desktop.Config(AiApp.ClaudeDesktop)==Path.Combine(packaged,"claude_desktop_config.json"),
                "Desktop setup finds a packaged Claude profile");
            var custom=profiles with {ClaudeDir=packaged,GeminiHome=packaged};
            Directory.CreateDirectory(Path.Combine(packaged,".gemini"));
            Test(custom.Config(AiApp.ClaudeCode)==Path.Combine(packaged,".claude.json") &&
                custom.Config(AiApp.GeminiCli)==Path.Combine(packaged,".gemini","settings.json"),
                "Custom Claude Code and Gemini CLI locations stay within the selected profiles");
            await IndependentShares();
        }
        finally { root.Delete(true); }
    }

    private static void SettingsSafety(AiProfiles profiles,string reader,string path)
    {
        CodexSetupResult Add()=>AiRegistration.Add(AiApp.GeminiCli,reader,profiles,default);
        var original="{\r\n  // Preserve this comment\r\n  \"other\": {\"mcpServers\":{\"simplefans\":4}},\r\n"+
            "  \"mcpServers\": {\"other\": {\"env\": {\"COUNTER\":1.2300},\"command\":\"other\"},},\r\n  \"label\":\"東京\",\r\n}";
        File.WriteAllText(path,original,new UTF8Encoding(true));
        Test(Add()==Added,"Adds beside existing commented settings with a trailing comma");
        var saved=File.ReadAllText(path);
        Test(File.ReadAllBytes(path).AsSpan().StartsWith(Encoding.UTF8.Preamble) &&
            saved.Contains("// Preserve this comment\r\n") && saved.Contains("\"COUNTER\":1.2300") &&
            saved.Contains("\"label\":\"東京\"") && saved.Contains("\"mcpServers\":{\"simplefans\":4}") &&
            saved.Contains("\"command\":\"other\"") && Add()==AlreadyAdded,
            "Comments, BOM, numbers, language, nested settings and other tools are preserved");
        File.WriteAllText(path,"{\"theme\":\"dark\",\"projects\":{\"simplefans\":1}}");
        Test(Add()==Added && File.ReadAllText(path).Contains("\"theme\":\"dark\",\"projects\":{\"simplefans\":1}"),
            "An existing file without a server section is extended in place");
        string healthy=File.ReadAllText(path);
        string command=JsonSerializer.Serialize(reader);
        string moved=healthy.Replace(command,JsonSerializer.Serialize(Path.Combine(profiles.Home,"missing",CodexSetup.FileName)));
        File.WriteAllText(path,moved);
        Test(moved!=healthy && Add()==Added && File.ReadAllText(path)==healthy,"Only the path of a moved reader is repaired");
        void Preserve(string data,CodexSetupResult expected,string reason)
        {
            File.WriteAllText(path,data);
            var status=Add();
            Test(status==expected && File.ReadAllText(path)==data,reason+" ("+status+")");
        }
        Preserve("{\"mcpServers\":",InvalidConfig,"Broken JSON is untouched");
        Preserve("{\"mcpServers\":{},\"mcpServers\":{}}",InvalidConfig,"Duplicate sections are untouched");
        Preserve("{\"mcpServers\":[]}",InvalidConfig,"An invalid server list is untouched");
        Preserve("{\"mcpServers\":{\"SimpleFans\":{}}}",Conflict,"A different name with the same spelling is preserved");
        Preserve("{\"mcpServers\":{\"simplefans\":{\"url\":\"https://example.org\"}}}",Conflict,"A different server is preserved");
        Preserve(healthy.Replace("--app","--other"),Conflict,"Custom commands are preserved");
        Preserve(healthy.Replace("GeminiCli","ClaudeCode"),Conflict,"Another client's selection cannot be taken over");
        Preserve(healthy.Replace("\"args\":","\"disabled\":true,\"args\":"),Disabled,"Disabled connections stay disabled");
        Preserve(healthy.Replace("\"args\":","\"excludeTools\":[\"read_temperatures\"],\"args\":"),Disabled,
            "A blocked tool stays disabled");
        Preserve(healthy.Replace("\"args\":","\"includeTools\":[\"another\"],\"args\":"),Disabled,
            "A tool allowlist is respected");
        Preserve("{\"mcp\":{\"excluded\":[\"simplefans\"]}}",Disabled,"A server denylist is respected");
        Preserve("{\"mcp\":{\"allowed\":[\"other\"]}}",Disabled,"A server allowlist is respected");
        File.WriteAllText(path,original);
        using(var locked=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Test(Add()==ProfileBusy,"Busy settings are never replaced");
        Test(File.ReadAllText(path)==original && !Directory.EnumerateFiles(Path.GetDirectoryName(path)!,".simplefans-*.tmp").Any(),
            "Setup leaves no spare settings files");
    }

    private static async Task ReaderStartup(string file,string[] args,AiApp app)
    {
        var job=new ProcessStartInfo(file) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
        };
        foreach(string arg in args) job.ArgumentList.Add(arg);
        using var child=Process.Start(job) ?? throw new IOException("Reader did not start.");
        async Task<JsonElement> Call(string json)
        {
            await child.StandardInput.WriteLineAsync(json);
            var line=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
            return JsonSerializer.Deserialize<JsonElement>(line ?? throw new IOException("No reader response."));
        }
        var hello=await Call("""{"jsonrpc":"2.0","method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}},"id":0}""");
        var modern=hello.GetProperty("result");
        Test(modern.GetProperty("supportedVersions")[0].GetString()=="2026-07-28" &&
            modern.GetProperty("_meta").GetProperty("io.modelcontextprotocol/serverInfo").GetProperty("name").GetString()=="simplefans",
            $"{app} starts the packaged reader and can discover its capabilities");
        var unknown=await Call("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"read_temperatures","_meta":{"io.modelcontextprotocol/protocolVersion":"1999-01-01"}}}""");
        Test(unknown.GetProperty("error").GetProperty("code").GetInt32()==-32022,
            $"{app} reports supported versions before attempting an incompatible request");
        var init=await Call("""{"jsonrpc":"2.0","id":2,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}""");
        await child.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        var list=await Call("""{"jsonrpc":"2.0","id":3,"method":"tools/list","params":{}}""");
        var tools=list.GetProperty("result").GetProperty("tools");
        Test(init.GetProperty("result").GetProperty("protocolVersion").GetString()=="2025-11-25" &&
            tools.GetArrayLength()==1 && tools[0].GetProperty("name").GetString()=="read_temperatures" &&
            tools[0].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean(),
            $"{app} also works with the earlier handshake and has one read-only tool");
        var blocked=await Call("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"set_speed","arguments":{}}}""");
        child.StandardInput.Close();
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
        Test(child.ExitCode==0 && blocked.GetProperty("error").GetProperty("code").GetInt32()==-32602,
            $"{app} rejects fan control and shuts down with its host");
    }

    private static async Task IndependentShares()
    {
        string prefix="SimpleFans.Test."+Guid.NewGuid().ToString("N")+".";
        string first=prefix+TemperatureReport.PipeFor(AiApp.GeminiCli);
        string second=prefix+TemperatureReport.PipeFor(AiApp.ClaudeDesktop);
        using var left=new TemperatureShare(first);
        using var right=new TemperatureShare(second);
        var sample=TemperatureShare.Snapshot([new("cpu","Processor",Part.Processor,57)],Environment.TickCount64);
        left.Publish(sample);
        right.Publish(sample);
        var reports=await Task.WhenAll(Reader.Read(first),Reader.Read(second));
        Test(reports.All(x=>x.Readings.Single().Celsius==57),"Two callers can read the same sample concurrently");
        left.Dispose();
        await left.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        bool stopped=false;
        try { await Reader.Read(first); } catch(TimeoutException) { stopped=true; }
        right.Publish(TemperatureShare.Snapshot([new("gpu","Graphics",Part.Graphics,50)],Environment.TickCount64));
        Test(stopped && (await Reader.Read(second)).Readings.Single().Celsius==50,
            "Switching off one feed leaves the other live and able to update");
    }
}
