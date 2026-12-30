using System.Runtime.InteropServices;
using System.Windows;

namespace SimpleFans;

public partial class MainWindow
{
    private bool _showWidget=true,_widgetBackground,_widgetReady;
    private TemperatureWidget? _widget;

    private void WidgetClicked(object sender,RoutedEventArgs e)
    {
        _showWidget=WidgetSwitch.IsChecked==true;
        _widgetBackground=WidgetBackgroundSwitch.IsChecked==true;
        SaveAppearance();
        RefreshWidget();
    }
    private void CloseWidget()
    {
        var widget=_widget;
        _widget=null;
        try { widget?.Close(); }
        catch(InvalidOperationException) { } // Windows may already be shutting down.
        catch(ExternalException) { }
    }
    private void RefreshWidget()
    {
        if(_readOnlyPreview || !_widgetReady || _closing || Program.Ending) return;
        if(!_showWidget)
        {
            if(_widget!=null) CloseWidget();
            return;
        }
        try
        {
            if(_widget==null)
            {
                var widget=_widget=new TemperatureWidget();
                widget.Closed+=(_,_)=>{ if(_widget==widget) _widget=null; };
            }
            bool waiting=_asleep || (!_received && Progress.Visibility==Visibility.Visible) ||
                (_received && _link==null);
            bool lost=_received && (_stale || Environment.TickCount64-_lastReport>3500);
            bool live=_received && !waiting && !lost;
            _widget.Strip.Update(live ? _lastTemperatures : [],_useFahrenheit,_dark,_widgetBackground,
                waiting ? "Checking…" : lost ? "Readings lost" : "No readings");
            if(!_widget.IsVisible) _widget.Show();
        }
        catch(Exception e) when(e is ExternalException or InvalidOperationException)
        {
            // A window error should never interrupt fan controls or cause a retry every second.
            CloseWidget();
            WidgetSwitch.IsChecked=_showWidget=false;
        }
    }
}
