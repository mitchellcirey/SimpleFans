using System.Diagnostics;

namespace SimpleFans;

// Only this temperature-only contract is shared with the unprivileged reader.
internal sealed record TemperatureValue(string Name,float Celsius,string Status)
{
    public double Fahrenheit=>Math.Round(Celsius*1.8+32,1,MidpointRounding.AwayFromZero);
}

internal sealed record TemperatureReport(long Tick,DateTimeOffset SampledAtUtc,TemperatureValue[] Readings)
{
    public const int MaxBytes=65536;
    public static string PipeName
    {
        get
        {
            using var self=Process.GetCurrentProcess();
            return "SimpleFans.Temperatures.v1."+self.SessionId;
        }
    }
    public bool Current(long now)=>Tick>=0 && Tick<=now && now-Tick<=3500;
}
