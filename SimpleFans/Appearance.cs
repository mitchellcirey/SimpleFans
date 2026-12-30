using System.Globalization;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SimpleFans;

internal static class Appearance
{
    private const string SettingsKey=@"Software\SimpleFans\Appearance";

    public static void Apply(ResourceDictionary resources,bool dark)
    {
        void Set(string key,int night,int day)
        {
            int rgb=dark ? night : day;
            var brush=new SolidColorBrush(Color.FromRgb(
                (byte)(rgb>>16),(byte)((rgb>>8)&255),(byte)(rgb&255)));
            brush.Freeze();
            resources[key]=brush;
        }

        Set("Canvas",   0x1D1D1F,0xF4F7FB);
        Set("TopBar",   0x202022,0xFFFFFF);
        Set("Sidebar",  0x202022,0xF9FBFE);
        Set("Card",     0x252528,0xFFFFFF);
        Set("Line",     0x353538,0xDCE4EE);
        Set("TextMain", 0xF4F4F5,0x192637);
        Set("TextSoft", 0xC7C7CD,0x40536B);
        Set("TextDim",  0xA6A6AE,0x58697F);
        Set("Accent",   0xEDC043,0x1462CC);
        Set("OnAccent", 0x201B0E,0xFFFFFF);
        Set("ControlBg",0x19191C,0xEDF2F8);
        Set("Hover",    0x343437,0xE4ECF6);
        Set("Selected", 0x403725,0xDFECFF);
        Set("TrackBase",0x505055,0xCFD9E6);
        Set("Good",     0x66D9AB,0x087653);
        Set("GoodBg",   0x1C3931,0xE0F7EE);
        Set("WarmText", 0xFFC367,0x904706);
        Set("WarmBg",   0x443320,0xFFF1D9);
        Set("HotText",  0xFF8589,0xB42332);
        Set("HotBg",    0x48272D,0xFFE9EB);
    }

    public static (bool Dark,bool Fahrenheit,bool Widget,WidgetOptions Options) Load()
    {
        bool fahrenheit=!RegionInfo.CurrentRegion.IsMetric;
        try
        {
            using var settings=Registry.CurrentUser.OpenSubKey(SettingsKey);
            bool Read(string name,bool fallback)=>settings?.GetValue(name,null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) switch
            {
                0=>false,
                1=>true,
                _=>fallback
            };
            var json=settings?.GetValue("WidgetOptions",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            return (Read("Dark",true),Read("Fahrenheit",fahrenheit),Read("Widget",true),
                WidgetOptions.Load(json,Read("WidgetBackground",false)));
        }
        catch(Exception e) when(e is UnauthorizedAccessException or SecurityException or IOException)
        {
            return (true,fahrenheit,true,new());
        }
    }

    public static void Save(bool dark,bool fahrenheit,bool widget,WidgetOptions options)
    {
        try
        {
            using var settings=Registry.CurrentUser.CreateSubKey(SettingsKey);
            settings.SetValue("Dark",dark ? 1 : 0,RegistryValueKind.DWord);
            settings.SetValue("Fahrenheit",fahrenheit ? 1 : 0,RegistryValueKind.DWord);
            settings.SetValue("Widget",widget ? 1 : 0,RegistryValueKind.DWord);
            settings.SetValue("WidgetBackground",options.Filled ? 1 : 0,RegistryValueKind.DWord);
            settings.SetValue("WidgetOptions",options.Serialize(),RegistryValueKind.String);
        }
        catch(Exception e) when(e is UnauthorizedAccessException or SecurityException or IOException)
        {
            // Keep the current choices in memory if Windows won't save them.
        }
    }
}
