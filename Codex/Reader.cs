using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace SimpleFans;

internal static class Reader
{
    internal static async Task<TemperatureReport> Read(string pipeName)
    {
        using var limit=new CancellationTokenSource(2500);
        using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.In,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Anonymous);
        await pipe.ConnectAsync(1200,limit.Token);
        var buffer=new byte[TemperatureReport.MaxBytes+1];
        int size=0;
        while(size<buffer.Length)
        {
            int n=await pipe.ReadAsync(buffer.AsMemory(size),limit.Token);
            if(n==0) break;
            size+=n;
        }
        if(size==0 || size==buffer.Length) throw new InvalidDataException("Invalid temperature report size.");
        var data=JsonSerializer.Deserialize<TemperatureReport>(buffer.AsSpan(0,size));
        if(data==null || !data.Current(Environment.TickCount64) || data.Readings is not {Length:>0})
            throw new InvalidDataException("Simple Fans has no fresh temperatures. Wait for live readings.");
        if(data.Readings.Any(v=>v==null || v.Celsius is not (>=1 and <=130) ||
            v.Status is not ("Normal" or "Warm" or "Hot") || v.Name is not {Length:>0 and <=72} ||
            v.Name.Any(char.IsControl)))
            throw new InvalidDataException("Unexpected temperature reading from Simple Fans.");
        return data;
    }

    internal static string Describe(Exception error)=>error switch
    {
        TimeoutException or OperationCanceledException=>
            "Open Simple Fans 1.5 or later and turn on Settings > Codex. No live reading was received.",
        UnauthorizedAccessException=>"Run Codex and Simple Fans under the same Windows account.",
        InvalidDataException=>error.Message,
        JsonException=>"Simple Fans sent an unreadable temperature report.",
        _=>"Could not read Simple Fans temperatures. "+error.Message
    };

    internal static string Format(TemperatureReport report)=>string.Join("\n",
        report.Readings.Select(v=>FormattableString.Invariant($"{v.Name}  {v.Fahrenheit:0.#}°F / {v.Celsius:0.#}°C  {v.Status}")));
}
