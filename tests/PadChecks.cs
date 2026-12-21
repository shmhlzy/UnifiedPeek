using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.Principal;

namespace TrackpadForceClick
{
    // A synthetic pressure source, simulated motor and real cross-process pipes.
    // Never register a task, request elevation, listen to a device or issue IOCTLs.
    internal static class PadChecks
    {
        private static int count;
        private static void Check(bool value,string label)
        {
            if (!value) throw new InvalidDataException("Pad: "+label);
            ++count;
        }

        private static PadFrame Sample(int pressure,bool down=true,bool bluetooth=true)
        {
            return new PadFrame { Device=new IntPtr(bluetooth ? 91 : 72), Bluetooth=bluetooth, Valid=true,
                Id=1, Count=1, Pressure=pressure, Button=down, X=500, Y=200 };
        }

        private static int[] Message(int kind,int epoch,int serial=0)
        {
            var m=new int[PadWire.Words]; m[0]=kind; m[1]=epoch; m[2]=serial; return m;
        }

        private static void Gestures()
        {
            var p=new Preferences();
            var stock=ClickProfile.Preset(1,false);
            var custom=ClickProfile.Custom(new CustomClickSettings { Threshold=160,Rise=70,SecondStrength=68 });
            int press=0, release=0, level=0;
            using (var h=new Haptics(null,(device,bt)=>device.ToInt64()==(bt ? 91 : 72),
                (strength,bt,up,permit)=>{
                    if (!permit()) return 995;
                    if (up) release++; else press++;
                    level=strength; return 0;
                },(wave,bt,up,permit)=>{
                    if (!permit() || wave!=(up ? stock.DeepRelease : stock.DeepPress)) return 995;
                    if (up) release++; else press++;
                    return 0;
                }))
            {
                var engine=new PadEngine(h);
                var cfg=PadSession.Settings(1,p,custom,stock);
                engine.Command(cfg,0);
                int[] a=engine.Frame(Sample(60),10,20,1);
                Check(a[0]==(int)GestureAction.Down && a[4]==10 && a[5]==20,"initial location");
                Check(engine.Frame(Sample(190,true,false),10,20,2)==null,"do not mix devices");
                int[] b=engine.Frame(Sample(175),10,20,4);
                Check(b[0]==(int)GestureAction.Deep && a[2]==b[2] && (b[10]&PadWire.Deep)!=0,"one deep event");
                Check(h.WaitForIdle(1500) && press==1 && release==0,"global press independent of preview");
                engine.Command(Message(PadWire.Presented,1,b[2]),5);
                engine.Frame(Sample(219),10,20,6);
                int[] back=engine.Frame(Sample(120),10,20,7);
                Check(back[0]==(int)GestureAction.DeepRelease && back[15]==219,"deep release and unthrottled peak");
                Check(h.WaitForIdle(1500) && press==1 && release==1,"one return pulse");
                Check(engine.Frame(Sample(0,false),10,20,10)[0]==(int)GestureAction.Up,"physical up");
                p.GlobalHaptics=false;
                cfg=PadSession.Settings(2,p,custom,stock);
                engine.Command(cfg,11);
                engine.Frame(Sample(70,true,false),10,20,12);
                b=engine.Frame(Sample(170,true,false),10,20,14);
                engine.Command(Message(PadWire.Presented,1,b[2]),15);
                engine.Command(Message(PadWire.Presented,2,a[2]),16);
                Check(h.WaitForIdle(1500) && press==1,"ignore stale acknowledgements");
                engine.Command(Message(PadWire.Presented,2,b[2]),17);
                engine.Command(Message(PadWire.Presented,2,b[2]),18);
                Check(h.WaitForIdle(1500) && press==2 && level==68,"only once on preview success");
                var gap=Sample(0,true,false); gap.Count=0;
                engine.Frame(gap,10,20,19);
                Check(engine.Waiting && engine.Timeout(130)==null,"held contact grace");
                Check(engine.Timeout(140)[0]==(int)GestureAction.Cancelled,"expired contact");
                engine.Frame(Sample(0,false,false),10,20,141);
                engine.Frame(Sample(60),10,20,142);
                b=engine.Frame(Sample(180),10,20,143);
                engine.Command(Message(PadWire.Reset,3),144);
                engine.Command(Message(PadWire.Presented,2,b[2]),145);
                Check(h.WaitForIdle(1500) && press==2,"reset cancels pending vibration");
                engine.DeviceChanged(true);
                p.GlobalHaptics=true; p.PreviewEnabled=false;
                engine.Command(PadSession.Settings(4,p,custom,ClickProfile.Fallback(p)),146);
                engine.Frame(Sample(65),10,20,147);
                engine.Frame(Sample(210),10,20,148);
                Check(h.WaitForIdle(1500) && press==3 && level==p.Strength,"calibration without preview");
                engine.Frame(Sample(120),10,20,149);
                Check(h.WaitForIdle(1500) && release==2 && level==p.ReleaseStrength,"calibrated return");
                engine.Frame(Sample(0,false),10,20,150);
                engine.Frame(Sample(60),10,20,151);
                Check(engine.Frame(Sample(195),20,20,152)[0]==(int)GestureAction.Cancelled,"drag cannot trigger");
                Check(h.WaitForIdle(1500) && press==3,"no pulse on drag");
                foreach (int index in new[]{2,3,4,5,6,7,8})
                {
                    int[] bad=(int[])cfg.Clone(); bad[index]=int.MaxValue;
                    bool rejected=false;
                    try { engine.Command(bad,160); } catch (InvalidDataException) { rejected=true; }
                    Check(rejected,"reject out-of-range setting "+index);
                }
                engine.Command(Message(PadWire.Resume,5),165);
                a=engine.Frame(Sample(80),22,33,166);
                Check(a[0]==(int)GestureAction.Down && a[1]==5 && a[15]==80,"first press after resume");
                engine.Command(Message(PadWire.Reset,6),167);
                Check(engine.Frame(Sample(220),22,33,168)==null && press==3,"reset does not rearm a held press");
                bool unknown=false;
                try { engine.Command(Message(50,4),161); } catch(InvalidDataException) { unknown=true; }
                Check(unknown,"no general commands");
            }
        }

