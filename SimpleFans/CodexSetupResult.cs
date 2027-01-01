namespace SimpleFans;

// The one-time setup channel returns a single status byte. It is independent
// of the read-only temperature feed and carries no commands or configuration.
internal enum CodexSetupResult : byte
{
    Failed, Added, AlreadyAdded, CodexMissing, Disabled, Conflict, Elevated, TimedOut, InvalidConfig,
    ProfileMissing, ProfileBusy
}

// These keys are saved in settings and passed to the bundled reader. Keep
// them stable even when the product's display name changes.
internal enum AiApp { Codex, ClaudeDesktop, ClaudeCode, Antigravity, GeminiCli, GrokBuild }

internal static class CodexSetup
{
    internal const string FileName="SimpleFans.Codex.exe";
    internal static string Pipe(Guid id)=>"SimpleFans.Codex.Setup."+id.ToString("N");

    internal static string Label(this AiApp app)=>app switch
    {
        AiApp.Codex=>"Codex",
        AiApp.ClaudeDesktop=>"Claude Desktop",
        AiApp.ClaudeCode=>"Claude Code",
        AiApp.Antigravity=>"Google Antigravity",
        AiApp.GeminiCli=>"Gemini CLI",
        AiApp.GrokBuild=>"Grok Build / Cursor",
        _=>throw new ArgumentOutOfRangeException(nameof(app))
    };

    internal static bool TryApp(string name,out AiApp app)=>
        Enum.TryParse(name,out app) && Enum.IsDefined(app) && app.ToString()==name;

    internal static string[] ReaderArgs(this AiApp app)=>app==AiApp.Codex ? [] : ["--app",app.ToString()];
}
