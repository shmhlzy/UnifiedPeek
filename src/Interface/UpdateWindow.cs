using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed partial class SettingsWindow
    {
        private System.Windows.Forms.Timer updateSignal;
        private string openUpdateSession;
        private void CheckUpdates()
        {
            if (exit) return;
            if (updateSignal != null)
            {
                if (openUpdateSession != null)
                    UpdateWindowFocus.Show(this, openUpdateSession, false);
                return;
            }
            if (layoutOnly || !cleanupStartup.Enabled) return;
            if(saveTimer.Enabled) SaveNow();
            string session=Guid.NewGuid().ToString("N");
            if (LoginStartup.IsAdministrator)
            {
                try
                {
                    StandardUpdateLauncher.Open(session);
                    WatchUpdateWindow(session);
                }
                catch(Exception ex)
                {
                    MessageBox.Show(this, "无法在当前账户中打开普通权限的更新窗口。请退出托盘后在便携目录运行 UnifiedPeek.exe --check-update，或手动下载最新版。\n"+ex.Message,
                        "无法打开更新窗口",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
                return;
            }
            using (var window=new UpdateWindow(Font,Screen.FromControl(this).WorkingArea,session,0))
            {
                window.ShowDialog(this);
                if (window.Installing && !IsDisposed) { exit=true; Close(); }
            }
        }

        private void WatchUpdateWindow(string session)
        {
            if(updateSignal!=null) updateSignal.Dispose();
            updateSignal=new System.Windows.Forms.Timer { Interval=250 };
            var started=Stopwatch.StartNew();
            bool visible=false;
            int closedTicks=0;
            navigation.UpdateButton.Enabled=false;
            navigation.UpdateButton.Text="正在打开更新窗口…";
            updateSignal.Tick+=delegate {
                if(exit) { updateSignal.Stop(); return; }
                try
                {
                    // The elevated tray exits only after the ordinary installer has reverified the ZIP.
                    if(UpdateRunner.Signaled(UpdateRunner.Signal(session)))
                    {
                        StopWatchingUpdate();
                        exit=true;
                        Close();
                        return;
                    }
                    if(UpdateRunner.Signaled(UpdateRunner.WindowSignal(session)))
                    {
                        if (!visible)
                        {
                            openUpdateSession = session;
                            navigation.UpdateButton.Text = "显示更新窗口";
                            navigation.UpdateButton.Enabled = true;
                            UpdateWindowFocus.Show(this, session, true);
                        }
                        visible=true;
                        closedTicks=0;
                    }
                    else if(visible && ++closedTicks>=4)
                        StopWatchingUpdate();
                    else if(!visible && started.Elapsed.TotalSeconds>=25)
                    {
                        StopWatchingUpdate();
                        Report("更新窗口未能启动。请退出托盘后从便携目录运行 UnifiedPeek.exe --check-update。");
                    }
                }
                catch(UnauthorizedAccessException)
                {
                    StopWatchingUpdate();
                    Report("无法核实更新窗口的权限，当前程序仍在运行。");
                }
            };
            updateSignal.Start();
        }

        private void StopWatchingUpdate()
        {
            updateSignal.Stop();
            updateSignal.Dispose();
            updateSignal=null;
            openUpdateSession=null;
            navigation.UpdateButton.Enabled=true;
            navigation.UpdateButton.Text="检查更新";
        }
    }

    internal sealed class UpdateWindow : Form
    {
        private readonly Label heading=new Label { AutoSize=true,Dock=DockStyle.Fill };
        private readonly Label info=new Label { Name="UpdateStatus",AutoSize=true,Dock=DockStyle.Fill };
        private readonly Label details=new Label { AutoSize=true,Dock=DockStyle.Fill };
        private readonly ProgressBar progress=new ProgressBar { Dock=DockStyle.Top,Maximum=100,Style=ProgressBarStyle.Marquee };
        private readonly SoftButton install=new SoftButton { Primary=true,Text="下载并更新",Enabled=false,Name="InstallUpdate" };
        private readonly SoftButton link=new SoftButton { Link=true,Text="GitHub 发行页",Name="OpenLatest" };
        private readonly SoftButton cancel=new SoftButton { Text="关闭" };
        private readonly string session;
        private readonly int ownerProcess;
        private CancellationTokenSource stop;
        private ReleaseInfo latest;
        internal bool Installing { get; private set; }

        internal UpdateWindow(Font font, Rectangle area,string session,int ownerProcess)
        {
            this.session=session; this.ownerProcess=ownerProcess;
            Font=font; Text="检查更新"; BackColor=SettingsTheme.Canvas; ForeColor=SettingsTheme.Ink;
            Icon=SurfacePenPeek.AppIcon.Window;
            StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;MaximizeBox=false;
            AutoScaleMode=AutoScaleMode.None;
            int unit=Font.Height;
            MinimumSize=new Size(Math.Min(area.Width,unit*22),Math.Min(area.Height,unit*15));
            ClientSize=new Size(Math.Min(area.Width-unit*2,unit*30),Math.Min(area.Height-unit*4,unit*16));
            var grid=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(unit),ColumnCount=1,
                RowCount=5,AutoScroll=true };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<5;i++)grid.RowStyles.Add(i==3?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            heading.Text="UnifiedPeek   "+ReleaseFeed.Current+"    ·    Windows x64";
            heading.ForeColor=SettingsTheme.Accent;
            info.Text="正在检查 GitHub 最新正式版…";
            info.Margin=new Padding(3,unit,3,unit/2);
            details.ForeColor=SettingsTheme.Muted;
            details.Margin=new Padding(3,unit/2,3,unit/2);
            details.Text="只在你点击检查时联网。";
            progress.Height=Math.Max(6,unit/3);
            var actions=new FlowLayoutPanel { AutoSize=true,Dock=DockStyle.Top,FlowDirection=FlowDirection.RightToLeft,WrapContents=true };
            actions.Controls.AddRange(new Control[]{cancel,install,link});
            grid.Controls.Add(heading,0,0);grid.Controls.Add(info,0,1);grid.Controls.Add(progress,0,2);
            grid.Controls.Add(details,0,3);grid.Controls.Add(actions,0,4);Controls.Add(grid);
            Shown+=delegate { SettingsTheme.OnUi(Check); };
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                if(stop!=null && e.CloseReason==CloseReason.UserClosing)
                {
                    e.Cancel=true;
                    if(cancel.Enabled) stop.Cancel();
                }
            };
            CancelButton=cancel;
            cancel.Click+=delegate { if(stop==null)Close();else if(cancel.Enabled)stop.Cancel(); };
            install.Click+=delegate { SettingsTheme.OnUi(latest!=null ? (Action)Download : Check); };
            link.Click+=delegate {
                try { using(Process.Start(new ProcessStartInfo(ReleaseFeed.Latest){UseShellExecute=true})) { } }
                catch(Exception e){MessageBox.Show(this,e.Message,Text);}
            };
            SettingsTheme.ApplyDialog(this);
        }

        private void BeginWork()
        {
            stop=new CancellationTokenSource();
            install.Enabled=false;cancel.Text="取消";
            progress.Style=ProgressBarStyle.Marquee;progress.Visible=true;
            info.ForeColor=SettingsTheme.Ink;
        }

        private void EndWork()
        {
            stop.Dispose();stop=null;
            if(IsDisposed)return;
            cancel.Text="关闭";cancel.Enabled=true;
            install.Enabled=true;
            install.Text=latest==null ? "重新检查" : "下载并更新";
        }

        private void Failed(Exception ex)
        {
            if(IsDisposed)return;
            progress.Visible=false;
            info.ForeColor=SettingsTheme.Warning;
            info.Text=stop.IsCancellationRequested?"已取消，原文件未更改。":"未能完成更新操作";
            details.Text=stop.IsCancellationRequested?"可以稍后重试。":
                ex is OperationCanceledException?"连接 GitHub 超时，请稍后再试。":ex.Message;
        }

        private async void Check()
        {
            BeginWork();
            info.Text="正在检查 GitHub 最新正式版…";
            details.Text="只在你点击检查时联网。";
            try
            {
                var version=await ReleaseFeed.Check(stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                progress.Visible=false;
                latest=version.Newer ? version : null;
                info.Text=version.Newer ? "发现新版本  "+version.Version+"    ·    "+
                    (version.Full.Size/1048576d).ToString("0.0",CultureInfo.InvariantCulture)+" MB" :
                    version.Version==ReleaseFeed.Current ? "你使用的已经是最新版本。" : "当前版本高于 GitHub 最新正式版 "+version.Version+"。";
                details.Text=version.Newer ?
                    "下载完整便携包，校验后只替换有变化的程序文件。设置、日志和自定义搜索名单会保留。安装时将退出并重启托盘。若本包已获管理员授权，Windows 会再次请求确认。":
                    "可以在发行页查看更新说明。";
            }
            catch(Exception e) { Failed(e); }
            finally { EndWork(); }
        }

        private async void Download()
        {
            BeginWork();
            var token=stop.Token;
            UpdatePackage package=null;
            try
            {
                info.Text="正在下载 "+latest.Version+"…";
                progress.Style=ProgressBarStyle.Continuous; progress.Value=0;
                var p=new Progress<int>(v=>{ if(!IsDisposed && stop!=null) progress.Value=v; });
                var candidate=UpdatePackage.ForDownload(PortableData.Root,session);
                candidate.Create();
                package=candidate;
                int prior=-1;
                await ReleaseFeed.Download(latest.Full,package.Archive,(done,total)=>{
                    int percent=(int)(done*100/total);
                    if(percent!=prior) { prior=percent; ((IProgress<int>)p).Report(percent); }
                },token);
                info.Text="正在校验安装包和本机文件…";
                string renewal=await Task.Run(delegate {
                    package.Verify(latest.Full.Hash,latest.Version,token,true);
                    return ElevatedLoginTask.UpdateToken();
                });
                token.ThrowIfCancellationRequested();
                string prompt="已核对安装包，将替换 "+package.Changes.Count+" 个文件，保留设置和日志。\n\n"+
                    PortableData.Root+"\n\n"+(renewal=="-" ? "" : "本包的管理员启动任务将重新授权。取消授权会撤销本次更新。\n\n")+
                    "现在退出托盘、安装并重启吗？";
                if(MessageBox.Show(this,prompt,"更新到 "+latest.Version,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)
                {
                    stop.Cancel();token.ThrowIfCancellationRequested();
                }
                token.ThrowIfCancellationRequested();
                cancel.Enabled=false;
                info.Text="正在准备安装…";
                await Task.Run(()=>UpdateRunner.Launch(package,ownerProcess,latest,renewal));
                Installing=true;
            }
            catch(Exception e){Failed(e);}
            finally
            {
                if(!Installing && package!=null) package.Clear();
                EndWork();
                if(Installing && !IsDisposed)Close();
            }
        }
    }
}
