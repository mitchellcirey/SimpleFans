using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace SimpleFans;

internal static partial class TestRunner
{
    private static void ClickOption(ButtonBase button)=>button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void Choose(WidgetChoices control,int index)
    {
        control.Index=index;
        ClickOption((RadioButton)((UniformGrid)control.Child).Children[index]);
    }
    private static void WidgetPageTests(MainWindow w,FrameworkElement content)
    {
        w.WidgetNav.IsChecked=true;
        var edit=w.Editor;
        var strip=(WidgetStrip)edit.PreviewHost.Child;
        Picture(content,716,1,"widget-style");
        Test(edit.Visibility==Visibility.Visible && w.HomePage.Visibility==Visibility.Collapsed &&
            w.SettingsPage.Visibility==Visibility.Collapsed && strip.Summary.Contains("Processor") &&
            edit.SizeControl.Value==22 && w.Scroll.ScrollableHeight==0,
            "Widget page opens with a large live preview");
        edit.SizeControl.Value=32;
        Choose(edit.PickFont,2);
        Choose(edit.Layout,1);
        Choose(edit.Section,1);
        Choose(edit.Units,2);
        Choose(edit.Names,1);
        Test(strip.Summary.Contains("CPU") && strip.Summary.Contains("°C") && strip.Summary.Contains("GPU"),
            "Short names and a separate widget temperature unit work");
        Choose(edit.Selection,1);
        Picture(content,716,1,"widget-readings");
        DockPanel Row(int i)=>(DockPanel)edit.ReadingsList.Children[i];
        var alias=Row(0).Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
        alias.Text="Chip";
        Test(strip.Summary.StartsWith("Chip "),"A personal name changes the live widget");
        ClickOption(Row(0).Children.OfType<Button>().First());
        Test(strip.Summary.StartsWith("GPU "),"Changing the order changes the live widget");
        var first=(CheckBox)Row(0).Children[0];
        first.IsChecked=false;
        ClickOption(first);
        Test(strip.Summary.StartsWith("Chip ") && !strip.Summary.Contains("GPU"),"Only picked sensors are shown");
        Choose(edit.Section,2);
        edit.FillControl.Value=65;
        edit.SetColor(WidgetInk.Normal,0x95CAFF);
        edit.SetColor(WidgetInk.Background,0x101E39);
        Picture(content,716,1,"widget-colors");
        Test(w.WidgetBackgroundSwitch.IsChecked==true && strip.Background is SolidColorBrush b &&
            b.Color.B==0x39 && Math.Abs(b.Opacity-.65)<.001,"Background tint and opacity do not fade the text");
        edit.FillControl.Value=0;
        Test(w.WidgetBackgroundSwitch.IsChecked==false && strip.Background==Brushes.Transparent,"Zero opacity clears the fill");
        ClickOption(edit.Reset);
        Choose(edit.Section,0);
        Test(edit.SizeControl.Value==22 && edit.Selection.Index==0 && edit.Names.Index==0 &&
            edit.Layout.Index==0 && edit.FillControl.Value==0 && strip.Summary.Contains("Graphics"),
            "Reset restores the original widget");
        var p=new WidgetOptions { Size=39,Font=WidgetFont.Mono,Stacked=true,Filled=true,Opacity=40,
            Unit=WidgetUnit.Celsius,Border=false,Shadow=false,Fade=true,Pick=true,Sensors=["graphics","processor"],
            Labels=new() {["processor"]="Chip"}, Colors=new() {[WidgetInk.Normal]=0x128945},
            Position=new(Placement.Free,"Display 2",.35,.51) };
        string json=p.Serialize();
        Test(WidgetOptions.Load(json,false).Serialize()==json,"All widget choices including monitor and location survive restart");
        Test(WidgetOptions.Load(null,true).Filled && !WidgetOptions.Load(null,false).Filled &&
            WidgetOptions.Load("invalid",true).Opacity==100,"Existing background settings survive an upgrade");
        var broken=WidgetOptions.Load("""{"Position":null,"Sensors":null,"Size":-2,"Opacity":234,"Font":44}""",false);
        Test(broken.Size==16 && broken.Opacity==100 && broken.Position==new WidgetPosition() &&
            broken.Font==WidgetFont.Segoe && broken.Sensors.Length==0,"Invalid settings fall back to usable values");
        var work=new System.Drawing.Rectangle(-1600,-150,1600,900);
        var pos=TemperatureWidget.CapturePosition("Secondary",work,new(-1300,20,310,44));
        Test(TemperatureWidget.Anchor(pos,work,310,44,1)==(-1300,20) &&
            TemperatureWidget.Anchor(new(Placement.BottomRight),work,360,90,1)==(-372,648),
            "Free placement and corners honor a second screen with a negative origin");
        var offscreen=TemperatureWidget.CapturePosition("Secondary",work,new(-1760,990,390,82));
        Test(TemperatureWidget.Anchor(offscreen,work,390,82,1)==(-1600,668) &&
            TemperatureWidget.Anchor(pos,new(0,0,240,140),310,180,1)==(0,0),
            "Out of bounds drops and changed screen sizes stay reachable");
    }

    [DllImport("user32.dll",EntryPoint="SetWindowPos")]
    private static extern bool MoveTestWidget(nint h,nint after,int x,int y,int w,int height,uint flags);

    private static async Task CheckWidgetMove(MainWindow window,TemperatureWidget widget)
    {
        window.WidgetNav.IsChecked=true;
        var editor=window.Editor;
        var handle=new WindowInteropHelper(widget).Handle;
        ClickOption(editor.MoveButton);
        Test(widget.Moving && widget.IsHitTestVisible && (WidgetWindowLong(handle,-20)&0x20)==0 &&
            WidgetHitTest(handle,0x84,0,0)==1,"Move unlocks the widget for dragging");
        WidgetSystemParameters(0x30,0,out var area,0);
        int x=area.Left+85,y=area.Top+112;
        Test(MoveTestWidget(handle,0,x,y,0,0,0x15),"Move the simulated widget without moving the user's pointer");
        widget.FinishMove();
        await Task.Delay(180);
        Test(!widget.Moving && !widget.IsHitTestVisible && (WidgetWindowLong(handle,-20)&0x20)!=0 &&
            WidgetHitTest(handle,0x84,0,0)==-1 && WidgetWindowRect(handle,out var moved) &&
            Math.Abs(moved.Left-x)<=1 && Math.Abs(moved.Top-y)<=1,"Dropping saves the spot and restores click-through");
        ClickOption(editor.MoveButton);
        window.HomeNav.IsChecked=true;
        Test(!widget.Moving && (WidgetWindowLong(handle,-20)&0x20)!=0,"Leaving the editor cancels an unfinished move");
        window.WidgetNav.IsChecked=true;
        ClickOption((Button)editor.Corners.Children[2]);
        await Task.Delay(180);
        Test(WidgetWindowRect(handle,out var corner) && corner.Left-area.Left<45 && area.Bottom-corner.Bottom<45,
            "Bottom left snaps to the work area");
        ClickOption(editor.Reset);
        await Task.Delay(200);
        Test(WidgetWindowRect(handle,out var reset) && area.Right-reset.Right<45 && reset.Top<area.Top+220,
            "Reset gets the widget back to the default corner");
        window.HomeNav.IsChecked=true;
    }
}
