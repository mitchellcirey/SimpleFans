using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using Forms=System.Windows.Forms;

namespace SimpleFans;

internal sealed partial class FanTray
{
    private DarkMenuRenderer? _darkMenu;

    internal void SetDark(bool dark)
    {
        _menu.Opening-=RefreshTrayStyle;
        if(dark) _menu.Opening+=RefreshTrayStyle;
        ApplyTrayStyle(dark);
    }

    // Windows can enter or leave high contrast while the app is in the tray.
    private void RefreshTrayStyle(object? sender,CancelEventArgs e)=>ApplyTrayStyle(true);
    private void ApplyTrayStyle(bool dark)
    {
        if(dark && !Forms.SystemInformation.HighContrast)
            _menu.Renderer=_darkMenu??=new DarkMenuRenderer();
        else
            _menu.RenderMode=Forms.ToolStripRenderMode.ManagerRenderMode;
    }

    private sealed class MenuColors : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground=>Color.FromArgb(36,36,38);
        public override Color ImageMarginGradientBegin=>ToolStripDropDownBackground;
        public override Color ImageMarginGradientMiddle=>ToolStripDropDownBackground;
        public override Color ImageMarginGradientEnd=>ToolStripDropDownBackground;
        public override Color MenuItemSelected=>Color.FromArgb(63,63,67);
        public override Color MenuBorder=>Color.FromArgb(74,74,79);
        public override Color SeparatorDark=>MenuBorder;
        public override Color SeparatorLight=>ToolStripDropDownBackground;
    }

    private sealed class DarkMenuRenderer() : Forms.ToolStripProfessionalRenderer(new MenuColors())
    {
        private static readonly Color Muted=Color.FromArgb(166,166,174);

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            // WinForms can fall back to the system highlight when hosted by WPF.
            if(!e.Item.Enabled || !e.Item.Selected) return;
            using var brush=new SolidBrush(ColorTable.MenuItemSelected);
            e.Graphics.FillRectangle(brush,1,0,e.Item.Width-2,e.Item.Height);
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            var color=e.Item.Enabled ? Color.FromArgb(244,244,245) : Muted;
            Forms.TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,color,e.TextFormat);
        }

        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            var r=e.ImageRectangle;
            float size=Math.Min(r.Width,r.Height);
            if(size<=0) return;
            float x=r.X+(r.Width-size)/2, y=r.Y+(r.Height-size)/2;
            using var pen=new Pen(e.Item.Enabled ? Color.FromArgb(237,192,67) : Muted,Math.Max(1.5f,size/8))
                {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
            var old=e.Graphics.SmoothingMode;
            try
            {
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(pen,new PointF[] {
                    new(x+size*.16f,y+size*.51f),new(x+size*.40f,y+size*.75f),new(x+size*.85f,y+size*.24f)
                });
            }
            finally { e.Graphics.SmoothingMode=old; }
        }
    }
}
