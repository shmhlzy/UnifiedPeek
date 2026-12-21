using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SurfacePenPeek;
using Timer = System.Windows.Forms.Timer;

namespace TrackpadForceClick
{
    // One modeless report belongs to the tray window. Disabling an input
    // updates its row, without affecting the common component tests.
    internal sealed partial class CompatibilityWindow : Form
    {
        private readonly SettingsWindow host;
        private readonly Timer live = new Timer { Interval=350 };
        private readonly ToolTip tips = new ToolTip();
        private CancellationTokenSource probe;
        private bool disposed;
        private string lastShortcut, conflict;

        private readonly PreferenceList list = new PreferenceList("兼容性检查",
            "键盘、妙控板和手写笔共用预览组件。各输入方式可独立使用。");
        private readonly Panel scroller = new Panel { Dock=DockStyle.Fill, AutoScroll=true };
        private readonly FlowLayoutPanel actions = new FlowLayoutPanel {
            Dock=DockStyle.Bottom, AutoSize=true, FlowDirection=FlowDirection.RightToLeft, WrapContents=true };
        private readonly SoftButton refresh = new SoftButton { Name="RecheckAll", Text="重新检查" };
        private readonly SoftButton close = new SoftButton { Name="CloseChecks", Text="完成", Primary=true };
        private readonly ResultRow key = new ResultRow("Keyboard","键盘快捷键");
        private readonly ResultRow pad = new ResultRow("Trackpad","妙控板重按");
        private readonly ResultRow stylus = new ResultRow("Pen","手写笔悬停");
        private readonly ResultRow pdf = new ResultRow("Pdf","Windows PDF");
        private readonly ResultRow dwg = new ResultRow("Dwg","DWG 高清重绘");
        private readonly ResultRow tar = new ResultRow("Tar","系统 tar");
        private readonly ResultRow seven = new ResultRow("SevenZip","7-Zip");
        private readonly ResultRow peek = new ResultRow("Peek","PowerToys Peek");
        private readonly ResultRow[] rows;
        private readonly Label peekNote = SettingsTheme.Note("三种输入都可从资源管理器或桌面的保留预览切换到 Peek。文件受限或读取出错时不提供入口。");
        private int dpi;
        private Font body;
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);

        internal CompatibilityWindow(SettingsWindow owner)
        {
            host=owner;
            Text="UnifiedPeek";
            Icon=AppIcon.Window;
            Name="CompatibilityWindow";
            ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.Manual;
            BackColor=SettingsTheme.Canvas;
            ForeColor=SettingsTheme.Ink;
            var area=Screen.FromControl(host).WorkingArea;
            Location=new Point(area.Left+area.Width/2-Width/2,area.Top+area.Height/2-Height/2);
            rows=new[] { key,pad,stylus,pdf,dwg,tar,seven,peek };
            list.Section("输入方式");
            list.Group(key,pad,stylus);
            list.Section("共用预览组件");
            list.Group(pdf,dwg,tar,seven,peek);
            list.Plain(peekNote);
            scroller.Controls.Add(list);
            actions.Controls.AddRange(new Control[]{close,refresh});
            Controls.Add(scroller);
            Controls.Add(actions);
            SettingsTheme.ApplyDialog(this);
            close.Click+=delegate { Close(); };
            CancelButton=close;
            refresh.Click+=delegate { StartChecks(); };
            live.Tick+=delegate { if(Visible && !disposed)host.ReadInputChecks(this,false); };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ApplyDpi((int)GetDpiForWindow(Handle),Screen.FromControl(host).WorkingArea,null);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if(disposed)return;
            live.Start();
            StartChecks();
        }

        private int D(int n){return SettingsTheme.Unit(dpi,n);}

