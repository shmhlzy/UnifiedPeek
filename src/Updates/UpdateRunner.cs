using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Threading;
using System.Windows.Forms;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    internal static class UpdateRunner
    {
        private const string ApplyArg="--apply-update", RenewArg="--renew-update";
        internal const string WindowArg="--check-update", FinishArg="--updated";
        internal static string Signal(string id) { return @"Local\UnifiedPeek.Update."+id; }
        internal static string WindowSignal(string id) { return Signal(id)+".Window"; }
        internal static bool Signaled(string name)
        {
            EventWaitHandle handle;
            if (!EventWaitHandle.TryOpenExisting(name,EventWaitHandleRights.Synchronize,out handle))return false;
            using(handle)return handle.WaitOne(0);
        }
        internal static int Pid { get { using(var self=Process.GetCurrentProcess()) return self.Id; } }

        internal static bool Handle(string[] args)
        {
            if(args.Length==0)return false;
            if(args[0]==RenewArg)
            {
                Environment.ExitCode=3;
                if((args.Length!=3 && args.Length!=4) || !LoginStartup.MatchesElevatedAccount(args[1]) ||
                    !UpdatePackage.IsHash(args[2])) return true;
                try
                {
                    // 0.5.3 and earlier updaters had no journal and sent only the task token.
                    if (args.Length == 3)
                    {
                        if (File.Exists(Path.Combine(PortableData.Root, UpdatePackage.JournalName))) return true;
                    }
                    else if (!UpdatePackage.IsHash(args[3]) ||
                        args[3] != UpdatePackage.ReadInstalledDigest(PortableData.Root)) return true;
                    ElevatedLoginTask.RenewAfterUpdate(args[1],args[2]);
                    Environment.ExitCode=0;
                }
                catch(AggregateException) { Environment.ExitCode=5; }
                catch(Exception ex) { Debug.WriteLine(ex); }
                return true;
            }
            if(args[0]==ApplyArg)
            {
                Environment.ExitCode=3;
                if(LoginStartup.IsAdministrator || args.Length!=9 || !UpdatePackage.ValidId(args[1]) || !UpdatePackage.ValidId(args[8]) ||
                    !UpdatePackage.IsHash(args[4]) || (args[6]!="-" && !UpdatePackage.IsHash(args[6])) ||
                    args[7]!=LoginStartup.CurrentSid())return true;
                int host,owner;
                Version target;
                if(!int.TryParse(args[2],out host) || !int.TryParse(args[3],out owner) || host<=0 || owner<0 ||
                    !Version.TryParse(args[5],out target) || target.Build<0 || target.Revision!=-1)return true;
                var dir=new DirectoryInfo(PortableData.Root);
                if(dir.Parent==null || dir.Name!=UpdatePackage.Prefix+args[1])return true;
                Install(new UpdatePackage(dir.Parent.FullName,args[1],args[8]),host,owner,args[4],target,args[6]);
                return true;
            }
            if(args[0]==WindowArg)
            {
                int parent=0;
                string session=Guid.NewGuid().ToString("N");
                if(args.Length!=1)
                {
                    if(!StandardUpdateLauncher.ReadArguments(args,LoginStartup.CurrentSid(),out parent)) return true;
                    session=args[1];
                }
                if(LoginStartup.IsAdministrator)
                {
                    // One attempt for a direct command. Never recursively relaunch a delegated child.
                    if(args.Length==1)
                    {
                        try { StandardUpdateLauncher.Open(session,true);return true; }
                        catch(Exception ex){ Debug.WriteLine(ex); }
                    }
                    MessageBox.Show("更新窗口仍以管理员权限运行，已停止自动安装。请检查程序属性中的兼容性选项，或从 GitHub 最新发行页手动更新。",
                        Program.ProductName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return true;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var opened=new EventWaitHandle(false,EventResetMode.ManualReset,WindowSignal(session)))
                using (var font=new System.Drawing.Font("Microsoft YaHei UI",10F))
                using (var form=new UpdateWindow(font,UpdateWindowFocus.WorkArea(parent),session,parent))
                {
                    form.StartPosition=FormStartPosition.CenterScreen;
                    form.ShowInTaskbar=true;
                    SettingsTheme.Apply(form,SettingsTheme.Resolve(Preferences.Read().Theme,SettingsTheme.SystemDark()),null);
                    form.Shown+=delegate {
                        if (parent > 0) UpdateWindowFocus.Register(form, session, parent);
                        opened.Set();
                    };
                    Application.Run(form);
                }
                return true;
            }
            if(args[0]==FinishArg && args.Length==3 && UpdatePackage.ValidId(args[1]) && !LoginStartup.IsAdministrator)
            {
                int worker;
                if(int.TryParse(args[2],out worker) && worker>0 && Wait(worker,3500))
                    new UpdatePackage(PortableData.Root,args[1]).Clear();
            }
            return false;
        }

        private static bool Wait(int pid,int timeout)
        {
            if(pid==0)return true;
            if(pid==Pid)return false;
            try
            {
                using(var process=Process.GetProcessById(pid))return process.WaitForExit(timeout);
            }
            catch(ArgumentException){return true;}
            catch(InvalidOperationException){return true;}
            catch(Win32Exception)
            {
                var clock=Stopwatch.StartNew();
                do
                {
                    Thread.Sleep(160);
                    try { using (Process.GetProcessById(pid)) { } }
                    catch(ArgumentException) { return true; }
                } while(clock.ElapsedMilliseconds<timeout);
                return false;
            }
        }

        internal static void Launch(UpdatePackage package,int owner,ReleaseInfo release,string renewal)
        {
            if(LoginStartup.IsAdministrator)throw new InvalidOperationException("更新器必须以普通权限运行。");
            SettingsFile.VerifyPath(package.Launcher,true);
            using (ElevationGuard.PinCurrent(PortableData.Executable))
                File.Copy(PortableData.Executable,package.Launcher,false);
            string command=string.Join(" ",ApplyArg,package.Id,Pid,owner,release.Full.Hash,release.Version,renewal,LoginStartup.CurrentSid(),package.SignalId);
            using(var pinned=ElevationGuard.PinWorkerCopy(package.Launcher))
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(package.SignalId)))
            using(var process=Process.Start(new ProcessStartInfo(package.Launcher,command) {
                UseShellExecute=false,WorkingDirectory=package.Stage,CreateNoWindow=true }))
            {
                if(process==null)throw new IOException("未能启动更新器。");
                for(int i=0;i<300;i++)
                {
                    if(ready.WaitOne(100))return;
                    if(process.HasExited)break;
                }
                throw new IOException("更新器没有通过启动检查，当前程序仍在运行。");
            }
        }

        private static void Renew(UpdatePackage package,string executable,string renewal)
        {
            if(renewal=="-")return;
            using(var pinned=package.PinInstalled())
            using(var p=Process.Start(new ProcessStartInfo(executable,RenewArg+" "+LoginStartup.CurrentSid()+" "+renewal+" "+package.InstalledDigest()) {
                UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory,WindowStyle=ProcessWindowStyle.Hidden }))
            {
                if(p==null)throw new IOException("未启动授权程序。");
                p.WaitForExit();
                if(p.ExitCode!=0)throw new IOException(p.ExitCode==5 ? "启动任务恢复不完整，请核对任务计划程序。" :
                    "旧任务已变化或授权失败，未完成迁移。");
            }
        }

        private static void Install(UpdatePackage package,int host,int owner,string digest,Version target,string renewal)
        {
            string executable=Path.Combine(package.Root,"UnifiedPeek.exe");
            bool ready=false, stopped=false, installed=false;
            try
            {
                using(var signal=EventWaitHandle.OpenExisting(Signal(package.SignalId)))
                {
                    SettingsFile.VerifyPath(executable,true);
                    if (!string.Equals(package.Launcher,PortableData.Executable,StringComparison.OrdinalIgnoreCase) ||
                        UpdatePackage.Hash(executable)!=UpdatePackage.Hash(package.Launcher)) return;
                    package.Verify(digest,target,CancellationToken.None,false);
                    signal.Set();
                    ready=true;
                    if(!Wait(host,30000) || !Wait(owner,30000))throw new IOException("旧程序尚未退出，未改动程序文件。");
                    stopped=true;
                }
                package.Install(()=>Renew(package,executable,renewal),null);
                installed=true;
                Environment.ExitCode=0;
            }
            catch(Exception ex)
            {
                if(!ready)return;
                if(ex is AggregateException)stopped=false;
                string message=ex is Win32Exception && ((Win32Exception)ex).NativeErrorCode==LoginStartup.CancelledByUser ?
                    "已取消管理员授权。" : ex.Message;
                MessageBox.Show(message+(stopped ? "\n将重新打开原版本。" : "\n请核对程序目录 "+package.Root),
                    "更新未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            if(!stopped)return;
            try
            {
                var start=new ProcessStartInfo(executable,FinishArg+" "+package.Id+" "+Pid) {
                    UseShellExecute=false,WorkingDirectory=package.Root };
                using(Process.Start(start)) { }
            }
            catch(Exception ex)
            {
                MessageBox.Show((installed ? "文件已更新。" : "旧文件已恢复。")+"请手动打开 "+executable+"\n"+ex.Message,
                    Program.ProductName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
    }
}
