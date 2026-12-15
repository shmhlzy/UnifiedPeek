using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed partial class PreferenceSwitch
    {
        private Transition SlideState { get { return slide; } }
        private Transition HoverState { get { return hover; } }
        private void FrameAt(int t)
        {
            if(t==160)hover.Move(1,t,HoverMs);
            if(t==440 || t==1120)
            {
                var prior=slide;
                var lift=hover;
                Checked=!Checked;
                slide=prior;
                hover=lift;
                slide.Move(Checked?1:0,t,SlideMs);
            }
            if(t==1440)hover.Move(0,t,HoverMs);
            hover.Sample(t);
            slide.Sample(t);
        }

        internal static async Task CheckMotion(Control parent)
        {
            var time = new Transition();
            time.Move(1,0,SlideMs);
            time.Sample(45);
            float part=time.Value;
            if(part<=0 || part>=1)throw new InvalidDataException("No sliding interval");
            time.Move(0,45,SlideMs);
            if(time.Value!=part)throw new InvalidDataException("Jumped on reversal");
            time.Sample(80);
            if(time.Value>=part || time.Value<=0)throw new InvalidDataException("Reversal did not glide");
            time.Sample(500);
            if(time.Running || time.Value!=0)throw new InvalidDataException("Motion failed to settle");
            using(var item=new PreferenceSwitch { Text="motion check", Size=new Size(400,80) })
            {
                parent.Controls.Add(item);
                int changes=0;
                item.CheckedChanged+=delegate { changes++; };
                bool animate=AnimationEnabled;
                item.OnMouseEnter(EventArgs.Empty);
                if(animate && !item.HoverState.Running)throw new InvalidDataException("Hover did not begin");
                item.OnClick(EventArgs.Empty);
                if(!item.Checked || changes!=1)throw new InvalidDataException("Animation delayed state change");
                if(animate && !item.SlideState.Running)throw new InvalidDataException("Slide did not begin");
                if(!animate && (item.motion!=null || item.SlideState.Value!=1))throw new InvalidDataException("Reduced motion not honored");
                await Task.Delay(45);
                item.OnClick(EventArgs.Empty);
                if(item.Checked || changes!=2)throw new InvalidDataException("Reversal dropped input");
                item.OnMouseLeave(EventArgs.Empty);
                var clock=Stopwatch.StartNew();
                while(item.motion!=null && clock.ElapsedMilliseconds<1800)await Task.Delay(35);
                if(item.motion!=null || item.SlideState.Value!=0 || item.HoverState.Value!=0)throw new InvalidDataException("Idle timer");
                item.Checked=true;
                item.Enabled=false;
                if(item.motion!=null || item.SlideState.Value!=1)throw new InvalidDataException("Disabled switch");
                item.Enabled=true;
                item.Checked=false;
                item.Hide();
                if(item.motion!=null || item.SlideState.Value!=0)throw new InvalidDataException("Hidden switch");
                Console.WriteLine("Switch hover, slide, reversal, immediate state, cleanup passed. Windows animations: {0}",animate);
            }
        }

        // Render deterministic frames using the actual control's easing and paint code.
        internal static void RenderMotion(string directory)
        {
            Directory.CreateDirectory(directory);
            using(var item=new PreferenceSwitch { AutoSize=false,Text="手写笔悬停", IconKind=Symbol.Pen,
                Detail="已识别内置笔输入，等待悬停",Size=new Size(750,108) })
            using(var font=new Font("Microsoft YaHei UI",25.333f,FontStyle.Regular,GraphicsUnit.Pixel))
            {
                item.Font=font;
                item.CreateControl();
                for(int i=0;i<=85;i++)
                {
                    item.FrameAt(i*20);
                    using(var bitmap=new Bitmap(item.Width,item.Height))
                    {
                        item.DrawToBitmap(bitmap,item.ClientRectangle);
                        bitmap.Save(Path.Combine(directory,"switch-"+i.ToString("D3")+".png"));
                    }
                }
            }
        }
    }
}
