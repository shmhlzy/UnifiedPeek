using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed partial class PreferenceSwitch
    {
        private const int SlideMs=180, HoverMs=115;
        private const uint SpiGetClientAreaAnimation=0x1042;
        [DllImport("user32.dll",EntryPoint="SystemParametersInfoW")]
        private static extern bool ReadAnimationSetting(uint action,uint param,out int animate,uint flags);

        private struct Transition
        {
            private float from, target;
            private double start, duration;
            internal float Value { get; private set; }
            internal bool Running { get { return duration>0; } }

            internal void Snap(float next)
            {
                duration=0;
                Value=from=target=next;
            }

            internal void Move(float next,double now,int ms)
            {
                Sample(now);
                if (target==next)return;
                from=Value;
                target=next;
                start=now;
                duration=ms*Math.Sqrt(Math.Abs(next-from));
            }

            internal void Sample(double now)
            {
                if(!Running)return;
                double t=(now-start)/duration;
                if(t>=1){Snap(target);return;}
                if(t<=0)return;
                // Ease out, and restart from the interpolated position on reversal.
                double rest=1-t;
                Value=(float)(target+(from-target)*rest*rest*rest);
            }
        }

        private bool over;
        private Transition slide, hover;
        private Timer motion;

        private static bool AnimationEnabled
        {
            get
            {
                int enabled;
                return !SystemInformation.HighContrast &&
                    ReadAnimationSetting(SpiGetClientAreaAnimation,0,out enabled,0) && enabled!=0;
            }
        }

        private static double Now { get { return Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency; } }

        private void Animate()
        {
            if(!IsHandleCreated || !Visible || !Enabled || Disposing || IsDisposed || !AnimationEnabled)
            {
                Settle();
                return;
            }
            double now=Now;
            slide.Move(Checked?1:0,now,SlideMs);
            hover.Move(over?1:0,now,HoverMs);
            if(motion==null && (slide.Running || hover.Running))
            {
                motion=new Timer { Interval=15 };
                motion.Tick+=Advance;
                motion.Start();
            }
            Invalidate();
        }

        private void Advance(object sender,EventArgs args)
        {
            double now=Now;
            slide.Sample(now);
            hover.Sample(now);
            if(!slide.Running && !hover.Running)StopTimer();
            Invalidate();
        }

        private void StopTimer()
        {
            if(motion==null)return;
            motion.Stop();
            motion.Tick-=Advance;
            motion.Dispose();
            motion=null;
        }

        private void Settle()
        {
            StopTimer();
            slide.Snap(Checked?1:0);
            hover.Snap(over && Enabled && Visible?1:0);
            if(IsHandleCreated && !Disposing && !IsDisposed)Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e){over=true;Animate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){over=false;Animate();base.OnMouseLeave(e);}
        protected override void OnCheckedChanged(EventArgs e)
        {
            // Persist the real state immediately. A failed save may restore Checked.
            base.OnCheckedChanged(e);
            Animate();
        }
        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if(!Enabled)over=false;
            Settle();
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if(!Visible)over=false;
            Settle();
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopTimer();
            base.OnHandleDestroyed(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)StopTimer();
            base.Dispose(disposing);
        }

        private static Color Blend(Color a,Color b,float fraction)
        {
            fraction=float.IsNaN(fraction)?0:Math.Max(0,Math.Min(1,fraction));
            return Color.FromArgb((int)Math.Round(a.R+(b.R-a.R)*fraction),
                (int)Math.Round(a.G+(b.G-a.G)*fraction),(int)Math.Round(a.B+(b.B-a.B)*fraction));
        }

        private void DrawToggle(Graphics g,int x,int y,int width,int height,Color muted)
        {
            float position=slide.Value;
            float lift=hover.Value;
            float expand=height*.025f*lift;
            var track=new RectangleF(x-expand,y-expand,width+2*expand,height+2*expand);
            var off=Blend(BackColor,SettingsTheme.Hover,lift);
            var on=Enabled?Blend(SettingsTheme.Accent,SettingsTheme.Pick(0x1674C6,0x85D9FF),lift):SettingsTheme.Pick(0xBABEC4,0x626873);
            var fill=Blend(off,on,position);
            SettingsTheme.Round(g,track,track.Height/2,fill,Blend(muted,on,position));
            float diameter=height*(.6f+.1f*lift);
            float center=x+height/2f+(width-height)*position;
            var thumb=new RectangleF(center-diameter/2,y+(height-diameter)/2,diameter,diameter);
            using(var shade=new SolidBrush(Color.FromArgb(28,Color.Black)))
                g.FillEllipse(shade,thumb.X,thumb.Y+height*.045f,diameter,diameter);
            using(var knob=new SolidBrush(Blend(muted,SettingsTheme.OnAccent,Math.Min(1f,position*1.7f))))
                g.FillEllipse(knob,thumb);
        }
    }
}
