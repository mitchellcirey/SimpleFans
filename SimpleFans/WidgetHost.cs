using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace SimpleFans;

public partial class MainWindow
{
    private bool _showWidget=true,_widgetReady;
    private WidgetOptions _widgetOptions=new();
    private TemperatureWidget? _widget;

    private void PrepareWidget()
    {
        SyncWidgetSettings();
        Editor.Edited+=settings=>{
            _widgetOptions=settings;
            WidgetBackgroundSwitch.IsChecked=settings.Filled;
            SaveAppearance();
            RefreshWidget();
        };
        Editor.ShowChanged+=enabled=>{
            _showWidget=enabled;
            SyncWidgetSettings();
            SaveAppearance();
            RefreshWidget();
        };
        Editor.MoveRequested+=active=>{
            if(!active) { EndWidgetMove(); return; }
            if(_widget==null || !_widget.IsVisible || !_showWidget) return;
            _widget.SetMoving(true);
            Editor.SetMoving(true);
        };
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape || _widget?.Moving!=true) return;
            EndWidgetMove();
            e.Handled=true;
        };
        IsVisibleChanged+=(_,_)=>{ if(!IsVisible) EndWidgetMove(); };
    }
    private void SyncWidgetSettings()
    {
        WidgetSwitch.IsChecked=_showWidget;
        WidgetBackgroundSwitch.IsChecked=_widgetOptions.Filled;
        Editor.LoadOptions(_widgetOptions,_showWidget);
    }
    private void CustomizeWidget(object sender,RoutedEventArgs e)=>WidgetNav.IsChecked=true;
    private void WidgetClicked(object sender,RoutedEventArgs e)
    {
        _showWidget=WidgetSwitch.IsChecked==true;
        _widgetOptions=_widgetOptions with {Filled=WidgetBackgroundSwitch.IsChecked==true};
        SyncWidgetSettings();
        SaveAppearance();
        RefreshWidget();
    }
    private void EndWidgetMove()
    {
        _widget?.SetMoving(false);
        Editor.SetMoving(false);
    }
    private void CloseWidget()
    {
        var widget=_widget;
        _widget=null;
        Editor.SetMoving(false);
        try { widget?.Close(); }
        catch(InvalidOperationException) { } // Windows may already be shutting down.
        catch(ExternalException) { }
    }
    private void RefreshWidget()
    {
        if(_closing || Program.Ending) return;
        try
        {
            bool waiting=_asleep || (!_received && Progress.Visibility==Visibility.Visible) ||
                (_received && _link==null && !_readOnlyPreview);
            bool lost=_received && (_stale || (!_readOnlyPreview && Environment.TickCount64-_lastReport>3500));
            bool fresh=_received && !waiting && !lost;
            var live=fresh ? _lastTemperatures : [];
            var fans=fresh ? _snapshot?.Fans ?? [] : [];
            string empty=waiting ? "Checking…" : lost ? "Readings lost" : "No readings";
            if(Editor.Visibility==Visibility.Visible) Editor.Preview(live,fans,_useFahrenheit,_dark,empty);
            if(_readOnlyPreview || !_widgetReady) return;
            if(!_showWidget)
            {
                if(_widget!=null) CloseWidget();
                return;
            }
            if(_widget==null)
            {
                var widget=_widget=new TemperatureWidget();
                widget.MoveEnded+=position=>{
                    EndWidgetMove();
                    if(position==null) return;
                    _widgetOptions=_widgetOptions with {Position=position};
                    SyncWidgetSettings();
                    SaveAppearance();
                };
                widget.Closed+=(_,_)=>{ if(_widget==widget) _widget=null; };
            }
            _widget.Configure(_widgetOptions);
            _widget.Strip.Update(live,_useFahrenheit,_dark,_widgetOptions,empty,fans);
            if(!_widget.IsVisible) _widget.Show();
        }
        catch(Exception e) when(e is ExternalException or InvalidOperationException)
        {
            // A window error must not interrupt the fan controls.
            CloseWidget();
            WidgetSwitch.IsChecked=_showWidget=false;
        }
    }
}
