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
}
