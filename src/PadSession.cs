using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace TrackpadForceClick
{
    // UI ownership, file resolution and rendering stay here in the desktop process.
    internal sealed class PadSession : IDisposable
    {
        private readonly SettingsWindow owner;
        private readonly int[] initial;
        private volatile NamedPipeServerStream server;
        private volatile PadWire wire;
        private volatile bool disposed;
        private int posted;
        private readonly TaskCompletionSource<bool> stopped=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task predecessor;
        internal Task Stopped { get { return stopped.Task; } }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(SafeWaitHandle obj,uint timeout);
        internal bool Ready;

        internal PadSession(SettingsWindow window,int[] settings,Task previous=null)
        {
            predecessor=previous;
            owner=window;
            initial=settings;
        }

        internal void Start()
        {
            new Thread(Run) { IsBackground=true,Name="UnifiedPeek trackpad" }.Start();
        }

        // A previous tray can still own the single-instance task. Retry only
        // while the same pipe is awaiting connection. Never stop a foreign task.
        internal static string Connect(Func<string> start,Func<int,bool> wait,Func<bool> canceled)
        {
            string expected=null;
            foreach (int delay in new[]{350,500,800,1200,5150})
            {
                if (canceled()) throw new OperationCanceledException();
                string path=start();
                if (path==null || (expected!=null && !string.Equals(expected,path,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("未找到本包有效的妙控板授权");
                expected=path;
                if (wait(delay)) return expected;
            }
            throw new IOException("妙控板助手连接超时。");
        }

        private void Run()
        {
            string error="连接中断";
            SafeWaitHandle helper=null;
            try
            {
                if (predecessor!=null) predecessor.Wait(2000);
                if (disposed) return;
                string package=PortableData.Executable;
                using (var pipe=ElevatedPipe.CreateServer(PadWire.Name(PadWire.PackageId(package))))
                {
                    server=pipe;
                    if (disposed) return;
                    var connection=ElevatedPipe.WaitForConnection(pipe);
                    string path=Connect(()=>ElevatedLoginTask.StartPad(LoginStartup.CurrentSid(),package),
                        ms=>connection.Wait(ms),()=>disposed);
                    if (disposed) return;
                    if (!PadWire.VerifyPeer(pipe,false,path)) throw new IOException("无法确认助手连接");
                    helper=PadWire.ClientExit(pipe);
                    using (var link=new PadWire(pipe))
                    {
                        wire=link;
                        if (disposed) return;
                        // Enable feedback only after the current UI has accepted this connection.
                        initial[2]=0;
                        link.Send(initial);
                        int[] hello=link.Read(5000);
                        if (hello[0]!=PadWire.Ready) throw new InvalidDataException();
                        Post(hello);
                        while (!disposed) Post(link.Read());
                    }
                }
            }
            catch (Exception e) { error=e.GetBaseException().Message; }
            finally
            {
                using (helper) if (helper!=null && !helper.IsInvalid) WaitForSingleObject(helper,1500);
                stopped.TrySetResult(true);
                if (!disposed) try { owner.BeginInvoke(new Action(()=>owner.PadOffline(this,error))); }
                    catch (InvalidOperationException) { }
            }
        }

        private void Post(int[] data)
        {
            if (Interlocked.Increment(ref posted)>128) throw new IOException("妙控板输入队列超时");
            owner.BeginInvoke(new Action(delegate {
                Interlocked.Decrement(ref posted);
                if (!disposed) owner.PadEvent(this,data);
            }));
        }

        internal void Send(int[] data)
        {
            var link=wire;
            if (link!=null && Ready && !disposed) link.Send(data);
        }

        public void Dispose()
        {
            disposed=true;
            var link=wire;
            if (link!=null) link.Dispose();
            var pipe=server;
            if (pipe!=null) pipe.Dispose();
        }

        internal static int[] Settings(int epoch,Preferences p,ClickProfile usb,ClickProfile bluetooth)
        {
            var data=new int[PadWire.Words];
            data[0]=PadWire.Configure; data[1]=epoch;
            data[2]=p.Enabled ? (p.GlobalHaptics ? 1 : 0)|(p.PreviewEnabled ? 2 : 0) : 0;
            Encode(data,3,usb,p);
            Encode(data,8,bluetooth,p);
            return data;
        }

        private static void Encode(int[] m,int i,ClickProfile profile,Preferences p)
        {
            var custom=profile.CustomSettings;
            m[i]=custom!=null ? -2 : profile.Index+(profile.Quiet ? 4 : 0);
            m[i+1]=profile.Threshold; m[i+2]=profile.Rise;
            m[i+3]=custom!=null ? custom.SecondStrength : p.Strength;
            m[i+4]=custom!=null ? custom.DeepReleaseStrength : p.ReleaseStrength;
        }
    }

    internal sealed partial class SettingsWindow
    {
        private PadSession padSession;
        private Task lastPadStop;
        private int padEpoch=1, padSerial;
        private bool padDeep, padGap, padFailed, removingPad;
        private bool PadElevated { get { return padSession!=null && padSession.Ready; } }
        private bool PadRequested { get { return !removingPad && appliedStartup!=null && appliedStartup.Administrator; } }
        private bool IsDeep { get { return padSession!=null ? padDeep : gesture.IsDeep; } }
        private bool WaitingContact { get { return padSession!=null ? padGap : gesture.WaitingForHeldContact; } }

        private int[] CurrentPadSettings()
        {
            return PadSession.Settings(padEpoch,prefs,driverProfiles[0],driverProfiles[1]);
        }

        private void SendPad(int kind)
        {
            if (padSession==null) return;
            int[] packet=new int[PadWire.Words];
            packet[0]=kind; packet[1]=padEpoch; packet[2]=padSerial;
            padSession.Send(packet);
        }

        private void ResetAgent()
        {
            if (padSession==null) return;
            padGap=padDeep=false;
            ++padEpoch;
            SendPad(PadWire.Reset);
        }

        private void UpdatePadPermission()
        {
            startAsAdministrator.Detail=PadElevated ? "助手已提权 · 文件预览为普通权限" :
                padSession!=null ? "正在连接妙控板助手…" :
                padFailed ? (registered ? "助手未连接 · 已回到普通权限" : "助手和普通权限监听均未启动") :
                PadRequested ? "已授权 · 妙控板启用时生效" : "按压识别和文件预览均使用普通权限";
        }

        private void RestartPad()
        {
            if (!ready || exit || layoutOnly || inputsDisposed) return;
            StopPadListener();
            ResetCycle();
            hasFrame=button=false; lastDevice=IntPtr.Zero; pressure=contacts=0;
            padFailed=false;
            ApplyInputs();
            UpdatePadPermission();
        }

        internal void PadOffline(PadSession session,string error)
        {
            if (session!=padSession || exit || inputsDisposed) return;
            StopPadListener();
            ResetCycle();
            padFailed=true;
            hasFrame=button=false; lastDevice=IntPtr.Zero; pressure=contacts=0;
            RegisterPad();
            UpdatePadPermission();
            Report("妙控板助手启动或连接失败，已尝试普通权限监听。可关闭再开启妙控板重试。"+error);
        }

        private static IntPtr HandleAt(int[] m,int i)
        {
            return new IntPtr(((long)m[i+1]<<32)|(uint)m[i]);
        }

        internal void PadEvent(PadSession source,int[] m)
        {
            if (source!=padSession || !registered || exit || inputsDisposed) return;
            try
            {
                if (m[0]==PadWire.Ready)
                {
                    source.Ready=true;
                    source.Send(CurrentPadSettings());
                    UpdatePadPermission();
                    UpdatePadControls();
                    return;
                }
                if (m[0]==PadWire.FeedbackFailed)
                {
                    Report("妙控板助手未能完成振动，请检查设备连接。"); return;
                }
                if (m[0]==PadWire.Devices)
                {
                    RawPadInput.ForgetAll();
                    if (m[1]!=padEpoch) return;
                    gesture.Reset(); EndPress(); CancelPendingRetainedPreview();
                    hasFrame=button=padDeep=padGap=false; contacts=pressure=0; lastDevice=IntPtr.Zero;
                    if (m[2]!=0) ReconnectDriverProfile(m[2]==2,DriverSettingsStore.Read());
                    lastProbeTick=unchecked(Environment.TickCount-7000);
                    return;
                }
                if (m[1]!=padEpoch) return;
                if ((uint)m[0]>(uint)GestureAction.Cancelled) throw new InvalidDataException();
                padSerial=m[2]; padDeep=(m[10]&PadWire.Deep)!=0; padGap=(m[10]&PadWire.Gap)!=0;
                HandlePadFrame(new PadFrame { Device=HandleAt(m,6), Pressure=m[8], Count=m[9],
                    Button=(m[10]&PadWire.Button)!=0, Bluetooth=(m[10]&PadWire.Bluetooth)!=0 },m);
            }
            catch (Exception e) { ResetCycle(); Report("设备或预览暂不可用："+e.Message); }
        }
    }
}
