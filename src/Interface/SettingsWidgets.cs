using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed class PressureMeter : Control
    {
        private int maximum=255;
        internal int Maximum
        {
            get { return maximum; }
            set { maximum=Math.Max(1,value); this.value=Math.Min(this.value,maximum); Invalidate(); }
        }
        private int value, threshold;
        internal int Threshold
        {
            get { return threshold; }
            set { if (threshold!=value) { threshold=value;Invalidate(); } }
        }
        internal int Value
        {
            get { return value; }
            set { int next=Math.Max(0,Math.Min(Maximum,value)); if (this.value!=next) { this.value=next;Invalidate(); } }
        }
        internal PressureMeter()
        {
            AccessibleName="妙控板压力与第二段门槛";
            AccessibleRole=AccessibleRole.ProgressBar;
            TabStop=false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float h=Height*.58f, y=(Height-h)/2f;
            SettingsTheme.Round(g,new RectangleF(0,y,Width,h),h/2,SettingsTheme.Line,Color.Transparent);
            if(value>0)
                SettingsTheme.Round(g,new RectangleF(0,y,Width*(float)value/Maximum,h),h/2,
                    value>=threshold ? SettingsTheme.Pick(0x004578,0x97E1FF) : SettingsTheme.Accent,Color.Transparent);
            if(threshold<=0)return;
            float x=Width*(float)Math.Min(Maximum,threshold)/Maximum;
            using(var p=new Pen(SettingsTheme.Ink,Math.Max(1,Height*.17f)))
                g.DrawLine(p,x,0,x,Height);
        }
    }

    internal sealed class SettingsMenuRenderer : ToolStripProfessionalRenderer
    {
        internal SettingsMenuRenderer() { RoundedEdges=false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(SettingsTheme.Surface);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using(var pen=new Pen(SettingsTheme.Line)) e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using(var pen=new Pen(SettingsTheme.Line))e.Graphics.DrawLine(pen,6,e.Item.Height/2,e.Item.Width-6,e.Item.Height/2);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float inset=Math.Max(2,g.DpiX/48f);
            SettingsTheme.Round(g,new RectangleF(inset,1,e.Item.Width-2*inset,e.Item.Height-2),inset*1.9f,SettingsTheme.Selection,Color.Transparent);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor=!e.Item.Enabled ? SettingsTheme.Disabled : SettingsTheme.Ink;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g=e.Graphics;
            var b=e.ImageRectangle;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using (var p=new Pen(SettingsTheme.Accent,Math.Max(1.65f,b.Width*.12f)))
            {
                p.LineJoin=LineJoin.Round;p.StartCap=p.EndCap=LineCap.Round;
                g.DrawLines(p,new[]{new PointF(b.X+b.Width*.16f,b.Y+b.Height*.5f),
                    new PointF(b.X+b.Width*.42f,b.Y+b.Height*.74f),new PointF(b.X+b.Width*.88f,b.Y+b.Height*.22f)});
            }
        }
    }
}
