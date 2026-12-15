using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    // Keep native input, focus, dropdown and accessibility behavior. Paint
    // only the areas that classic WinForms still draws in its light palette.
    internal sealed class EditorCaption : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled || !SettingsTheme.Dark || SystemInformation.HighContrast)
            {
                base.OnPaint(e);
                return;
            }
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,SettingsTheme.Disabled,
                TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl);
        }
    }

    internal sealed class ChoiceEditor : ComboBox
    {
        internal ChoiceEditor()
        {
            DrawMode=DrawMode.OwnerDrawFixed;
            FlatStyle=FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            SelectedIndexChanged+=delegate { Invalidate(); };
            GotFocus+=delegate { Invalidate(); };
            LostFocus+=delegate { Invalidate(); };
            DropDownClosed+=delegate { Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            float d=Math.Max(1,Font.Height/17f);
            g.Clear(Parent==null?SettingsTheme.Canvas:Parent.BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var ink=Enabled?SettingsTheme.Ink:SettingsTheme.Disabled;
            var fill=SettingsTheme.Dark?SettingsTheme.Soft:Color.White;
            var edge=Focused?SettingsTheme.Accent:SettingsTheme.Line;
            if (SystemInformation.HighContrast)
            {
                ink=SystemColors.WindowText; fill=SystemColors.Window; edge=SystemColors.Highlight;
            }
            SettingsTheme.Round(g,new RectangleF(d/2,d/2,Width-d,Height-d),3*d,fill,edge);
            float x=Width-11*d, y=Height/2f;
            using(var p=new Pen(ink,1.2f*d))
            {
                p.LineJoin=LineJoin.Round;
                g.DrawLines(p,new[]{new PointF(x-4*d,y-2*d),new PointF(x,y+2*d),new PointF(x+4*d,y-2*d)});
            }
            if(SelectedItem!=null)
                TextRenderer.DrawText(g,GetItemText(SelectedItem),Font,
                    new Rectangle((int)(7*d),0,Math.Max(1,Width-(int)(32*d)),Height),ink,SettingsTheme.Single);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            ItemHeight=Font.Height+Math.Max(3,Font.Height/4);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool selected=(e.State & DrawItemState.Selected)!=0 && (e.State & DrawItemState.ComboBoxEdit)==0;
            Color bg=selected?SettingsTheme.Selection:SettingsTheme.Soft;
            Color fg=Enabled?SettingsTheme.Ink:SettingsTheme.Disabled;
            if(SystemInformation.HighContrast)
            {
                bg=selected?SystemColors.Highlight:SystemColors.Window;
                fg=selected?SystemColors.HighlightText:SystemColors.WindowText;
            }
            using(var brush=new SolidBrush(bg))e.Graphics.FillRectangle(brush,e.Bounds);
            if(e.Index>=0 && e.Index<Items.Count)
            {
                var box=Rectangle.Inflate(e.Bounds,-Math.Max(2,Font.Height/4),0);
                TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,box,fg,SettingsTheme.Single);
            }
            base.OnDrawItem(e);
        }

    }

    internal sealed class NumericEditor : NumericUpDown
    {
        internal NumericEditor()
        {
            BorderStyle=BorderStyle.FixedSingle;
            foreach(Control child in Controls)
                if(!(child is TextBoxBase))child.Paint+=PaintArrows;
        }
        private void PaintArrows(object sender, PaintEventArgs e)
        {
            if(!SettingsTheme.Dark || SystemInformation.HighContrast)return;
            var c=(Control)sender;
            float x=c.ClientSize.Width*.5f, y=c.ClientSize.Height*.5f;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(SettingsTheme.Soft);
            float w=Math.Max(2,Math.Min(x*.5f,y*.32f));
            using(var pen=new Pen(Enabled?SettingsTheme.Ink:SettingsTheme.Disabled,Math.Max(1,w*.4f)))
            {
                pen.LineJoin=LineJoin.Round;
                foreach(int dir in new[]{-1,1})
                {
                    float mid=y+dir*y*.5f;
                    g.DrawLines(pen,new[]{new PointF(x-w,mid-dir*w*.4f),
                        new PointF(x,mid+dir*w*.4f),new PointF(x+w,mid-dir*w*.4f)});
                }
            }
        }
    }
}