        // WinForms automatic scaling and pixel fonts cannot be mixed here.
        // Use the HWND's DPI for the frame, titles, rows and footer together.
        internal void ApplyDpi(int value, Rectangle area, Rectangle? suggested)
        {
            dpi=value>0?value:96;
            var old=body;
            SuspendLayout();
            scroller.SuspendLayout();
            list.SuspendLayout();
            body=new Font("Microsoft YaHei UI",9.5f*dpi/72f,FontStyle.Regular,GraphicsUnit.Pixel);
            Font=body;
            list.ScaleFor(dpi);
            foreach(var row in rows)row.ScaleFor(dpi);
            actions.Padding=new Padding(D(20),D(10),D(22),D(14));
            close.Margin=refresh.Margin=new Padding(D(8),0,0,0);
            MinimumSize=new Size(Math.Min(area.Width,D(460)),Math.Min(area.Height,D(340)));
            var target=suggested ?? new Rectangle(Point.Empty,SizeFromClientSize(new Size(D(644),D(639))));
            target.Width=Math.Min(Math.Max(MinimumSize.Width,target.Width),area.Width);
            target.Height=Math.Min(Math.Max(MinimumSize.Height,target.Height),Math.Max(MinimumSize.Height,area.Height-D(18)));
            target.X=suggested.HasValue ? target.X : host.Left+(host.Width-target.Width)/2;
            target.Y=suggested.HasValue ? target.Y : host.Top+(host.Height-target.Height)/2;
            target.X=Math.Max(area.Left,Math.Min(area.Right-target.Width,target.X));
            target.Y=Math.Max(area.Top,Math.Min(area.Bottom-target.Height,target.Y));
            if(WindowState==FormWindowState.Normal)Bounds=target;
            list.ResumeLayout(true);
            scroller.ResumeLayout(true);
            ResumeLayout(true);
            scroller.PerformLayout();
            if(old!=null)old.Dispose();
        }

        protected override void WndProc(ref Message message)
        {
            if(message.Msg==0x02E0 && dpi!=0 && message.LParam!=IntPtr.Zero)
            {
                var rect=(Native.Rect)Marshal.PtrToStructure(message.LParam,typeof(Native.Rect));
                var next=Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
                ApplyDpi((int)(message.WParam.ToInt64()&0xffff),Screen.FromRectangle(next).WorkingArea,next);
                message.Result=IntPtr.Zero;
                return;
            }
            base.WndProc(ref message);
        }

        internal void UpdateKeyboard(bool enabled, KeyboardPeek.KeyboardModule keyboard, bool rescan)
        {
            if(!enabled || !keyboard.Listening)
            {
                lastShortcut=null;
                key.Set(enabled?"未启动":"已关闭",enabled?"输入监听未就绪，请检查是否仍在运行独立版。":"",SettingsTheme.Muted);
                return;
            }
            if(rescan || lastShortcut!=keyboard.ShortcutName)
            {
                lastShortcut=keyboard.ShortcutName;
                conflict=keyboard.CheckShortcut();
            }
            key.Set(conflict==null ? "可注册" : "快捷键不可用",conflict??lastShortcut+"  ·  仅在支持的前台窗口中启用。",
                conflict==null ? SettingsTheme.Good : SettingsTheme.Warning);
        }

        internal void UpdateTrackpad(bool enabled, bool missing, bool readError, bool listening,
            int attached, bool received, bool bluetooth, bool ownsInput, bool connecting=false,
            bool elevated=false, bool failed=false)
        {
            string mode=elevated ? "已连接管理员助手 · " : failed ? "助手不可用，普通权限监听 · " : "普通权限监听 · ";
            if(missing)pad.Set("未检测到驱动","请在「妙控板驱动设置」中查看安装说明。",SettingsTheme.Warning);
            else if(readError)pad.Set("读取受限","无法读取驱动配置，请检查权限。",SettingsTheme.Warning);
            else if(!enabled)pad.Set("已关闭","",SettingsTheme.Muted);
            else if(connecting)pad.Set("连接中","正在等待妙控板助手，文件预览仍为普通权限。",SettingsTheme.Muted);
            else if(!listening)pad.Set("未启动",ownsInput?"未能启动压力监听。":"正在等待独立版退出。",SettingsTheme.Warning);
            else if(received)pad.Set("已收到压力数据",mode+(bluetooth?"蓝牙连接":"USB 连接"),failed?SettingsTheme.Warning:SettingsTheme.Good);
            else if(attached>0)pad.Set("等待压力输入",mode+"请在妙控板上移动手指。",failed?SettingsTheme.Warning:SettingsTheme.Accent);
            else pad.Set(attached==0?"等待连接":"等待设备",mode+"请连接妙控板。",failed?SettingsTheme.Warning:SettingsTheme.Muted);
        }

