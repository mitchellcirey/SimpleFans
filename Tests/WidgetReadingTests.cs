namespace SimpleFans;

internal static partial class TestRunner
{
    private static void WidgetReadingTests()
    {
        static bool Shows(WidgetReading[] rows,Temperature sensor,bool fahrenheit=false) =>
            rows.Any(row=>row.Level==sensor.Level && row.Value==sensor.Value(fahrenheit) &&
                !string.IsNullOrWhiteSpace(row.Label));

        var cpu=new Temperature("processor","Processor",Part.Processor,61);
        var gpu=new Temperature("graphics","Graphics card",Part.Graphics,46);
        var drive=new Temperature("drive","Storage drive",Part.Drive,35);
        var cores=new Temperature("cores0","Processor cores",Part.Cores,76);
        var spot=new Temperature("hotspot","Graphics hot spot",Part.HotSpot,101);

        Temperature[] normal=[drive,gpu,cpu];
        var rows=WidgetReadings.Select(normal,false);
        Test(rows.Length==2 && rows[0].Label=="Processor" && rows[1].Label=="Graphics" &&
            Shows(rows,cpu) && Shows(rows,gpu),"Widget shows processor and graphics first");
        rows=WidgetReadings.Select(normal,true);
        Test(rows.Length==2 && Shows(rows,cpu,true) && Shows(rows,gpu,true),
            "Widget uses the same Fahrenheit readings as Home");

        Temperature[] invalid=[cpu with {Celsius=null},gpu with {Celsius=float.NaN},
            drive with {Celsius=float.PositiveInfinity},spot with {Celsius=float.NegativeInfinity}];
        Test(WidgetReadings.Select([],false).Length==0 && WidgetReadings.Select(invalid,true).Length==0,
            "Widget leaves out unavailable and invalid readings");
        rows=WidgetReadings.Select([..invalid,cores],false);
        Test(rows.Length==1 && Shows(rows,cores),"One usable sensor needs only one widget slot");

        rows=WidgetReadings.Select([gpu,spot,cpu,cores],false);
        Test(rows.Length==2 && Shows(rows,cores) && Shows(rows,spot),
            "Warm cores and a hot graphics sensor replace their normal main readings");
        rows=WidgetReadings.Select([cpu,cores],false);
        Test(rows.Length==1 && Shows(rows,cores),"Two processor readings share a single slot");

        var hotDrive=drive with {Celsius=66};
        rows=WidgetReadings.Select([cpu,gpu,hotDrive],false);
        Test(rows.Length==2 && Shows(rows,hotDrive),"A hot drive takes priority over normal readings");
        rows=WidgetReadings.Select([cpu,cores,gpu,spot,hotDrive],true);
        Test(rows.Length==2 && Shows(rows,spot,true) && Shows(rows,hotDrive,true),
            "Both hot parts stay visible ahead of warm and normal parts");
        var pick=new WidgetOptions {Pick=true,Sensors=["rpm.2","processor","fan.2","fan.100"]};
        FanView[] fans=[new(2,"PC fans",82,1200,65,45,100,true,true,null),
            new(100,"Graphics fans",0,0,null,30,100,true,false,null)];
        rows=WidgetReadings.Select(normal,false,pick,fans);
        Test(rows.Select(r=>r.Value).SequenceEqual(new[]{"1200 RPM","61°C","82%","0%"}),
            "Picked fan speeds are measured values, including a resting graphics fan");
        Test(WidgetReadings.Select([],false,pick,[]).Length==0 &&
            WidgetReadings.Select([],true,pick,[fans[0] with {Actual=null,Rpm=null}]).All(r=>r.Level==Heat.Missing),
            "Missing speed samples leave no stale values");
    }
}
