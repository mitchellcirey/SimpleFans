using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SimpleFans;

public partial class MainWindow
{
    private bool _dark=true,_savePreferences,_received;
    private Snapshot? _snapshot;
    private string _healthColor="TextDim";

    private void PrepareDashboard(bool preview,bool updates)
    {
        if(!preview && updates) (_dark,_useFahrenheit,_showWidget,_widgetOptions)=Appearance.Load();
        PrepareWidget();
        VersionLabel.Text="Version "+ReleaseClient.Current;
        Fahrenheit.IsChecked=_useFahrenheit;
        Celsius.IsChecked=!_useFahrenheit;
        HomeNav.IsChecked=true;
        (_dark ? DarkChoice : LightChoice).IsChecked=true;
        if(!preview)
        {
            var space=SystemParameters.WorkArea;
            Width=Math.Min(Width,Math.Max(380,space.Width-20));
            Body.Height=Math.Min(Body.Height,Math.Max(280,space.Height-30));
            Pages.SizeChanged+=(_,_)=>AdjustColumns();
        }
        _savePreferences=!preview && updates;
    }
    private void AdjustColumns()
    {
        int columns=_rows.Count<2 || Pages.ActualWidth is >0 and <450 ? 1 : 2;
        if(Rows.Columns!=columns) Rows.Columns=columns;
    }
    private void ThemeChanged(object sender,RoutedEventArgs e)
    {
        _dark=sender==DarkChoice;
        Appearance.Apply(Body.Resources,_dark);
        Background=(Brush)Body.Resources["Canvas"];
        GoldLogo.Visibility=_dark ? Visibility.Visible : Visibility.Collapsed;
        BlueLogo.Visibility=_dark ? Visibility.Collapsed : Visibility.Visible;
        ThemeSymbol.Data=_dark ? UiGlyphs.Moon : UiGlyphs.Sun;
        _tray?.SetDark(_dark);
        RefreshWidget();
        SaveAppearance();
    }
    private void SaveAppearance()
    {
        if(_savePreferences) Appearance.Save(_dark,_useFahrenheit,_showWidget,_widgetOptions);
    }
    private void MinimizeClick(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    private void CloseClick(object sender,RoutedEventArgs e)=>Close();
    private void Navigate(object sender,RoutedEventArgs e)
    {
        HomePage.Visibility=sender==HomeNav ? Visibility.Visible : Visibility.Collapsed;
        OtherPanel.Visibility=sender==OtherNav ? Visibility.Visible : Visibility.Collapsed;
        Editor.Visibility=sender==WidgetNav ? Visibility.Visible : Visibility.Collapsed;
        if(sender==WidgetNav) RefreshWidget();
        else EndWidgetMove();
        SettingsPage.Visibility=sender==SettingsNav ? Visibility.Visible : Visibility.Collapsed;
        if(sender==SettingsNav) RefreshStartup();
        NotesPage.Visibility=sender==NotesNav ? Visibility.Visible : Visibility.Collapsed;
        if(sender==NotesNav) OpenPatchNotes();
        Scroll.ScrollToTop();
    }
    private void RefreshStartup()
    {
        bool? enabled=_readOnlyPreview ? true : WindowsStartup.Current();
        LaunchSwitch.IsEnabled=enabled!=null;
        LaunchSwitch.IsChecked=enabled==true;
        StartupInfo.Text=enabled switch
        {
            null=>"Run SetUpSimpleFans.exe to use this.",
            true=>"Starts in the tray on Auto.",
            false=>"Open Simple Fans yourself."
        };
    }
    private void StartupClicked(object sender,RoutedEventArgs e)
    {
        if(_readOnlyPreview || !LaunchSwitch.IsEnabled) return;
        bool wanted=LaunchSwitch.IsChecked==true;
        if(WindowsStartup.Current(wanted)!=wanted)
            MessageBox.Show(this,"Windows couldn’t change the startup setting.","Simple Fans",
                MessageBoxButton.OK,MessageBoxImage.Warning);
        RefreshStartup();
    }
    private void RefreshUpdateButton()
    {
        if(_closing || _tray==null) return;
        CheckUpdate.Content=_tray.UpdateCaption;
        CheckUpdate.IsEnabled=!_tray.IsChecking;
    }
    private async void UpdateClick(object sender,RoutedEventArgs e)
    {
        if(!_closing && _tray!=null) await _tray.CheckNow();
    }
    private void Health(string state,string brush,string detail="")
    {
        if(HealthText.Text!=state) HealthText.Text=state;
        if(_healthColor!=brush)
        {
            _healthColor=brush;
            HealthDot.SetResourceReference(Shape.FillProperty,brush);
            HealthText.SetResourceReference(TextBlock.ForegroundProperty,brush);
        }
        if(HealthPart.Text!=detail)
        {
            HealthPart.Text=detail;
            HealthPart.Visibility=detail.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    private void RefreshHealth()
    {
        if(_snapshot is not {} s || _stale || _asleep) return;
        var high=_lastTemperatures.MaxBy(t=>(t.Level,t.Celsius));
        if(high?.Level is Heat.Warm or Heat.Hot)
        {
            bool hot=high.Level==Heat.Hot;
            Health(hot ? "Hot" : "Warm",hot ? "HotText" : "WarmText",
                high.Name+"\n"+high.Value(_useFahrenheit));
        }
        else if(s.Fans.Any(f=>f.Extra)) Health("Cooling","WarmText");
        else if(s.Message!=null || s.Fans.Length==0 || s.Fans.Any(f=>!f.Ready))
            Health("Check fans","WarmText");
        else if(high==null || high.Level==Heat.Missing) Health("Fans only","TextDim");
        else Health("Live","Good");
    }
    private void WaitForData(bool scanning)
    {
        _received=false;
        _snapshot=null;
        Readings.Visibility=Visibility.Collapsed;
        Scanning.Visibility=Visibility.Visible;
        Progress.Visibility=scanning ? Visibility.Visible : Visibility.Collapsed;
        ScanText.Text=scanning ? "Finding fans…" : "No readings";
        Health(scanning ? "Checking…" : "Check fans",scanning ? "TextDim" : "WarmText");
        ShowConnections([],0);
        _widgetReady=true;
        RefreshWidget();
    }
}