        internal void UpdatePen(PenInput input, bool enabled, string summary, bool rescan)
        {
            if(!enabled || input==null)
            {
                stylus.Set(enabled?"未启动":"已关闭",enabled?summary:"",SettingsTheme.Muted);
                return;
            }
            if(rescan)input.ResetCompatibilityObservation();
            var snapshot=input.Compatibility;
            string detail;
            string label=DescribePen(snapshot,out detail);
            if(snapshot.Digitizer==PenDigitizerAvailability.Present && !snapshot.HoverSeen && !snapshot.RawPacketsSeen)
                detail="切到资源管理器，在文件上方悬停并移动笔尖，再返回查看结果。";
            else if(!snapshot.RawPacketsSeen && !snapshot.HoverSeen && snapshot.Digitizer==PenDigitizerAvailability.Absent)
                detail="需要支持笔输入的屏幕。键盘和妙控板仍可正常使用。";
            stylus.Set(label,detail,snapshot.BackgroundHoverSeen?SettingsTheme.Good:SettingsTheme.Muted);
        }

        internal static string DescribePen(PenCompatibilitySnapshot status, out string detail)
        {
            if (status.BackgroundHoverSeen)
            {
                detail = "本次检查已收到带屏幕坐标的后台悬停报告。";
                return "已验证后台笔悬停";
            }
            if (status.HoverSeen || status.HoverActive)
            {
                detail = "已收到有效坐标。请切到资源管理器后再悬停一次。";
                return "已收到悬停，待验证后台";
            }
            if (status.RawPacketsSeen)
            {
                detail = string.IsNullOrEmpty(status.Diagnostic) ? "让笔尖离开屏幕表面，保持在感应范围内。" : status.Diagnostic;
                return "已收到笔报告，暂未确认悬停";
            }

            detail = "本次检查暂未收到笔报告。";
            switch (status.Digitizer)
            {
                case PenDigitizerAvailability.Present: return "已识别内置笔，等待报告";
                case PenDigitizerAvailability.Absent: return "Windows 暂未检测到内置笔";
                case PenDigitizerAvailability.ExternalOnly: return "Windows 仅检测到外置数字化仪";
                default: return "暂无法读取 Windows 笔设备列表";
            }
        }

        private void StartChecks()
        {
            if(disposed || probe!=null)return;
            host.ReadInputChecks(this,true);
            SettingsTheme.OnUi(RefreshComponents);
        }

        private async void RefreshComponents()
        {
            var cancellation=new CancellationTokenSource();
            probe=cancellation;
            refresh.Enabled=false;
            foreach(var row in new[]{tar,seven,peek,pdf,dwg})row.Set("正在检查…","",SettingsTheme.Muted);
            try
            {
                var report=await Task.Run(()=>CompatibilityChecks.Run(cancellation.Token),cancellation.Token);
                if(disposed)return;
                ShowComponent(tar,report.SystemTar);
                ShowComponent(seven,report.SevenZip);
                ShowComponent(peek,report.Peek);
                ShowComponent(pdf,report.Pdf);
                ShowComponent(dwg,report.Dwg);
            }
            catch(OperationCanceledException) { }
            catch(Exception error)
            {
                if(!disposed)foreach(var row in new[]{tar,seven,peek,pdf,dwg})
                    row.Set("检查失败","错误码 0x"+error.HResult.ToString("X8"),SettingsTheme.Warning);
            }
            finally
            {
                probe=null;
                cancellation.Dispose();
                if(!disposed)refresh.Enabled=true;
            }
        }

