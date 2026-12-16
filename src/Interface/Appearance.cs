using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal enum Symbol { General, Keyboard, Pad, Driver, Pen, About, Logo, Power, Shield, Folder, Search, Update }

    // All geometry in the settings UI is measured from 96 dpi. Icons are drawn
    // from paths, so the sidebar does not rely on particular installed glyphs.
    internal static partial class SettingsTheme
    {
        internal static Color ColorOf(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }
        internal const TextFormatFlags Single = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        internal static int Unit(int dpi, int n) { return (int)Math.Round(n * dpi / 96.0); }

        internal static GraphicsPath Shape(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(1, Math.Min(2 * radius, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void Round(Graphics g, RectangleF bounds, float radius, Color fill, Color border)
        {
            if (bounds.Width < 2 || bounds.Height < 2) return;
            using (var path = Shape(bounds, radius))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                if (border.A > 0) using (var p = new Pen(border, Math.Max(1f, g.DpiX / 128f))) g.DrawPath(p, path);
            }
        }

        internal static void Glyph(Graphics g, Symbol icon, int x, int y, int side, Color? foreground = null)
        {
            if (side <= 0) return;
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(side/32f, side/32f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (icon == Symbol.Logo)
            {
                Round(g, new RectangleF(6,2,23,22), 3, ColorOf(0x77CDF7), Color.Transparent);
                using (var path=Shape(new RectangleF(2,7,25,22),3))
                using (var fill=new LinearGradientBrush(new Point(3,7), new Point(24,29),
                    ColorOf(0x0A91DA),ColorOf(0x1045A8))) g.FillPath(fill,path);
                using (var eye=new Pen(Color.White,1.65f))
                {
                    g.DrawBezier(eye,6,18,10,10,19,10,23,18);
                    g.DrawBezier(eye,6,18,10,26,19,26,23,18);
                }
                g.FillEllipse(Brushes.White,11.7f,15.2f,5.6f,5.6f);
                g.Restore(state);
                return;
            }
            // Monochrome line icons stay sharp even on systems without the
            // optional Segoe Fluent Icons font.
            g.TranslateTransform(16,16);
            g.ScaleTransform(1.28f,1.28f);
            g.TranslateTransform(-16,-16);
            using (var p = new Pen(foreground ?? Ink,1.55f))
            using (var solid = new SolidBrush(p.Color))
            {
                p.StartCap = p.EndCap = LineCap.Round; p.LineJoin=LineJoin.Round;
                switch (icon)
                {
                    case Symbol.General:
                        for (int i=0;i<8;i++)
                        {
                            var a = i*Math.PI/4;
                            float xx=(float)Math.Cos(a), yy=(float)Math.Sin(a);
                            g.DrawLine(p,16+8*xx,16+8*yy,16+10*xx,16+10*yy);
                        }
                        g.DrawEllipse(p,8,8,16,16); g.DrawEllipse(p,12.8f,12.8f,6.4f,6.4f); break;
                    case Symbol.Keyboard:
                        using(var path = Shape(new RectangleF(5,9,22,14),2.5f)) g.DrawPath(p,path);
                        for(int j=0;j<2;j++) for(int i=0;i<5;i++) g.FillRectangle(solid,8+i*3.55f,12+j*3.2f,1.9f,1.7f);
                        g.DrawLine(p,11,20,21,20);break;
                    case Symbol.Pad:
                        using(var path = Shape(new RectangleF(5,7.5f,22,17),3)) g.DrawPath(p,path);
                        g.DrawEllipse(p,12,12,8,8);g.FillEllipse(solid,14.7f,14.7f,2.6f,2.6f);break;
                    case Symbol.Driver:
                        for(int i=0;i<3;i++){
                            int h=10+i*6, xx=i==1?20:12;
                            g.DrawLine(p,7,h,xx-3,h);g.DrawLine(p,xx+3,h,25,h);g.DrawEllipse(p,xx-2.3f,h-2.3f,4.6f,4.6f);
                        }break;
                    case Symbol.Pen:
                        g.DrawPolygon(p,new[] {new Point(7,25),new Point(9,19),new Point(21,7),new Point(25,11),new Point(13,23)});
                        g.DrawLine(p,18,10,22,14);g.DrawLine(p,9,19,13,23); break;
                    case Symbol.About:
                        g.DrawEllipse(p,6,6,20,20);g.FillEllipse(solid,14.5f,10,3,3);
                        g.DrawLines(p,new[] {new Point(14,16),new Point(16,16),new Point(16,22)});g.DrawLine(p,14,22,18,22);break;
                    case Symbol.Power:
                        g.DrawArc(p,7,7,18,18,-58,296);g.DrawLine(p,16,5,16,15);break;
                    case Symbol.Shield:
                        g.DrawLines(p,new[] {new Point(7,9),new Point(16,6),new Point(25,9),new Point(24,18),new Point(21,23),new Point(16,26),new Point(11,23),new Point(8,18),new Point(7,9)});
                        g.DrawLines(p,new[] {new Point(12,16),new Point(15,19),new Point(20,13)});break;
                    case Symbol.Folder:
                        g.DrawPolygon(p,new[] {new Point(6,9),new Point(13,9),new Point(16,12),new Point(26,12),new Point(26,23),new Point(6,23)});break;
                    case Symbol.Update:
                        g.DrawArc(p,6,6,20,20,195,141);
                        g.DrawLines(p,new[] {new Point(25,5),new Point(25,12),new Point(18,12)});
                        g.DrawArc(p,6,6,20,20,15,141);
                        g.DrawLines(p,new[] {new Point(7,27),new Point(7,20),new Point(14,20)});
                        break;
                    case Symbol.Search:
                        g.DrawEllipse(p,7,7,13,13);g.DrawLine(p,19,19,25,25);break;
                }
            }
            g.Restore(state);
        }

        internal static Label Note(string text)
        {
            return new Label { Text=text, AutoSize=true, UseMnemonic=false, ForeColor=Muted };
        }

        internal static FlowLayoutPanel Actions(params Control[] buttons)
        {
            var row=new FlowLayoutPanel { AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, WrapContents=true, Margin=Padding.Empty };
            row.Controls.AddRange(buttons);
            return row;
        }

        // A host that pumps messages itself can leave a plain SynchronizationContext.
        // Capture the WinForms dispatcher for asynchronous work on a settings page.
        internal static void OnUi(Action start)
        {
            var current=System.Threading.SynchronizationContext.Current;
            if (current is WindowsFormsSynchronizationContext) { start(); return; }
            var ui=new WindowsFormsSynchronizationContext();
            System.Threading.SynchronizationContext.SetSynchronizationContext(ui);
            try { start(); }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(current); }
        }

        internal static void OpenDriver()
        {
            try
            {
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "https://github.com/vitoplantamura/MagicTrackpad2ForWindows/releases/tag/v2.3")
                    { UseShellExecute=true })) { }
            }
            catch (Exception e) { MessageBox.Show("无法打开驱动说明。" + e.Message, Program.ProductName); }
        }
    }

    internal sealed class DeviceLine : Control
    {
        private readonly Symbol symbol;
        private string description="", state="";
        private Color tone=SettingsTheme.Muted;
        internal string State {get{return state;} set{if(value==state)return;state=value;Invalidate();}}
        internal string Description {get{return description;} set{if(value==description)return;description=value;AccessibleDescription=value;Invalidate();}}
        internal Color Tone { get{return tone;} set{if(value==tone)return;tone=value;Invalidate();}}
        internal DeviceLine(Symbol kind)
        {
            symbol=kind;AutoSize=true;TabStop=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            AccessibleRole=AccessibleRole.StaticText;
        }
        private int D(int n){return Math.Max(1,(int)Math.Round(Font.Size*n/12.667));}
        public override Size GetPreferredSize(Size size){return new Size(D(150),D(55));}
        protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(BackColor);
            int size=D(symbol==Symbol.Logo ? 40 : 26); int x=size+D(15);
            SettingsTheme.Glyph(g,symbol,0,(Height-size)/2,size,SettingsTheme.Accent);
            using(var bold=new Font(Font,FontStyle.Bold))
            using(var small=new Font(Font.FontFamily,Font.Size*.91f,FontStyle.Regular,GraphicsUnit.Pixel))
            {
                int w=TextRenderer.MeasureText(g,state,small,Size.Empty,TextFormatFlags.NoPadding).Width+D(8);
                var right=new Rectangle(Width-w-D(1),D(5),w,D(21));
                using(var dot = new SolidBrush(tone))g.FillEllipse(dot,right.Left-D(11),right.Top+(right.Height-D(7))/2,D(7),D(7));
                TextRenderer.DrawText(g,state,small,right,tone,SettingsTheme.Single | TextFormatFlags.Right);
                TextRenderer.DrawText(g,Text,bold,new Rectangle(x,0,Math.Max(1,right.Left-x-D(19)),Height/2+D(3)),SettingsTheme.Ink,SettingsTheme.Single);
                TextRenderer.DrawText(g,description,small,new Rectangle(x,Height/2-D(2),Math.Max(1,Width-x),Height/2),
                    SettingsTheme.Muted,SettingsTheme.Single);
            }
        }
    }

    internal class SoftButton : Button
    {
        private bool over, down;
        internal bool Primary, Link, Destructive;
        internal SoftButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,true);
            AutoSize = true; AutoSizeMode=AutoSizeMode.GrowAndShrink;
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; Cursor=SystemPointer.Hand;
        }
        protected int D(int value) { return (int)Math.Round(value * (Font.Unit==GraphicsUnit.Pixel ? Font.Size/12.667 : Font.Height/18.0)); }
        public override Size GetPreferredSize(Size proposed)
        {
            var measured=TextRenderer.MeasureText(Text, Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            return new Size(measured.Width + D(28), Math.Max(measured.Height+D(8),D(29)));
        }
        protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){over=down=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){down=true;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(Parent==null?SettingsTheme.Canvas:Parent.BackColor);
            Color fill=!Enabled ? SettingsTheme.Soft : Primary ?
                SettingsTheme.Pick(down?0x3385CA:over?0x1674C6:0x0067C0,down?0x43A0D3:over?0x86D6FF:0x65C7FF):
                SettingsTheme.Pick(down?0xF2F2F2:over?0xF8F9FA:0xFFFFFF,down?0x2F3238:over?0x464A53:0x3A3D45);
            Color edge=Focused && ShowFocusCues ? SettingsTheme.Ink :
                Primary && Enabled?fill:SettingsTheme.Pick(0xD4D8DD,0x535862);
            if (Destructive && Enabled)
            {
                fill=SettingsTheme.ColorOf(down?0x841525:over?0xA71C30:0xBB2034);
                if(!Focused || !ShowFocusCues)edge=fill;
            }
            if (!Link || over || down)
            {
                var bounds=new RectangleF(1,1,Width-2.5f,Height-2.5f);
                SettingsTheme.Round(g,bounds,D(4),Link?SettingsTheme.Hover:fill,Link?Color.Transparent:edge);
                if(Enabled && !down && !Link)
                {
                    using(var shade=new Pen(Color.FromArgb(28,Color.Black),Math.Max(1,D(1))))
                        g.DrawLine(shade,D(5),Height-2,Width-D(5),Height-2);
                }
            }
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,!Enabled?SettingsTheme.Disabled:Destructive?Color.White:Primary?SettingsTheme.OnAccent:
                Link?SettingsTheme.Accent:SettingsTheme.Ink,SettingsTheme.Single|TextFormatFlags.HorizontalCenter);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4));
        }
    }

    internal sealed partial class PreferenceSwitch : CheckBox
    {
        internal Symbol? IconKind;
        private string detail = "";
        internal string Detail
        {
            get { return detail; }
            set {
                value=value??"";
                if(value==detail)return;
                bool changed=detail.Length==0 || value.Length==0;
                detail=value; AccessibleDescription=value;
                if(changed && Parent!=null)Parent.PerformLayout();
                Invalidate();
            }
        }
        internal PreferenceSwitch()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            Cursor=SystemPointer.Hand;AutoSize=true;UseMnemonic=false;BackColor=SettingsTheme.Surface;
        }
        private int D(int n){return Math.Max(1,(int)Math.Round(Font.Size*n/12.667));}
        public override Size GetPreferredSize(Size proposed)
        {
            return new Size(D(120),D(string.IsNullOrEmpty(detail)?32:49));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int left=0;
            if (IconKind.HasValue)
            {
                int side=D(21);
                SettingsTheme.Glyph(g,IconKind.Value,0,(Height-side)/2,side);
                left=side+D(16);
            }
            int sw=D(40), sh=D(20), x=Width-sw-D(3), y=(Height-sh)/2;
            int captionWidth=D(34);
            if (TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width > x-left-captionWidth-D(6))
                captionWidth=0;
            var box=new Rectangle(left,0,Math.Max(1,x-left-captionWidth-D(6)),Height);
            if(detail.Length>0)box.Height=Height/2+D(5);
            TextRenderer.DrawText(g,Text,Font,box,Enabled?SettingsTheme.Ink:SettingsTheme.Disabled,SettingsTheme.Single);
            if(detail.Length>0)
            {
                box.Y=Height/2-D(4);box.Height=Height-box.Y;
                using(var small=new Font(Font.FontFamily,Font.Size*.90f,FontStyle.Regular,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,detail,small,box,Enabled?SettingsTheme.Muted:SettingsTheme.Disabled,SettingsTheme.Single);
            }
            Color muted=Enabled?SettingsTheme.Muted:SettingsTheme.Disabled;
            if (captionWidth>0)
                TextRenderer.DrawText(g,Checked?"开":"关",Font,new Rectangle(x-captionWidth,0,captionWidth-D(10),Height),
                    muted,SettingsTheme.Single|TextFormatFlags.Right);
            DrawToggle(g,x,y,sw,sh,muted);
            if(Focused && ShowFocusCues)
                SettingsTheme.Round(g,new RectangleF(x-D(2),y-D(2),sw+D(4),sh+D(4)),sh/2f+D(2),Color.Transparent,SettingsTheme.Ink);
        }
    }
}
