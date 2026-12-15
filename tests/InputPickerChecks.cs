using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using TrackpadForceClick;

namespace SurfacePenPeek
{
    internal sealed partial class SettingsPanel
    {
        internal void SimulatePen(Point? position)
        {
            listening = true;
            dwell.SetDelay(160);
            OnPen(new PenSample { InRange = position.HasValue, HasPosition = position.HasValue,
                Position = position.GetValueOrDefault() });
        }
        internal string TestStatus { get { return previewStatus.Text; } }
    }
}

namespace KeyboardPeek
{
    internal sealed partial class KeyboardModule
    {
        internal void SimulateKey()
        {
            options = new Settings(Hotkey.Default, true, false);
            ActivatePreview();
        }
    }
}

namespace TrackpadForceClick
{
    internal static partial class CommonPickerSmoke
    {
        // Test the real selection readers and input callbacks without injecting
        // any global keystrokes, moving the pointer or pulsing hardware.
        private static bool SameItem(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        internal static void InputHandoff()
        {
            PeekImageWindow.Prepare();
            string directory = Path.Combine(Path.GetTempPath(), "UnifiedPeek-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string ready = directory + ".ready";
            string keyboardPath = Path.Combine(directory, "Keyboard.txt");
            string penPath = Path.Combine(directory, "Hover.txt");
            File.WriteAllText(keyboardPath, "selected by keyboard");
            File.WriteAllText(penPath, "hovered by pen");
            try
            {
                var info = new ProcessStartInfo(typeof(Checks).Assembly.Location, "--common-picker-fixture open " +
                    Preview.QuoteItemPath(directory) + " " + Preview.QuoteItemPath(ready)) { UseShellExecute = false };
                var hub = new PreviewCoordinator();
                using (var tray = new NotifyIcon())
                using (var keyboard = new KeyboardPeek.KeyboardModule(hub, tray, Path.Combine(directory, "unused")))
                using (var pen = new SurfacePenPeek.SettingsPanel(hub))
                using (var fixture = Process.Start(info))
                {
                    IntPtr dialog = IntPtr.Zero;
                    try
                    {
                        Wait(delegate {
                            long h;
                            if (!long.TryParse(ReadFixtureSignal(ready), out h)) return false;
                            dialog = new IntPtr(h);
                            return Native.IsWindowVisible(dialog) && Native.OwnedBy(dialog, fixture.Id);
                        }, 6500, "picker fixture was not displayed");
                        var root = AutomationElement.FromHandle(dialog);
                        Native.SetForegroundWindow(dialog);
                        var view = root.FindFirst(TreeScope.Descendants, ById("listview"));
                        var list = view.FindFirst(TreeScope.Descendants,
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List));
                        var selected = FindRow(list, keyboardPath);
                        selected.SetFocus();
                        Wait(() => Native.GetForegroundWindow() == dialog, 1800, () =>
                            "foreground unavailable: " + Native.ClassName(Native.GetForegroundWindow()));
                        var selection = (SelectionItemPattern)selected.GetCurrentPattern(SelectionItemPattern.Pattern);
                        selection.Select();
                        var hovered = FindRow(list, penPath);
                        if (Native.GetForegroundWindow() != dialog) selected.SetFocus();
                        Point point = FindPoint(dialog, hovered, hit => IsWithin(hit, hovered));
                        Wait(() => selection.Current.IsSelected && KeyboardPeek.KeyboardSelection.AllowsHotkey(dialog),
                            2000, "keyboard item focus");
                        pen.SimulatePen(point);
                        Wait(() => hub.CurrentInput == PreviewInput.Pen, 4600, () => "hover failed: " + pen.TestStatus);
                        var old = hub.Current;
                        Console.WriteLine("Hover: {0}, expected {1}, selection preserved {2}", old.TestFile, penPath, selection.Current.IsSelected);
                        Require(selection.Current.IsSelected && SameItem(old.TestFile, penPath), "hover preserves keyboard selection");
                        if (Native.GetForegroundWindow() != dialog) selected.SetFocus();
                        Wait(() => Native.GetForegroundWindow() == dialog, 1800, "picker lost focus before keyboard activation");
                        keyboard.SimulateKey();
                        Wait(() => hub.CurrentInput == PreviewInput.Keyboard, 4500,
                            () => "keyboard failed: " + keyboard.PreviewStatus + " foreground=" + Native.ClassName(Native.GetForegroundWindow()));
                        var current = hub.Current;
                        Console.WriteLine("Keyboard: {0}, expected {1}", current.TestFile, keyboardPath);
                        Require(old.IsClosed && SameItem(current.TestFile, keyboardPath), "keyboard takes over with selected item");
                        pen.SimulatePen(null);
                        pen.SimulatePen(point);
                        var delay = Stopwatch.StartNew();
                        Wait(() => delay.ElapsedMilliseconds > 480, 1100, "hover interval elapsed");
                        Require(hub.Current == current && !current.IsClosed && Native.IsWindowVisible(current.WindowHandle),
                            "lift and hover cannot replace retained keyboard selection");
                        if (Native.GetForegroundWindow() != dialog && !current.OwnsForeground(Native.GetForegroundWindow()))
                        {
                            Console.WriteLine("Restoring test dialog after foreground changed to " + Native.ClassName(Native.GetForegroundWindow()));
                            selected.SetFocus();
                            Wait(() => Native.GetForegroundWindow() == dialog, 1600, "dialog lost foreground before keyboard toggle");
                        }
                        keyboard.SimulateKey();
                        Wait(() => hub.Current == null && current.IsClosed, 1300, () => "keyboard toggle: current=" + hub.CurrentInput + " originalClosed=" + current.IsClosed + " foreground=" + Native.ClassName(Native.GetForegroundWindow()));
                        Wait(() => !Native.IsWindowVisible(current.WindowHandle), 1500, "previous window retired");
                        pen.SimulatePen(point);
                        Wait(() => hub.CurrentInput == PreviewInput.Pen, 4500, () => "pen did not resume: " + pen.TestStatus);
                        Require(selection.Current.IsSelected && SameItem(hub.Current.TestFile, penPath), "hover resumes at original target");
                        Console.WriteLine("File dialog: hover on B, shortcut on selected A, delayed lift, blocked hover, toggle, restored hover on B passed.");
                    }
                    finally
                    {
                        hub.Dismiss();
                        if (dialog != IntPtr.Zero && Native.OwnedBy(dialog, fixture.Id))
                            Native.PostMessage(dialog, 0x10, IntPtr.Zero, IntPtr.Zero);
                        if (!fixture.WaitForExit(2800)) fixture.Kill();
                    }
                }
            }
            finally
            {
                File.Delete(ready);
                File.Delete(keyboardPath);
                File.Delete(penPath);
                Directory.Delete(directory);
            }
        }
    }

    internal sealed partial class PreviewSession
    {
        internal string TestFile { get { return selectedFile; } }
    }
}
