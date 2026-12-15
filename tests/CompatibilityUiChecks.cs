using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal static class PointerChecks
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct IconInfo { internal int Icon, X, Y; internal IntPtr Mask, Color; }
        [DllImport("user32.dll", EntryPoint="LoadCursorW")]
        private static extern IntPtr LoadCursor(IntPtr module, IntPtr id);
        [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr bitmap);

        private static string SizeOf(IntPtr cursor)
        {
            IconInfo info;
            if (!GetIconInfo(cursor, out info)) throw new InvalidDataException("Missing cursor");
            try
            {
                using(var bitmap=Image.FromHbitmap(info.Color!=IntPtr.Zero?info.Color:info.Mask))
                    return bitmap.Width+"x"+bitmap.Height/(info.Color==IntPtr.Zero?2:1)+" hotspot="+info.X+","+info.Y;
            }
            finally
            {
                if(info.Color!=IntPtr.Zero) DeleteObject(info.Color);
                if(info.Mask!=IntPtr.Zero) DeleteObject(info.Mask);
            }
        }

        internal static int Inspect(Control control)
        {
            int count=0;
            if(control is SoftButton || control is PreferenceSwitch || control is RadioButton ||
               control.Name.StartsWith("Nav",StringComparison.Ordinal) || control.GetType().Name=="KeyCaps")
            {
                if(control.Cursor.Handle!=LoadCursor(IntPtr.Zero,(IntPtr)32649))
                    throw new InvalidDataException("Wrong pointer: "+control.Name+" "+control.Text);
                count++;
            }
            foreach(Control item in control.Controls)count+=Inspect(item);
            return count;
        }

        internal static void Report()
        {
            Console.WriteLine("Hand: framework={0}, Windows={1}, app={2}, arrow={3}",SizeOf(Cursors.Hand.Handle),
                SizeOf(LoadCursor(IntPtr.Zero,(IntPtr)32649)),SizeOf(SystemPointer.Hand.Handle),SizeOf(Cursors.Arrow.Handle));
        }
    }

    internal sealed partial class CompatibilityWindow
    {
        internal async Task VerifyLayout(string directory)
        {
            var watch=Stopwatch.StartNew();
            while ((probe!=null || tar.Value.Text.Length==0) && watch.ElapsedMilliseconds<12000) await Task.Delay(70);
            if(!refresh.Enabled || probe!=null)throw new InvalidDataException("Probe did not complete");
            foreach(var row in rows)
            {
                if(string.IsNullOrEmpty(row.Value.Text) || row.Value.Text.Contains("正在检查"))throw new InvalidDataException(row.Name);
                Console.WriteLine("{0} = {1}",row.Title.Text,row.Value.Text);
            }
            if(PointerChecks.Inspect(this)<2)throw new InvalidDataException("Missing dialog pointer targets");
            int actual=(int)GetDpiForWindow(Handle);
            foreach(int scale in new[]{96,120,144,168,192,216,240,288})
            {
                ApplyDpi(scale,Screen.FromControl(this).WorkingArea,null);
                await Task.Delay(40);
                VerifyRows(scale);
                Console.WriteLine("Compatibility {0}%: body {1:F1}px, client={2}, content={3}, scroll={4}",
                    scale*100/96,Font.Size,ClientSize,list.Height,scroller.VerticalScroll.Visible);
                if(!string.IsNullOrEmpty(directory) && (scale==240 || scale==96 || scale==288))
                {
                    Directory.CreateDirectory(directory);
                    using(var bitmap=new Bitmap(Width,Height))
                    {
                        DrawToBitmap(bitmap,ClientRectangleAtOrigin());
                        bitmap.Save(Path.Combine(directory,"Compatibility-"+scale+".png"));
                        using(var small=new Bitmap(bitmap,710,710*Height/Width))
                            small.Save(Path.Combine(directory,"Compatibility-"+scale+"-small.png"));
                    }
                }
                Size=MinimumSize;
                await Task.Delay(30);
                VerifyRows(scale);
                if (scroller.VerticalScroll.Visible)
                {
                    scroller.ScrollControlIntoView(peekNote);
                    if(scroller.AutoScrollPosition.Y>=0)throw new InvalidDataException("Scroll failed");
                    scroller.AutoScrollPosition=Point.Empty;
                }
            }
            ApplyDpi(actual,Screen.FromControl(this).WorkingArea,null);
        }

        private Rectangle ClientRectangleAtOrigin() { return new Rectangle(0,0,Width,Height); }

        private void VerifyRows(int scale)
        {
            if(Math.Abs(Font.Size-9.5f*scale/72f)>.1f || list.Controls["SectionTitle"].Font.Size<Font.Size*1.5f)
                throw new InvalidDataException("Heading or body scaled incorrectly.");
            if(actions.Bottom>ClientSize.Height+1 || close.Right>actions.Width || refresh.Left<0 || scroller.Bottom>actions.Top+1)
                throw new InvalidDataException("Dialog footer clipped.");
            if(scroller.HorizontalScroll.Visible || list.Width>scroller.ClientSize.Width+1)
                throw new InvalidDataException("Horizontal overflow.");
            foreach(var row in rows)
            {
                if(row.Title.Bounds.IntersectsWith(row.Value.Bounds))throw new InvalidDataException(row.Name+" overlap");
                foreach(Label label in row.Controls)
                {
                    if(!label.Visible || label.Text.Length==0)continue;
                    Size need=TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,int.MaxValue),
                        TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix);
                    if(label.Bottom>row.Height || label.Right>row.Width || label.Height+1<need.Height)
                        throw new InvalidDataException(scale+" dpi clipped "+label.Name+" "+label.Bounds+" required "+need);
                }
            }
        }
    }

    internal sealed partial class SettingsWindow
    {
        internal static void CheckCompatibilityUi(string directory)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Control.CheckForIllegalCrossThreadCalls=true;
            Exception error=null;
            using(var form=new SettingsWindow(false,false,new Preferences()))
            {
                form.ShowInTaskbar=false;
                form.Opacity=0;
                form.Shown+=async delegate
                {
                    try
                    {
                        PointerChecks.Report();
                        int count=PointerChecks.Inspect(form);
                        if(count<25)throw new InvalidDataException("Too few pointer checks");
                        Console.WriteLine("System pointer targets: {0}",count);
                        ((Button)form.overview.Controls.Find("CheckCompatibilityAll",true)[0]).PerformClick();
                        var report=form.compatibility;
                        if(report==null || !report.Visible)throw new InvalidDataException("Global shortcut failed");
                        form.settingsTabs.SelectedTab=form.settingsTabs.TabPages["PenTab"];
                        ((Button)form.pen.Controls.Find("CheckCompatibility",true)[0]).PerformClick();
                        if(form.compatibility!=report)throw new InvalidDataException("Duplicate compatibility window");
                        await report.VerifyLayout(directory);
                        form.prefs.PenEnabled=false;
                        form.ApplyInputs();
                        await Task.Delay(430);
                        if(report.IsDisposed || report.Controls.Find("PenValue",true)[0].Text!="已关闭")
                            throw new InvalidDataException("Turning the pen off affected the report");
                        report.Close();
                        form.ShowCompatibility();
                        await Task.Delay(20);
                        form.compatibility.Close();
                        await Task.Delay(100);
                        if(form.compatibility!=null)throw new InvalidDataException("Dialog did not close");
                    }
                    catch(Exception e){error=e;}
                    finally{form.saveTimer.Stop();form.exit=true;form.Close();}
                };
                Application.Run(form);
            }
            if(error!=null)throw new InvalidDataException("Compatibility UI failed",error);
            Console.WriteLine("Shared report, disable, reopen and cancellation passed.");
        }
    }
}