        internal static int Child(string nonce)
        {
            Guid id;
            if (!Guid.TryParseExact(nonce,"N",out id)) return 2;
            using (var pipe=new NamedPipeClientStream(".","UnifiedPeek.Test."+nonce,PipeDirection.InOut,
                PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous))
            {
                pipe.Connect(3000);
                string expected=PadWire.PackageId(typeof(PadChecks).Assembly.Location);
                if (!PadWire.VerifyPeer(pipe,true,expected) || PadWire.VerifyPeer(pipe,true,new string('0',64))) return 3;
                using (var output=new Haptics(null,(dev,bt)=>false,(n,bt,up,can)=>995))
                using (var wire=new PadWire(pipe))
                {
                    var engine=new PadEngine(output);
                    engine.Command(wire.Read(3000),0);
                    wire.Send(engine.Frame(Sample(60),19,22,1));
                    wire.Send(engine.Frame(Sample(180),19,22,2));
                    wire.Send(engine.Frame(Sample(0,false),19,22,3));
                    try { wire.Read(4000); } catch (IOException) { return 0; }
                    return 4;
                }
            }
        }

        private static void Transport()
        {
            string id=Guid.NewGuid().ToString("N");
            string app=typeof(PadChecks).Assembly.Location;
            using (var server=ElevatedPipe.CreateServer("UnifiedPeek.Test."+id))
            using (var process=Process.Start(new ProcessStartInfo(app,"--pad-child "+id) {
                UseShellExecute=false, CreateNoWindow=true }))
            {
                Check(ElevatedPipe.WaitForConnection(server).Wait(5000),"child handshake");
                Check(PadWire.VerifyPeer(server,false,app) && !PadWire.VerifyPeer(server,false,app+"other"),"verify peer image");
                using (var wire=new PadWire(server))
                {
                    var p=new Preferences { GlobalHaptics=false };
                    wire.Send(PadSession.Settings(257,p,ClickProfile.Preset(3,false),ClickProfile.Preset(0,true)));
                    foreach (var action in new[]{GestureAction.Down,GestureAction.Deep,GestureAction.Up})
                    {
                        var m=wire.Read(5000);
                        Check(m[0]==(int)action && m[1]==257 && m[2]==1 && m[4]==19 && m[5]==22,
                            "pipe preserves event order and coordinates");
                    }
                }
                Check(process.WaitForExit(5000) && process.ExitCode==0,"disconnect stops input helper");
            }
        }

