using System.IO;

namespace SimpleFans;

// Resolve only the selected app's user profile. Never write project settings,
// and never create a profile for an app the user hasn't opened.
internal sealed record AiProfiles(string Home,string Roaming,string Local,string? ClaudeDir=null,string? GeminiHome=null)
{
    internal static AiProfiles Current()=>new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"),
        Environment.GetEnvironmentVariable("GEMINI_CLI_HOME"));

    private static string Root(string? path)
    {
        if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("Missing user folder.");
        return Path.GetFullPath(path);
    }
    private static string? InProfile(string folder,string filename)=>
        Directory.Exists(folder) ? Path.Combine(folder,filename) : null;

    internal string? Config(AiApp app)
    {
        string home=Root(Home);
        switch(app)
        {
            case AiApp.ClaudeDesktop:
                const string file="claude_desktop_config.json";
                var folders=new List<string>{Path.Combine(Root(Roaming),"Claude")};
                string packages=Path.Combine(Root(Local),"Packages");
                if(Directory.Exists(packages))
                    foreach(var package in Directory.EnumerateDirectories(packages,"Claude_*"))
                        folders.Add(Path.Combine(package,"LocalCache","Roaming","Claude"));
                var active=folders.Where(Directory.Exists).ToArray();
                var saved=active.Where(f=>File.Exists(Path.Combine(f,file))).ToArray();
                if(saved.Length>0) active=saved;
                if(active.Length>1) throw new InvalidDataException("Multiple Claude Desktop profiles.");
                return active.Length==0 ? null : Path.Combine(active[0],file);

            case AiApp.ClaudeCode:
                if(!string.IsNullOrWhiteSpace(ClaudeDir)) return InProfile(Root(ClaudeDir),".claude.json");
                var config=Path.Combine(home,".claude.json");
                return File.Exists(config) || Directory.Exists(Path.Combine(home,".claude")) ? config : null;

            case AiApp.Antigravity:
                return InProfile(Path.Combine(home,".gemini","config"),"mcp_config.json");

            case AiApp.GeminiCli:
                return InProfile(Path.Combine(string.IsNullOrWhiteSpace(GeminiHome) ? home : Root(GeminiHome),
                    ".gemini"),"settings.json");

            case AiApp.GrokBuild:
                // Grok Build and Cursor share this global file. Grok's terminal
                // also loads it unless the user has switched off compatibility.
                string shared=Path.Combine(home,".cursor");
                if(!Directory.Exists(shared) && !Directory.Exists(Path.Combine(home,".grok")) &&
                    !Directory.Exists(Path.Combine(Root(Roaming),"Cursor"))) return null;
                return Path.Combine(shared,"mcp.json");

            default: throw new ArgumentOutOfRangeException(nameof(app));
        }
    }
}
