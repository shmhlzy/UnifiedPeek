using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrackpadForceClick
{
    public enum ThemeMode { Light, Dark, FollowSystem }

    internal static partial class SettingsTheme
    {
        internal static bool Dark { get; private set; }
        internal static Color Canvas { get { return Pick(0xF3F5F8,0x202125); } }
        internal static Color Rail { get { return Pick(0xEDF2F8,0x191C21); } }
        internal static Color Surface { get { return Pick(0xFDFDFE,0x2C2E33); } }
        internal static Color Ink { get { return Pick(0x1A1A1A,0xF6F7FB); } }
        internal static Color Muted { get { return Pick(0x525961,0xC1C6CF); } }
        internal static Color Accent { get { return Pick(0x0067C0,0x65C7FF); } }
        internal static Color Line { get { return Pick(0xDFE3E8,0x41454D); } }
        internal static Color Soft { get { return Pick(0xF1F4F7,0x34373D); } }
        internal static Color Warning { get { return Pick(0x875200,0xFFCA71); } }
        internal static Color Good { get { return Pick(0x107C41,0x70DBA4); } }
        internal static Color Disabled { get { return Pick(0x85898D,0x949BA8); } }
        internal static Color Selection { get { return Pick(0xDDE6F0,0x344353); } }
        internal static Color Hover { get { return Pick(0xE5EBF2,0x383D45); } }
        internal static Color Error { get { return Pick(0xB22222,0xFF9CA6); } }
        internal static Color OnAccent { get { return Pick(0xFFFFFF,0x082234); } }
        internal static Color Pick(int light,int dark) { return ColorOf(Dark ? dark : light); }

        private static Color[] Palette()
        {
            return new[]{Canvas,Rail,Surface,Ink,Muted,Accent,Line,Soft,Warning,Good,Disabled,Selection,Hover,Error};
        }

        internal static bool SystemDark()
        {
            try
            {
                using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value=key==null?null:key.GetValue("AppsUseLightTheme");
                    return value is int && (int)value==0;
                }
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
            catch (System.IO.IOException) { return false; }
        }

        internal static bool Resolve(ThemeMode mode, bool darkApps)
        {
            return mode==ThemeMode.Dark || (mode==ThemeMode.FollowSystem && darkApps);
        }

        internal static void Apply(Form window, bool dark, ContextMenuStrip menu)
        {
            var before=Palette();
            Dark=dark;
            var after=Palette();
            ApplyForm(window,before,after);
            if(menu!=null)
            {
                menu.BackColor=Surface;
                menu.ForeColor=Ink;
                menu.Invalidate();
            }
            PreviewTheme.Refresh();
        }

        internal static void ApplyDialog(Form window)
        {
            var colors=Palette();
            ApplyForm(window,colors,colors);
        }

        private static void ApplyForm(Form form, Color[] before, Color[] after)
        {
            if(form.IsDisposed || form.Disposing)return;
            form.SuspendLayout();
            try { PaintTree(form,before,after); }
            finally { form.ResumeLayout(true); }
            foreach (Form owned in form.OwnedForms) ApplyForm(owned,before,after);
            form.Invalidate(true);
        }

        private static Color ConvertColor(Color value, Color[] from, Color[] to)
        {
            for(int i=0;i<from.Length;i++) if(value.ToArgb()==from[i].ToArgb())return to[i];
            if(value==SystemColors.GrayText)return Muted;
            if(value==SystemColors.ControlText || value==SystemColors.WindowText)return Ink;
            if(value==SystemColors.Window)return Surface;
            return value;
        }

        private static void PaintTree(Control root,Color[] from,Color[] to)
        {
            Color bg=ConvertColor(root.BackColor,from,to), fg=ConvertColor(root.ForeColor,from,to);
            if(root is TextBoxBase || root is NumericUpDown || root is ComboBox)
            {
                bg=Surface;
                fg=Ink;
            }
            if(root.BackColor!=bg)root.BackColor=bg;
            if(root.ForeColor!=fg)root.ForeColor=fg;
            var device=root as DeviceLine;
            if(device!=null)device.Tone=ConvertColor(device.Tone,from,to);
            if(root is Form || root is ComboBox || root is NumericUpDown || root is TextBoxBase ||
                (root is Panel && ((Panel)root).AutoScroll))
            {
                root.HandleCreated-=NativeHandleCreated;
                root.HandleCreated+=NativeHandleCreated;
                if(root.IsHandleCreated)NativeHandleCreated(root,EventArgs.Empty);
            }
            foreach(Control child in root.Controls)PaintTree(child,from,to);
        }

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr window,string theme,string classes);
        private static void NativeHandleCreated(object sender, EventArgs args)
        {
            var control=(Control)sender;
            if(!control.IsHandleCreated || control.IsDisposed || control.Disposing)return;
            if(control is Form)
            {
                if(!((Form)control).TopLevel)return;
                int value=Dark ? 1 : 0;
                if(DwmSetWindowAttribute(control.Handle,20,ref value,4)!=0)
                    DwmSetWindowAttribute(control.Handle,19,ref value,4);
            }
            else if(!SystemInformation.HighContrast)
                SetWindowTheme(control.Handle,Dark?"DarkMode_Explorer":"Explorer",null);
        }
    }

    internal sealed class ThemeSelector : TableLayoutPanel
    {
        private readonly ThemeOption[] choices=new ThemeOption[3];
        internal ThemeSelector(ThemeMode mode,Action<ThemeMode> changed)
        {
            Name="ThemeSelector";
            ColumnCount=3; RowCount=1;
            RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var names=new[]{"浅色","深色","跟随系统"};
            for(int i=0;i<choices.Length;i++)
            {
                var option=new ThemeOption((ThemeMode)i) {
                    Name="Theme"+(ThemeMode)i,Text=names[i],Checked=(int)mode==i,TabIndex=i
                };
                choices[i]=option;
                ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                Controls.Add(option,i,0);
                option.CheckedChanged+=delegate { if(option.Checked)changed(option.Mode); };
            }
        }
        internal void ScaleFor(int dpi)
        {
            Height=SettingsTheme.Unit(dpi,38);
            foreach(var choice in choices)
                choice.Margin=new Padding(SettingsTheme.Unit(dpi,2),0,SettingsTheme.Unit(dpi,2),0);
        }

        private sealed class ThemeOption : RadioButton
        {
            internal readonly ThemeMode Mode;
            private bool over;
            internal ThemeOption(ThemeMode mode)
            {
                Mode=mode; AutoSize=false; Dock=DockStyle.Fill; Cursor=SystemPointer.Hand;
                SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer,true);
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(SettingsTheme.Surface);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                float u=Height/38f;
                var ink=Checked?SettingsTheme.Accent:SettingsTheme.Ink;
                SettingsTheme.Round(g,new RectangleF(u,u,Width-2*u,Height-2*u),4*u,
                    Checked?SettingsTheme.Selection:over?SettingsTheme.Hover:SettingsTheme.Surface,
                    Focused && ShowFocusCues?SettingsTheme.Ink:Checked?SettingsTheme.Accent:SettingsTheme.Line);
                int textWidth=TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width;
                int x=Math.Max(1,(Width-textWidth-(int)(26*u))/2);
                var state=g.Save();
                g.TranslateTransform(x,Height*.5f);
                g.ScaleTransform(u,u);
                using(var p=new Pen(ink,1.45f))
                {
                    p.LineJoin=LineJoin.Round;
                    if(Mode==ThemeMode.Light)
                    {
                        g.DrawEllipse(p,4,-5,10,10);
                        for(int i=0;i<8;i++)
                        {
                            float a=(float)Math.Cos(i*Math.PI/4),b=(float)Math.Sin(i*Math.PI/4);
                            g.DrawLine(p,9+7*a,7*b,9+9*a,9*b);
                        }
                    }
                    else if(Mode==ThemeMode.Dark)
                    {
                        g.DrawBezier(p,7,-8,-3,-4,3,13,17,4);
                        g.DrawBezier(p,7,-8,5,-1,11,5,17,4);
                    }
                    else
                    {
                        g.DrawRectangle(p,1,-7,16,11);
                        g.DrawLine(p,9,4,9,7);g.DrawLine(p,5,7,13,7);
                    }
                }
                g.Restore(state);
                int left=x+(int)(26*u);
                TextRenderer.DrawText(g,Text,Font,new Rectangle(left,0,Math.Max(1,Width-left),Height),ink,SettingsTheme.Single);
            }
        }
    }
}