        private static void AccessDenied()
        {
            foreach (bool com in new[]{false,true})
            using (var done=new System.Threading.ManualResetEventSlim())
            {
                var target=new PreviewTarget { CommonPicker=true };
                var prepared=new PreviewPreparation(target,false,
                    delegate(PreviewTarget item,System.Windows.Automation.AutomationElement cached,out SelectionIssue issue) {
                        if (com) throw new System.Runtime.InteropServices.COMException("denied",unchecked((int)0x80070005));
                        throw new UnauthorizedAccessException();
                    },t=>true);
                SelectionResult result=null;
                prepared.Resolve(target,selection=>{result=selection; done.Set();});
                Check(done.Wait(2500) && result.Issue==SelectionIssue.PickerAccessDenied && result.Path==null &&
                    result.Failure==null && SelectionWakeRetry.Delay(result.Issue,1,0)==0,"picker access denial is final");
                prepared.Cancel();
            }
        }

        private static void Payload()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"pad-test-"+Guid.NewGuid().ToString("N"));
            string id=ElevatedLoginTask.PadId(),dir=Path.Combine(root,id);
            Directory.CreateDirectory(dir);
            string exe=Path.Combine(dir,PadWire.Image);
            using (var r=typeof(PadChecks).Assembly.GetManifestResourceStream(PadWire.Image))
            using (var f=File.Create(exe)) r.CopyTo(f);
            Action<string> verify=name=>Check(name==dir || name==exe,"single file payload");
            Check(ElevatedLoginTask.ReadCopy(dir,id,verify,verify).Single()==exe,"helper is the only protected file");
            string extra=Path.Combine(dir,"UnifiedPeek.exe");
            File.WriteAllText(extra,"fixture");
            bool refused=false;
            try { ElevatedLoginTask.ReadCopy(dir,id,verify,verify); } catch(IOException) { refused=true; }
            Check(refused,"reject a second executable in helper folder");
            File.Delete(extra);
            ElevatedLoginTask.DeleteCopy(dir,id,verify,verify);
            Check(!Directory.Exists(dir),"cleanup handles the single file layout");
            Directory.Delete(root,false);
        }

        internal static int Run()
        {
            count=0;
            Check(Program.AllowsPreview(false,true,true) && !Program.AllowsPreview(true,true,true) &&
                !Program.AllowsPreview(false,false,true) && !Program.AllowsPreview(false,true,false),"elevated or unknown token refused");
            foreach(var arg in new[]{"--tray","--scheduled-manual","--elevated-launch","--preview-desktop",
                "--trackpad-pdf-raster","--trackpad-dwg-raster","--preview-emf-raster","--check-update","--apply-update","--cleanup",PadWire.Switch})
                Check(!Program.DispatchMaintenance(new[]{arg}),"reject elevated "+arg);
            using (var resource=typeof(PadChecks).Assembly.GetManifestResourceStream(PadWire.Image))
            using (var buffer=new MemoryStream())
            {
                resource.CopyTo(buffer);
                var image=Assembly.Load(buffer.ToArray());
                Check(image.GetReferencedAssemblies().All(a=>new[]{"mscorlib","System","System.Core","System.Drawing",
                    "System.Windows.Forms"}.Contains(a.Name)),"no preview dependencies");
                Check(image.EntryPoint.DeclaringType.Name=="PadAgent","separate helper entry");
                Check(image.GetType("TrackpadForceClick.Program")==null && image.GetType("TrackpadForceClick.Preview")==null &&
                    image.GetType("TrackpadForceClick.LoginStartup")==null,"no tray, preview or task installer");
            }
            Gestures();
            AccessDenied();
            Payload();
            if (!LoginStartup.IsAdministrator) Transport();
            Console.WriteLine("Pad isolation: {0} checks passed.",count);
            return count;
        }
    }
}
