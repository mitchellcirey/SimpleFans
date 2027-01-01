namespace SimpleFans;

// The one-time setup channel returns a single status byte. It is independent
// of the read-only temperature feed and carries no commands or configuration.
internal enum CodexSetupResult : byte
{
    Failed, Added, AlreadyAdded, CodexMissing, Disabled, Conflict, Elevated, TimedOut, InvalidConfig
}

internal static class CodexSetup
{
    internal const string FileName="SimpleFans.Codex.exe";
    internal static string Pipe(Guid id)=>"SimpleFans.Codex.Setup."+id.ToString("N");
}
