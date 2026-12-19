using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed partial class PreviewSession
    {
        // Simulate just the rare failure to construct an ordinary properties window.
        // All normal readiness checks, dispatch, observation and cleanup stay live.
        internal static PreviewSession AutomaticProbe(string path, string viewer, Func<bool> sameSource)
        {
            var target = new PreviewTarget { ResolvedItem = ShellPreviewItem.FromNames(Path.GetFileName(path), path, path),
                KeyboardSelection = true };
            var session = new PreviewSession(viewer, Console.WriteLine, null) {
                selectedFile = path, openedSnapshot = PreviewFileAvailability.Read(path),
                localWindowFailed = true, target = target,
                preparation = new PreviewPreparation(target, false, ShellSelection.Read, t => sameSource())
            };
            session.OpenPowerToysPreview();
            return session;
        }
    }

    internal static partial class LocalPreviewChecks
    {
        private static bool Presented(Process viewer, string path)
        {
            if (viewer.HasExited) throw new InvalidOperationException("Private Peek exited.");
            viewer.Refresh();
            var state = WarmPeek.InspectPresentation(viewer.MainWindowHandle, viewer.Id, Path.GetFileName(path), null);
            return state == PeekAppearance.VisibleTarget || state == PeekAppearance.VisibleWithoutFocus;
        }

        internal static int RunDesktopPeek(bool elevated)
        {
            if (LoginStartup.IsAdministrator != elevated) return 81;
            Application.EnableVisualStyles();
            ElevationGuard.RememberImage();
            string exe = Preview.PeekPath();
            if (string.IsNullOrEmpty(exe)) return 82;
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"peek-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(folder, "预览 测试 " + Guid.NewGuid().ToString("N") + ".txt");
            string other = Path.ChangeExtension(file, ".upkfixture");
            int step = 20;
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(file,"UnifiedPeek private handoff");
                File.WriteAllText(other,"Properties fallback");
                FallbackRules();
                step = 21;
                using (var pending = new DesktopPeek(file, exe, PreviewFileAvailability.Read(file)))
                {
                    PumpUntil(() => pending.NeedsConfirmation || pending.Completed, 5000, "worker ready");
                    File.AppendAllText(file, "changed");
                    pending.Confirm();
                    PumpUntil(() => pending.Completed, 5000, "rechecked stale target");
                    try { var wrong = pending.Viewer; throw new InvalidOperationException("Changed item opened."); }
                    catch (IOException) { }
                }
                Console.WriteLine("Changed during desktop handoff: declined.");
                step = 22;
                using (var canceled = new DesktopPeek(file, exe, PreviewFileAvailability.Read(file)))
                    PumpUntil(() => canceled.NeedsConfirmation, 5000, "cancel before launch");
                Console.WriteLine("Canceled before dispatch.");
                step = 23;
                Process observed = null;
                try
                {
                    using (var link = new DesktopPeek(file, exe, PreviewFileAvailability.Read(file)))
                    {
                        PumpUntil(() => link.NeedsConfirmation || link.Completed,5000,"connection");
                        link.Confirm();
                        PumpUntil(() => link.Completed, 6000, "private launch");
                        var viewer = link.Viewer;
                        observed = Process.GetProcessById(viewer.Id);
                        PumpUntil(() => Presented(viewer,file),8000,"expected file in private window");
                        Console.WriteLine("Verified independent Peek for a Unicode filename.");
                    }
                    step = 24;
                    Check(observed.WaitForExit(4500), "desktop helper released its private viewer");
                }
                finally { if (observed != null) observed.Dispose(); }
                if (!elevated)
                {
                    // Verify the same properties-only fixture used by the automatic test.
                    using (var link = new DesktopPeek(other,exe,PreviewFileAvailability.Read(other)))
                    {
                        PumpUntil(() => link.NeedsConfirmation || link.Completed,5000,"properties connection");
                        link.Confirm();
                        PumpUntil(() => link.Completed,6000,"properties launch");
                        PumpUntil(() => Presented(link.Viewer,other),8000,"properties-only target");
                        Console.WriteLine("Verified properties-only Peek file.");
                    }
                }
                if (elevated)
                {
                    step = 25;
                    bool valid = true;
                    var stale = PreviewSession.AutomaticProbe(other,exe,()=>valid);
                    try
                    {
                        Check(!stale.IsClosed, "automatic request accepted");
                        valid = false;
                        PumpUntil(()=>stale.IsClosed,6000,"source changed during automatic dispatch");
                        Check(stale.ProcessId==0, "no late viewer after source change");
                    }
                    finally { stale.Close(); }
                    step = 26;
                    var automatic = PreviewSession.AutomaticProbe(other,exe,()=>true);
                    try
                    {
                        PumpUntil(delegate {
                            var state = WarmPeek.InspectPresentation(automatic.WindowHandle,automatic.ProcessId,Path.GetFileName(other),null);
                            return state==PeekAppearance.VisibleTarget || state==PeekAppearance.VisibleWithoutFocus;
                        },10000,"automatic desktop handoff");
                        Check(!automatic.UsedResident, "no resident hotkey");
                    }
                    finally { automatic.Close(); }
                    step = 27;
                    HandoffSmoke(false);
                    step = 28;
                    HandoffSmoke(true);
                }
                Console.WriteLine("Desktop Peek handoff checks passed.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine("Step " + step + ": " + ex); return step; }
            finally
            {
                try { File.Delete(file); File.Delete(other); Directory.Delete(folder, false); }
                catch (IOException ex) { Debug.WriteLine(ex); }
            }
        }
    }
}
