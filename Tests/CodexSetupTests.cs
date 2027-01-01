using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using static SimpleFans.CodexSetupResult;

namespace SimpleFans;

internal static partial class TestRunner
{
    // Exercise the same Windows desktop launch as the app, without changing
    // settings, installing anything or touching the real fan worker.
    private static int DesktopLaunchCheck(Guid id)
    {
        using var me=WindowsIdentity.GetCurrent();
        using var pipe=new NamedPipeClientStream(".",CodexSetup.Pipe(id),PipeDirection.Out,
            PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Anonymous);
        pipe.Connect(2500);
        pipe.WriteByte((byte)(new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator) ? Elevated : AlreadyAdded));
        return 0;
    }

    private static async Task CodexSetupTests()
    {
        var exe=Environment.ProcessPath ?? throw new InvalidOperationException();
        var status=await Task.Run(()=>CodexConnection.Request(id=>CodexConnection.OpenAsUser(exe,id)));
        Test(status==AlreadyAdded,"Windows opens setup as a normal user and returns its status ("+status+")");

        // Only this test group needs a real copy of Codex. Every CLI invocation
        // is confined to a new CODEX_HOME, including failure and retry cases.
        var reader=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","Codex",CodexSetup.FileName));
        Test(File.Exists(reader),"The bundled reader was built");
        var root=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"setup "+Guid.NewGuid().ToString("N")));
        try
        {
            string copy=Path.Combine(root.FullName,CodexSetup.FileName);
            File.Copy(reader,copy);
            string home=Directory.CreateDirectory(Path.Combine(root.FullName,"profile")).FullName;
            string config=Path.Combine(home,"config.toml");
            bool desktopInstalled=CodexCli.Desktop()!=null;
            if(desktopInstalled) Console.WriteLine("Testing desktop discovery with Codex removed from PATH.");
            var gemini=Directory.CreateDirectory(Path.Combine(root.FullName,"Gemini home",".gemini")).FullName;
            var claude=Directory.CreateDirectory(Path.Combine(root.FullName,"Claude home")).FullName;
            async Task<CodexSetupResult> Connect(AiApp app=AiApp.Codex)
            {
                Process? child=null;
                try
                {
                    var answer=await CodexConnection.Request(id=>
                    {
                        var start=new ProcessStartInfo(copy) {
                            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root.FullName,
                            ArgumentList={"--connect",id.ToString("N")}
                        };
                        if(app!=AiApp.Codex) start.ArgumentList.Add(app.ToString());
                        start.Environment["CODEX_HOME"]=home;
                        start.Environment["CLAUDE_CONFIG_DIR"]=claude;
                        start.Environment["GEMINI_CLI_HOME"]=Path.GetDirectoryName(gemini);
                        if(desktopInstalled) start.Environment["PATH"]=Environment.SystemDirectory;
                        child=Process.Start(start) ?? throw new IOException("Could not start the test reader.");
                    });
                    if(child==null || !child.WaitForExit(5000)) throw new TimeoutException("Setup did not finish.");
                    Test((answer is Added or AlreadyAdded)==(child.ExitCode==0),"Setup returned "+answer);
                    return answer;
                }
                finally { child?.Dispose(); }
            }

            const string keep="# Keep this comment\n[mcp_servers.other]\ncommand = 'keep-me'\n";
            File.WriteAllText(config,keep);
            Test(await Connect()==Added,"One click registers the real reader");
            string saved=File.ReadAllText(config);
            Test(saved.Contains("keep-me") && saved.Contains("# Keep this comment") &&
                saved.Contains("mcp_servers.simplefans") && saved.Replace(@"\\",@"\").Contains(copy),
                "A path with spaces is saved without changing other tools");
            Test(await Connect()==AlreadyAdded && File.ReadAllText(config)==saved,"A second click is a no-op");
            File.WriteAllText(config,$"[mcp_servers.simplefans]\ncommand = '{reader.Replace(@"\","/")}'\n");
            string previous=File.ReadAllText(config);
            Test(await Connect()==AlreadyAdded && File.ReadAllText(config)==previous,"A working manual connection is preserved");
            File.WriteAllText(config,previous+"enabled = false\n");
            Test(await Connect()==Disabled && File.ReadAllText(config)==previous+"enabled = false\n","A disabled entry remains disabled");
            string blocked=previous+"disabled_tools = ['read_temperatures']\n";
            File.WriteAllText(config,blocked);
            Test(await Connect()==Disabled && File.ReadAllText(config)==blocked,"Tool restrictions are respected");
            const string different="[mcp_servers.simplefans]\ncommand = 'some-other-tool'\n";
            File.WriteAllText(config,different);
            Test(await Connect()==Conflict && File.ReadAllText(config)==different,"An unrelated command is preserved");
            const string invalid="[mcp_servers.simplefans\n";
            File.WriteAllText(config,invalid);
            Test(await Connect()==InvalidConfig && File.ReadAllText(config)==invalid,"A broken config is never overwritten");
            File.WriteAllText(config,previous.Replace("SimpleFans.Codex.exe","missing/SimpleFans.Codex.exe"));
            Test(await Connect()==Added && !File.ReadAllText(config).Contains("missing/"),"A moved reader can be reconnected");
            string codexBefore=File.ReadAllText(config);
            foreach(var app in new[]{AiApp.ClaudeCode,AiApp.GeminiCli})
            {
                string target=app==AiApp.ClaudeCode ? Path.Combine(claude,".claude.json") : Path.Combine(gemini,"settings.json");
                Test(await Connect(app)==Added && File.Exists(target),
                    $"{app} setup reaches its temporary Windows user profile");
                var contents=File.ReadAllText(target);
                Test(contents.Contains(app.ToString()) && await Connect(app)==AlreadyAdded &&
                    File.ReadAllText(target)==contents && File.ReadAllText(config)==codexBefore,
                    $"{app} setup restarts without changing any other client");
            }
        }
        finally { root.Delete(true); }
    }
}
