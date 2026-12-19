using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    // Opt-in integration probe: run this checks executable as administrator once.
    // The child only checks the public feed. It never downloads a package or changes a registration.
    internal static class UpdateHandoffChecks
    {
        private const string Standard="02ab";
        private static string Key(string id,int result) { return UpdateRunner.Signal(id)+".Test."+result; }

        private static int Publish(string id,int result)
        {
            Console.WriteLine("Probe result {0}",result);
            using(var signal=new EventWaitHandle(true,EventResetMode.ManualReset,Key(id,result)))
                Thread.Sleep(1200);
            return 0;
        }

        internal static int ObserveChild(string[] args)
        {
            int parent;
            if(!StandardUpdateLauncher.ReadArguments(args,LoginStartup.CurrentSid(),out parent))return 71;
            string id=args[1];
            if(LoginStartup.IsAdministrator)return Publish(id,2);
            if(id.StartsWith("02ac",StringComparison.Ordinal))
            {
                // No installer or startup tasks. Show the real ordinary update window.
                using(var timeout=new System.Threading.Timer(_=>Environment.Exit(79),null,22000,Timeout.Infinite))
                    return UpdateRunner.Handle(args) ? 0 : 72;
            }
            if(!id.StartsWith(Standard,StringComparison.Ordinal))return 72;
            int result=4;
            using(var timeout=new System.Threading.Timer(_=>Environment.Exit(79),null,50000,Timeout.Infinite))
            try
            {
                using(var timer=new System.Windows.Forms.Timer {Interval=100})
                {
                    var limit=Stopwatch.StartNew();
                    UpdateWindow view=null;
                    timer.Tick+=delegate {
                        if(limit.Elapsed.TotalSeconds>44)
                        {
                            timer.Stop();
                            result=7;
                            Application.ExitThread();
                            return;
                        }
                        if(view==null)
                        {
                            foreach(Form open in Application.OpenForms) if(open is UpdateWindow) { view=(UpdateWindow)open;break; }
                            if(view==null)return;
                            Console.WriteLine("Window observed");
                            view.Opacity=0;
                        }
                        if(view.IsDisposed)return;
                        var button=view.Controls.Find("InstallUpdate",true)[0];
                        if(!button.Enabled)return;
                        timer.Stop();
                        var info=view.Controls.Find("UpdateStatus",true)[0];
                        Console.WriteLine("Window responded: "+info.Text);
                        bool ready=UpdateRunner.Signaled(UpdateRunner.WindowSignal(id));
                        bool current=info.Text.Contains("已经是最新版本") || info.Text.Contains("发现新版本") ||
                            info.Text.Contains("高于 GitHub");
                        result=!ready ? 5 : current ? 1 : 3;
                        using(var installerReady=new EventWaitHandle(true,EventResetMode.ManualReset,UpdateRunner.Signal(id)))
                            Thread.Sleep(750);
                        view.BeginInvoke(new Action(view.Close));
                    };
                    EventHandler begin=null;
                    begin=delegate { Application.Idle-=begin;timer.Start(); };
                    Application.Idle+=begin;
                    try { UpdateRunner.Handle(args); }
                    finally { Application.Idle-=begin; }
                }
            }
            catch(Exception ex){Console.Error.WriteLine(ex);result=4;}
            return Publish(id,result);
        }

        private static bool WaitFor(Func<bool> test, int milliseconds)
        {
            var clock=Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds< milliseconds)
            {
                Application.DoEvents();
                if(test()) return true;
                Thread.Sleep(20);
            }
            return false;
        }

        private static bool PutBehind(IntPtr dialog, IntPtr owner)
        {
            bool moved = Native.SetWindowPos(dialog,owner,0,0,0,0,0x4013); // Just behind the test owner
            bool behind = WaitFor(()=>UpdateWindowFocus.Above(owner,dialog),1800);
            Console.WriteLine("Test windows visible={0}/{1}, moved={2}, behind={3}, foreground={4}",
                Native.IsWindowVisible(owner), Native.IsWindowVisible(dialog), moved, behind,
                Native.GetForegroundWindow()==owner?"settings":Native.GetForegroundWindow()==dialog?"update":"other");
            return behind;
        }

        internal static int VerifyFocus(bool elevated)
        {
            if (LoginStartup.IsAdministrator != elevated) return 70;
            Application.EnableVisualStyles();
            string session="02ac"+Guid.NewGuid().ToString("N").Substring(4);
            IntPtr dialog=IntPtr.Zero;
            try
            {
                using(var owner=new SettingsWindow(false,true,new Preferences()))
                {
                    owner.Show();
                    owner.Activate();
                    StandardUpdateLauncher.Open(session);
                    if(!WaitFor(()=>UpdateRunner.Signaled(UpdateRunner.WindowSignal(session)),8000)) return 10;
                    dialog=UpdateWindowFocus.Find(session);
                    if(dialog==IntPtr.Zero || UpdateWindowFocus.Find(Guid.NewGuid().ToString("N"))!=IntPtr.Zero) return 11;
                    // Reproduce a window obscured by settings before the first watcher tick.
                    owner.Activate();
                    Native.SetForegroundWindow(owner.Handle);
                    if (!PutBehind(dialog,owner.Handle)) return 12;
                    IntPtr initial = Native.GetForegroundWindow();
                    bool focused = initial == owner.Handle;
                    owner.WatchForCheck(session);
                    if(!WaitFor(()=>UpdateWindowFocus.Above(dialog, owner.Handle) && owner.UpdateReadyForCheck &&
                        (!focused || Native.GetForegroundWindow()==dialog),3000)) return 13;
                    if (initial != IntPtr.Zero && initial != dialog && !focused &&
                        Native.GetForegroundWindow()==dialog) return 17;
                    Console.WriteLine("Verified initial Z order. Settings initially foreground: "+focused);
                    owner.Activate();
                    Native.SetForegroundWindow(owner.Handle);
                    if (!PutBehind(dialog,owner.Handle)) return 14;
                    focused = Native.GetForegroundWindow()==owner.Handle;
                    owner.RecallForCheck();
                    if(!WaitFor(()=>UpdateWindowFocus.Above(dialog, owner.Handle) && UpdateWindowFocus.Find(session)==dialog &&
                        (!focused || Native.GetForegroundWindow()==dialog),2000)) return 15;
                    Console.WriteLine("Recalled the same window. Settings initially foreground: "+focused);
                    Native.PostMessage(dialog,0x0010,IntPtr.Zero,IntPtr.Zero);
                    if(!WaitFor(()=> {
                        if (Native.IsWindowVisible(dialog) && UpdateWindowFocus.Find(session)==dialog)
                            Native.PostMessage(dialog,0x0010,IntPtr.Zero,IntPtr.Zero);
                        return owner.UpdateResetForCheck;
                    },6500)) return 16;
                    Console.WriteLine("Button reset after the window closed.");
                    return 0;
                }
            }
            catch(Exception ex) { Console.Error.WriteLine(ex); return 80; }
            finally
            {
                if(dialog!=IntPtr.Zero && UpdateWindowFocus.Find(session)==dialog)
                    Native.PostMessage(dialog,0x0010,IntPtr.Zero,IntPtr.Zero);
            }
        }

        private static int Observe(string id)
        {
            bool ready=false,installSignal=false;
            var clock=Stopwatch.StartNew();
            while(clock.Elapsed.TotalSeconds<52)
            {
                if(UpdateRunner.Signaled(UpdateRunner.WindowSignal(id)))ready=true;
                if(UpdateRunner.Signaled(UpdateRunner.Signal(id)))installSignal=true;
                for(int outcome=1;outcome<=7;outcome++)
                    if(UpdateRunner.Signaled(Key(id,outcome)))
                        return outcome==1 && (!ready || !installSignal) ? 6 : outcome;
                Thread.Sleep(60);
            }
            return 9;
        }

        internal static int Verify(bool elevated)
        {
            if(LoginStartup.IsAdministrator!=elevated)return 70;
            string id=Standard+Guid.NewGuid().ToString("N").Substring(4);
            try
            {
                StandardUpdateLauncher.Open(id);
                int result=Observe(id);
                Console.WriteLine("Handoff result {0}, elevated parent={1}",result,elevated);
                return result==1 ? 0 : result;
            }
            catch(COMException ex) { Console.WriteLine(ex);return ex.ErrorCode==0 ? 81 : ex.ErrorCode; }
            catch(Exception ex) { Console.WriteLine(ex);return 80; }
        }
    }

    internal sealed partial class SettingsWindow
    {
        internal void WatchForCheck(string id) { WatchUpdateWindow(id); }
        internal void RecallForCheck() { navigation.UpdateButton.PerformClick(); }
        internal bool UpdateReadyForCheck { get { return navigation.UpdateButton.Enabled && navigation.UpdateButton.Text=="显示更新窗口"; } }
        internal bool UpdateResetForCheck { get { return navigation.UpdateButton.Enabled && navigation.UpdateButton.Text=="检查更新"; } }
    }
}
