using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace SimpleFans;

internal static partial class TestRunner
{
    private static async Task CodexTests()
    {
        string name="SimpleFans.Test."+Guid.NewGuid().ToString("N");
        using var server=new TemperatureShare(name);
        int calls=0;
        Task<TemperatureReport> Read() { calls++; return Reader.Read(name); }
        async Task<JsonElement> Send(string line)
        {
            var response=await CodexServer.Reply(line,Read);
            using var doc=JsonDocument.Parse(response ?? throw new InvalidDataException("MCP reply expected."));
            return doc.RootElement.Clone();
        }
        const string request="""{"jsonrpc":"2.0","method":"tools/call","id":4,"params":{"name":"read_temperatures","arguments":{}}}""";
        var init=await Send("""{"jsonrpc":"2.0","id":"one","method":"initialize","params":{"protocolVersion":"2025-06-18"}}""");
        Test(init.GetProperty("result").GetProperty("protocolVersion").GetString()=="2025-06-18" &&
            init.GetProperty("id").GetString()=="one","Negotiates MCP and preserves IDs");
        Test(await CodexServer.Reply("""{"jsonrpc":"2.0","method":"notifications/initialized"}""",Read)==null,"Notifications stay silent");
        var tools=(await Send("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""")).GetProperty("result").GetProperty("tools");
        Test(tools.GetArrayLength()==1 && tools[0].GetProperty("name").GetString()=="read_temperatures" &&
            tools[0].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean(),"One read-only tool");
        Test((await Send(request.Replace("read_temperatures","set_speed"))).GetProperty("error").GetProperty("code").GetInt32()==-32602 &&
            (await Send(request.Replace("\"arguments\":{}","\"arguments\":{\"speed\":60}"))).TryGetProperty("error",out _) &&
            calls==0,"Control requests and extra arguments are rejected before opening a pipe");
        Test((await Send("not-json")).GetProperty("error").GetProperty("code").GetInt32()==-32700 &&
            (await Send("""{"jsonrpc":"2.0","id":3,"method":"ping"}""")).TryGetProperty("result",out _),"Invalid input leaves the server usable");
        async Task<bool> Missing()
        {
            var result=(await Send(request)).GetProperty("result");
            if(!result.GetProperty("isError").GetBoolean() || result.TryGetProperty("structuredContent",out _) ||
                !result.GetProperty("content")[0].GetProperty("text").GetString()!.Contains("no fresh"))
                throw new InvalidDataException("Unexpected response while waiting for data. "+result.GetRawText());
            return true;
        }
        Test(await Missing() && !server.HasDelivered,"Startup reports no fresh sample");
        Temperature[] sample=[new("cpu","Processor",Part.Processor,60),new("gpu","Graphics",Part.Graphics,76),
            new("ssd","Drive",Part.Drive,66),new("missing","Missing",Part.Cores,null),new("nan","NaN",Part.Board,float.NaN)];
        server.Publish(TemperatureShare.Snapshot(sample,Environment.TickCount64));
        var response=(await Send(request)).GetProperty("result");
        Test(!response.GetProperty("isError").GetBoolean() && server.HasDelivered,
            "Only a successful delivery clears the reopen instruction");
        var readings=response.GetProperty("structuredContent").GetProperty("readings");
        Test(readings.GetArrayLength()==3 && readings[0].GetProperty("celsius").GetDouble()==60 &&
            readings[0].GetProperty("fahrenheit").GetDouble()==140 && readings[1].GetProperty("status").GetString()=="Warm" &&
            readings[2].GetProperty("status").GetString()=="Hot","Reports both units and dashboard warnings, skipping invalid temperatures");
        Test(readings[0].EnumerateObject().Select(p=>p.Name).Order().SequenceEqual(new[]{"celsius","fahrenheit","name","status"}),
            "No controller IDs, names from the widget or fan commands leave the dashboard");
        server.Publish(TemperatureShare.Snapshot(sample,Environment.TickCount64-3600));
        Test(await Missing(),"Rejects stale reports");
        server.Publish(TemperatureShare.Snapshot(sample,Environment.TickCount64+50000));
        Test(await Missing(),"Rejects a future sample");
        server.Publish(TemperatureShare.Snapshot(sample,Environment.TickCount64));
        server.Clear();
        Test(await Missing(),"Clearing on sleep or disconnect stops data immediately");
        server.Publish(TemperatureShare.Snapshot(sample,Environment.TickCount64));
        for(int i=0;i<5;i++) await Read();
        Test(calls>=10,"Repeated connections work");
        using(var client=new NamedPipeClientStream(".",name,PipeDirection.Out))
        {
            bool refused=false;
            try { await client.ConnectAsync(300); }
            catch(UnauthorizedAccessException) { refused=true; }
            catch(TimeoutException) { refused=true; }
            Test(refused,"A writer cannot open the outbound-only pipe");
        }
        server.Dispose();
        await server.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        bool absent=false;
        try { await Read(); } catch(TimeoutException) { absent=true; }
        Test(absent,"No reader can retrieve temperatures after sharing is disabled");
    }
}