        private void ShowComponent(ResultRow row, ComponentCheck component)
        {
            string text;
            Color tone=SettingsTheme.Muted;
            string detail="";
            switch(component.State)
            {
                case ComponentState.Verified: text="启动测试通过";tone=SettingsTheme.Good;break;
                case ComponentState.Found:
                    text=row==pdf?"系统接口可用":row==dwg?"组件文件齐全":"已找到";
                    tone=SettingsTheme.Good;
                    break;
                case ComponentState.Restricted: text="当前权限不支持";break;
                case ComponentState.Failed: text="检查失败";detail=component.Detail;tone=SettingsTheme.Warning; break;
                default:
                    text=row==peek?"未找到（可选）":"未找到";detail=component.Detail;
                    if(row!=peek)tone=SettingsTheme.Warning;
                    break;
            }
            row.Set(text,detail,tone);
            tips.SetToolTip(row.Value,component.Path??component.Detail??"");
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && !disposed)
            {
                disposed=true;
                live.Dispose();
                if(probe!=null)probe.Cancel();
                tips.Dispose();
            }
            base.Dispose(disposing);
            if(disposing && body!=null){body.Dispose();body=null;}
        }

        // Values use their measured width. A long value gets its own line on
        // narrow displays; descriptive text always spans the full card.
        private sealed class ResultRow : Panel
        {
            internal readonly Label Title,Value,Detail;
            private int dpi=96;
            private bool measuring;
            private const TextFormatFlags Measure=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|
                TextFormatFlags.TextBoxControl;

            internal ResultRow(string id,string title)
            {
                Name="Result"+id;
                DoubleBuffered=true;
                Title=new Label {Text=title,Name=id+"Name",UseMnemonic=false};
                Value=new Label {Name=id+"Value",UseMnemonic=false};
                Detail=new Label {Name=id+"Detail",UseMnemonic=false,ForeColor=SettingsTheme.Muted};
                Controls.AddRange(new Control[]{Title,Value,Detail});
            }
            internal void Set(string value, string detail, Color tone)
            {
                detail=detail??"";
                if(Value.Text==value && Detail.Text==detail && Value.ForeColor==tone)return;
                Value.Text=value;
                Value.ForeColor=tone;
                Detail.Text=detail;
                Detail.Visible=detail.Length>0;
                AccessibleName=Title.Text+"，"+value;
                ResizeContent();
            }
            internal void ScaleFor(int scale){dpi=scale; ResizeContent();}
            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                ResizeContent();
            }
            private int D(int n){return SettingsTheme.Unit(dpi,n);}
            private int TextHeight(string text,int width)
            {
                return TextRenderer.MeasureText(text,Font,new Size(Math.Max(1,width),int.MaxValue),Measure).Height+D(2);
            }
            private void ResizeContent()
            {
                if(measuring || Title==null || Value==null || Detail==null || Width<10)return;
                measuring=true;
                try
                {
                    int width=ClientSize.Width;
                    int line=D(24);
                    int left=TextRenderer.MeasureText(Title.Text,Font).Width+D(6);
                    int right=TextRenderer.MeasureText(Value.Text,Font).Width+D(6);
                    bool stack=left+right+D(12)>width;
                    int titleHeight=Math.Max(line,TextHeight(Title.Text,width));
                    int valueHeight=stack?Math.Max(line,TextHeight(Value.Text,width)):line;
                    Title.TextAlign=ContentAlignment.MiddleLeft;
                    Title.SetBounds(0,0,stack?width:left,titleHeight);
                    Value.TextAlign=stack?ContentAlignment.MiddleLeft:ContentAlignment.MiddleRight;
                    Value.SetBounds(stack?0:left,stack?titleHeight:0,stack?width:width-left,valueHeight);
                    int y=Math.Max(Title.Bottom,Value.Bottom);
                    int details=Detail.Text.Length>0 ? TextHeight(Detail.Text,width):0;
                    Detail.SetBounds(0,y,width,details);
                    Height=y+details;
                }
                finally{measuring=false;}
            }
        }
    }
}
