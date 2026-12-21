#if TRACKPAD_HELPER
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("UnifiedPeek.Trackpad")]
[assembly: AssemblyProduct("UnifiedPeek")]
[assembly: AssemblyDescription("妙控板压力识别与振动反馈")]
[assembly: AssemblyVersion("0.6.0.0")]

namespace TrackpadForceClick
{
    internal sealed class PadAgent : Control
    {
        private readonly PadWire wire;
        private readonly PadEngine engine;
        private readonly Haptics output;
        private readonly System.Windows.Forms.Timer watch=new System.Windows.Forms.Timer { Interval=25 };
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPhysicalPoint(Point p);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point p);

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length!=2 || args[0]!=PadWire.Switch || args[1].Length!=64 ||
                !Array.TrueForAll(args[1].ToCharArray(),c=>(c>='0' && c<='9') || (c>='A' && c<='F'))) return 2;
            try
            {
                using (var identity=WindowsIdentity.GetCurrent())
                    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 3;
                using (var pipe=new NamedPipeClientStream(".",PadWire.Name(args[1]),PipeDirection.InOut,
                    PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous))
                {
                    pipe.Connect(3500);
                    if (!PadWire.VerifyPeer(pipe,true,args[1])) return 4;
                    using (var link=new PadWire(pipe))
                    using (var host=new PadAgent(link))
                    {
                        host.Start();
                        Application.Run();
                    }
                }
                return 0;
            }
            catch (Exception e) { Debug.WriteLine(e); return 5; }
        }

        private PadAgent(PadWire channel)
        {
            wire=channel;
            output=new Haptics(message=>{
                if (!message.Contains("已确认"))
                {
                    var response=new int[PadWire.Words];
                    response[0]=PadWire.FeedbackFailed; wire.Send(response);
                }
            });
            engine=new PadEngine(output);
            watch.Tick+=delegate {
                var report=engine.Timeout(Environment.TickCount);
                if (report!=null) wire.Send(report);
                if (!engine.Waiting) watch.Stop();
            };
        }

        private void Start()
        {
            int[] config=wire.Read(5000);
            if (config[0]!=PadWire.Configure) throw new InvalidDataException();
            engine.Command(config,Environment.TickCount);
            RawPadInput.Register(Handle);
            var response=new int[PadWire.Words];
            response[0]=PadWire.Ready;
            wire.Send(response);
            new Thread(ReadCommands) { IsBackground=true,Name="Trackpad settings" }.Start();
        }

        private void ReadCommands()
        {
            try
            {
                while (true)
                {
                    int[] data=wire.Read();
                    Invoke(new Action(delegate {
                        engine.Command(data,Environment.TickCount);
                        if (data[0]==PadWire.Resume) RawPadInput.Register(Handle);
                    }));
                }
            }
            catch (Exception e) { Debug.WriteLine(e); }
            finally
            {
                try { BeginInvoke(new Action(Application.ExitThread)); }
                catch (InvalidOperationException) { }
            }
        }

        protected override void WndProc(ref Message m)
        {
            try
            {
                if (m.Msg==0xff)
                {
                    for (var f=RawPadInput.Read(m.LParam); f!=null; f=f.Next)
                    {
                        Point point;
                        if (!GetPhysicalCursorPos(out point)) { wire.Send(engine.DeviceChanged(null)); break; }
                        var data=engine.Frame(f,point.X,point.Y,Environment.TickCount);
                        if (watch.Enabled!=engine.Waiting) watch.Enabled=engine.Waiting;
                        if (data==null) continue;
                        if (data[0]==(int)GestureAction.Down)
                        {
                            long hit=WindowFromPhysicalPoint(point).ToInt64(), front=GetForegroundWindow().ToInt64();
                            data[11]=(int)hit; data[12]=(int)(hit>>32);
                            data[13]=(int)front; data[14]=(int)(front>>32);
                        }
                        wire.Send(data);
                    }
                }
                else if (m.Msg==0xfe)
                {
                    RawPadInput.Forget(m.LParam);
                    wire.Send(engine.DeviceChanged(m.WParam.ToInt64()==1 ? RawPadInput.TransportOf(m.LParam) : null));
                }
            }
            catch (Exception e) { Debug.WriteLine(e); Application.ExitThread(); }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                watch.Dispose(); output.Dispose();
                try { RawPadInput.Register(IntPtr.Zero); } catch (Exception e) { Debug.WriteLine(e); }
            }
            base.Dispose(disposing);
        }
    }
}
#endif
