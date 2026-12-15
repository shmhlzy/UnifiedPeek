using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal static partial class LocalPreviewChecks
    {
        // Keep UI callbacks under the test's control, including completions after cancellation.
        internal static int RunOwnership()
        {
            int count = 0;
            Action<bool, string> verify = (ok, name) => { Check(ok, name); count++; };
            var hub = new PreviewCoordinator();
            int stops = 0;
            hub.ExplicitRequested += delegate { stops++; };
            verify(hub.CanHover, "idle hover");
            foreach (PreviewInput first in Enum.GetValues(typeof(PreviewInput)))
            foreach (PreviewInput second in Enum.GetValues(typeof(PreviewInput)))
            {
                var request = hub.Begin(first);
                Action present = null;
                var initial = request.Open(show => { present = show; return new PreviewSession(null, null, null); });
                verify(request.Pending && hub.LoadingInput == first && hub.Current == null, "reserve on intent");
                if (first != PreviewInput.Pen)
                    verify(hub.Begin(PreviewInput.Pen) == null && request.Pending, "no hover during active load");
                present();
                verify(hub.Current == initial && request.Active && hub.CurrentInput == first, "first presentation");
                var next = hub.Begin(second);
                if (second == PreviewInput.Pen && first != PreviewInput.Pen)
                {
                    verify(next == null && !initial.IsClosed && request.Active, "retained explicit view rejects pen");
                    initial.Close();
                    continue;
                }
                verify(next.Pending && request.Active, "do not close visible file during lookup");
                next.Open(delegate { return null; });
                verify(!next.Pending && request.Active && !initial.IsClosed, "invalid surface preserves file");
                next = hub.Begin(second);
                var failed = next.Open(delegate { return new PreviewSession(null, null, null); });
                failed.Close();
                verify(request.Active && !next.Pending && !initial.IsClosed, "late failure preserves file");
                next = hub.Begin(second);
                Action ready = null;
                var incoming = next.Open(show => { ready = show; return new PreviewSession(null, null, null); });
                ready();
                verify(initial.IsClosed && !request.Active && next.Active, "only the latest successful presentation wins");
                request.Cancel();
                initial.Close();
                present();
                if (first != second) hub.Dismiss(first);
                verify(hub.Current == incoming && !incoming.IsClosed, "stale release, completion and module shutdown");
                incoming.Close();
                verify(hub.CanHover && hub.Current == null, "manual close frees ownership");
            }
            var hover = hub.Begin(PreviewInput.Pen);
            Action late = null;
            var hoverSession = hover.Open(show => { late = show; return new PreviewSession(null, null, null); });
            var deep = hub.Begin(PreviewInput.Trackpad);
            verify(hoverSession.IsClosed && deep.Pending, "deep press preempts pending hover");
            var key = hub.Begin(PreviewInput.Keyboard);
            late();
            verify(!deep.Pending && key.Pending && hub.Current == null, "keyboard preempts activation retry");
            verify(deep.Open(delegate { throw new InvalidOperationException(); }) == null, "superseded retry cannot resolve");
            deep.Cancel();
            verify(!hub.CanHover && key.Pending && stops > 0, "late physical release cannot release keyboard priority");
            hub.Dismiss();
            verify(!key.Pending && hub.CanHover, "tray dismiss cancels pending work");
            var same = hub.Begin(PreviewInput.Keyboard);
            try { same.Open(delegate { throw new IOException(); }); }
            catch (IOException) { }
            verify(hub.CanHover && !same.Pending, "exception releases reservation");

            string lockName = @"Local\UnifiedPeek.Tests." + Guid.NewGuid().ToString("N");
            using (var one = new InputLock(lockName))
            using (var two = new InputLock(lockName))
            {
                verify(one.TryAcquire() && !two.TryAcquire(), "standalone input is left alone");
                one.Dispose();
                verify(two.TryAcquire(), "automatic retry after standalone exit");
            }
            Console.WriteLine("Preview ownership: {0} checks passed.", count);
            return count;
        }

        internal static void OwnershipWindows()
        {
            var hub = new PreviewCoordinator();
            using (var files = new Fixtures())
            {
                var area = Screen.PrimaryScreen.WorkingArea;
                var anchor = new Rectangle(area.Left + 50, area.Top + 70, 40, 32);
                try
                {
                    var hover = hub.Begin(PreviewInput.Pen);
                    var pen = hover.Open(present => {
                        var target = new PreviewTarget {
                            Point = anchor.Location, ImageAnchor = anchor, HoverPosition = () => anchor.Location,
                            HoverBounds = new System.Windows.Rect(anchor.Left, anchor.Top, anchor.Width, anchor.Height),
                            ResolvedItem = ShellPreviewItem.FromNames(Path.GetFileName(files.Text), files.Text, files.Text)
                        };
                        var prep = new PreviewPreparation(target, false,
                            delegate(PreviewTarget t, AutomationElement e, out SelectionIssue issue) {
                                issue = SelectionIssue.None;
                                return files.Text;
                            }, delegate { return true; });
                        return PreviewSession.Resolve(target, prep, null, null, null, present);
                    });
                    IntPtr window = WaitForLocalWindow(pen);
                    PumpUntil(() => TextFixtureVisible(window), 3500, "hover opens local text");
                    Check(hover.Active && pen.TryKeepAfterHover(delegate { }), "retain pen view");
                    var deep = hub.Begin(PreviewInput.Trackpad);
                    var pad = deep.Open(present => Resolve(files.RawImage, anchor, null, beforeOpening: present));
                    Check(hub.Begin(PreviewInput.Pen) == null, "pen blocked while image loads");
                    Check(pad.KeepAfterRelease() && pad.AwaitingRetainedPresentation, "early release retains pending image");
                    window = WaitForLocalWindow(pad);
                    PumpUntil(() => ImageIs(Root(window), true), 4500, "pad shows image");
                    Check(pen.IsClosed && deep.Active && hub.CoveringWindow == window, "pad takes over hover");
                    var invalid = hub.Begin(PreviewInput.Keyboard);
                    var blank = invalid.Open(present => {
                        var target = new PreviewTarget { KeyboardSelection = true };
                        var prep = new PreviewPreparation(target, false,
                            delegate(PreviewTarget t, AutomationElement e, out SelectionIssue issue) {
                                issue = SelectionIssue.Blank;
                                return null;
                            }, delegate { return true; });
                        return PreviewSession.Resolve(target, prep, null, null, null, present);
                    });
                    PumpUntil(() => blank.IsClosed, 2200, "blank keyboard selection rejected");
                    Check(deep.Active && Native.IsWindowVisible(window), "failed handoff leaves the retained image");
                    var key = hub.Begin(PreviewInput.Keyboard);
                    var keyboard = key.Open(present => Resolve(files.Text, anchor, null, beforeOpening: present));
                    window = WaitForLocalWindow(keyboard);
                    PumpUntil(() => TextFixtureVisible(window), 3500, "keyboard displays its own text");
                    Check(key.Active && pad.IsClosed && keyboard.KeepAfterRelease(), "keyboard takeover and retention");
                    deep.Cancel();
                    pen.Close();
                    Check(!pad.KeepAfterRelease() && hub.Begin(PreviewInput.Pen) == null, "stale release and new hover ignored");
                    Check(hub.Current == keyboard && Native.IsWindowVisible(window), "keyboard survives delayed input");
                    var again = hub.Begin(PreviewInput.Trackpad);
                    var newer = again.Open(present => Resolve(files.Text, anchor, null, beforeOpening: present));
                    window = WaitForLocalWindow(newer);
                    keyboard.Close();
                    Check(again.Active && !newer.IsClosed && Native.IsWindowVisible(window), "keyboard release cannot close new pad preview");
                    hub.Dismiss();
                    PumpUntil(() => !Native.IsWindowVisible(window), 1800, "tray dismiss closes the final window");
                    Check(hub.CanHover && newer.IsClosed, "hover can resume");
                }
                finally { hub.Dismiss(); PeekImageWindow.DismissActive(); }
            }
            Console.WriteLine("Live windows passed: pen -> trackpad -> rejected keyboard -> keyboard -> trackpad -> dismiss.");
        }
    }
}
