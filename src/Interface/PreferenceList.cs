using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    // A single auto-sizing column keeps keyboard tab order and wrapping native.
    // Painted group boundaries follow actual child bounds, including hidden rows.
    internal sealed class PreferenceList : TableLayoutPanel
    {
        private readonly List<Control[]> groups = new List<Control[]>();
        private readonly List<Label> headings = new List<Label>();
        private readonly List<Control> plain = new List<Control>();
        private readonly Label title, introduction;
        private Font titleFont, sectionFont;
        private int dpi=96;
        internal PreferenceList(string caption, string description=null)
        {
            DoubleBuffered=true;
            SetStyle(ControlStyles.ResizeRedraw,true);
            GrowStyle=TableLayoutPanelGrowStyle.AddRows;
            AutoSize=true; AutoSizeMode=AutoSizeMode.GrowAndShrink; Dock=DockStyle.Top;
            ColumnCount=1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            BackColor=SettingsTheme.Canvas; ForeColor=SettingsTheme.Ink;
            title=SettingsTheme.Note(caption);title.ForeColor=SettingsTheme.Ink;title.Name="SectionTitle";
            AddSingle(title);
            if(!string.IsNullOrEmpty(description))
            {
                introduction=SettingsTheme.Note(description);
                AddSingle(introduction);
            }
        }
        private void AddSingle(Control item)
        {
            int i=RowCount++;
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            item.Anchor=AnchorStyles.Left|AnchorStyles.Right;
            if(item is Label){item.AutoSize=true; ((Label)item).UseMnemonic=false;}
            Controls.Add(item,0,i);
        }
        internal void Section(string caption)
        {
            var label=SettingsTheme.Note(caption);
            label.ForeColor=SettingsTheme.Ink;
            headings.Add(label);
            AddSingle(label);
        }
        internal void Plain(Control item)
        {
            plain.Add(item); AddSingle(item);
        }
        internal void Group(params Control[] rows)
        {
            groups.Add(rows);
            foreach(var c in rows)
            {
                c.BackColor=SettingsTheme.Surface;
                AddSingle(c);
            }
        }
        private int D(int n) {return SettingsTheme.Unit(dpi,n);}
        internal void ScaleFor(int value)
        {
            dpi = value > 0 ? value : 96;
            SuspendLayout();
            var oldTitle=titleFont;var oldSection=sectionFont;
            titleFont=new Font("Microsoft YaHei UI", 24f*dpi/96, FontStyle.Bold,GraphicsUnit.Pixel);
            sectionFont=new Font("Microsoft YaHei UI", 14f*dpi/96, FontStyle.Bold,GraphicsUnit.Pixel);
            title.Font=titleFont;
            title.Margin=new Padding(0,0,0,D(introduction==null?10:3));
            if(introduction!=null)introduction.Margin=new Padding(0,0,0,D(10));
            Padding=new Padding(D(24),D(20),D(26),D(18));
            foreach(var c in plain)c.Margin=new Padding(0,D(8),0,D(3));
            foreach(var h in headings){ h.Font=sectionFont; h.Margin=new Padding(D(2),D(11),0,D(6)); }
            foreach(var block in groups)
            {
                for(int i=0;i<block.Length;i++)
                {
                    var c=block[i];
                    bool separate = block.Length==1 && c is PreferenceSwitch;
                    int gap=c is PreferenceSwitch?3:4;
                    c.Margin=new Padding(D(16),D(i==0?(separate?10:9):gap),D(16),D(i==block.Length-1?(separate?11:10):gap));
                }
            }
            ResumeLayout(true);
            if(oldTitle!=null)oldTitle.Dispose();
            if(oldSection!=null)oldSection.Dispose();
            Invalidate();
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            foreach(var group in groups)
            {
                Control first=null,last=null;
                foreach(var c in group) if(c.Visible){ if(first==null)first=c; last=c; }
                if(first==null)continue;
                int top=first.Top-Math.Min(first.Margin.Top,D(8)), bottom=last.Bottom+Math.Min(last.Margin.Bottom,D(9));
                SettingsTheme.Round(g,new RectangleF(Padding.Left,top,Width-Padding.Horizontal-1,bottom-top),D(5),SettingsTheme.Surface,SettingsTheme.Line);
                Control previous=null;
                using(var line=new Pen(SettingsTheme.Line, Math.Max(1,dpi/120f)))
                foreach(var c in group)
                {
                    if(!c.Visible)continue;
                    if(previous is PreferenceSwitch && c is PreferenceSwitch)
                    {
                        int y=(c.Top+previous.Bottom)/2;
                        g.DrawLine(line,c.Left,y,c.Right,y);
                    }
                    previous=c;
                }
            }
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); Invalidate();
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing)
            {
                if(titleFont!=null)titleFont.Dispose();
                if(sectionFont!=null)sectionFont.Dispose();
                titleFont=sectionFont=null;
            }
        }
    }

    internal sealed class FlatPages : TabControl
    {
        internal FlatPages()
        {
            SizeMode=TabSizeMode.Fixed;
            ItemSize=new Size(1,1);
            TabStop=false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer,true);
        }
        public override Rectangle DisplayRectangle { get { return ClientRectangle; } }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(SettingsTheme.Canvas); }
    }

    internal sealed class Sidebar : Panel
    {
        private readonly TabControl pages;
        private readonly NavButton[] links;
        private readonly NavButton updates = new NavButton(Symbol.Update) { Name="CheckUpdates",Text="检查更新" };
        internal Button UpdateButton { get { return updates; } }
        private int dpi=96;
        internal Sidebar(TabControl tabs)
        {
            DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw,true);
            BackColor=SettingsTheme.Rail; Dock=DockStyle.Left;
            Name="Sidebar"; pages=tabs;
            links = new NavButton[pages.TabCount];
            for(int i=0;i<links.Length;i++)
            {
                int index=i;
                var b=new NavButton((Symbol)i){ Text=pages.TabPages[i].Text,TabIndex=i, Name="Nav"+pages.TabPages[i].Name };
                b.Click+=delegate { pages.SelectedIndex=index; };
                links[i]=b; Controls.Add(b);
            }
            updates.TabIndex=links.Length;
            Controls.Add(updates);
            pages.SelectedIndexChanged+=delegate { UpdateSelection(); };
            UpdateSelection();
        }
        private void UpdateSelection()
        {
            for(int i=0;i<links.Length;i++)
            {
                links[i].Current=i==pages.SelectedIndex;
                links[i].Invalidate();
            }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys==Keys.Up || keys==Keys.Down)
            {
                int index=(pages.SelectedIndex+(keys==Keys.Up?-1:1)+links.Length)%links.Length;
                pages.SelectedIndex=index;links[index].Focus();return true;
            }
            return base.ProcessCmdKey(ref msg,keys);
        }
        private int D(int n){return SettingsTheme.Unit(dpi,n);}
        internal void ScaleFor(int value)
        {
            dpi=value; Width=D(212);
            int y=D(87);
            for(int i=0;i<links.Length;i++)
            {
                if(i==5)y+=D(16);
                var b=links[i];
                b.Dpi=value;
                b.SetBounds(D(10),y,Width-D(20),D(36));y+=D(39);
            }
            updates.Dpi=value;
            PositionUpdate();
            Invalidate(true);
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            PositionUpdate();
        }
        private void PositionUpdate()
        {
            if (updates==null || links==null || links.Length==0 || links[links.Length-1]==null) return;
            var edge=links[links.Length-1].Bottom+D(3);
            int y=Math.Max(edge,Height-D(50));
            updates.SetBounds(D(10),y,Math.Max(1,Width-D(20)),Math.Max(1,Math.Min(D(36),Height-y-D(2))));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            using(var rule=new Pen(SettingsTheme.Line,Math.Max(1,dpi/110f)))
            {
                g.DrawLine(rule,Width-1,0,Width-1,Height);
                if (links.Length>5) g.DrawLine(rule,D(15),links[5].Top-D(9),Width-D(15),links[5].Top-D(9));
            }
            SettingsTheme.Glyph(g,Symbol.Logo,D(18),D(22),D(43));
            using(var word=new Font("Segoe UI Semibold",D(17),FontStyle.Regular,GraphicsUnit.Pixel))
            using(var small=new Font("Microsoft YaHei UI",D(11),FontStyle.Regular,GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g,"UnifiedPeek",word,new Rectangle(D(71),D(19),D(134),D(26)),SettingsTheme.Ink,SettingsTheme.Single);
                TextRenderer.DrawText(g,"Windows x64   ·   "+typeof(Sidebar).Assembly.GetName().Version.ToString(3),
                    small,new Rectangle(D(72),D(45),D(135),D(19)),SettingsTheme.Muted,SettingsTheme.Single);
            }
        }

        private sealed class NavButton : Button
        {
            internal bool Current;
            internal int Dpi=96;
            private bool over;
            private readonly Symbol icon;
            internal NavButton(Symbol icon)
            {
                this.icon=icon;Cursor=SystemPointer.Hand;
                FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
                SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
            }
            private int D(int n){return SettingsTheme.Unit(Dpi,n);}
            protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){over=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics; g.Clear(SettingsTheme.Rail);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(Current || over || (ShowFocusCues && Focused))
                    SettingsTheme.Round(g,new RectangleF(1,1,Width-2,Height-2),D(4),
                        Current?SettingsTheme.Selection:SettingsTheme.Hover,
                        Focused && ShowFocusCues?SettingsTheme.Ink:Color.Transparent);
                if(Current)
                    SettingsTheme.Round(g,new RectangleF(D(1), (Height-D(17))/2f,D(3),D(17)),D(2),
                        SettingsTheme.Accent,Color.Transparent);
                SettingsTheme.Glyph(g,icon,D(12),(Height-D(18))/2,D(18));
                TextRenderer.DrawText(g,Text,Font,new Rectangle(D(42),0,Width-D(46),Height),
                    SettingsTheme.Ink,SettingsTheme.Single);
            }
        }
    }
}
