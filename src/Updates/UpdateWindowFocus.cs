using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    // The ordinary update process has no WinForms owner in the elevated tray.
    // Let the foreground settings window activate only the dialog for this check.
    internal static class UpdateWindowFocus
    {
        private delegate bool WindowCallback(IntPtr window, IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr state);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern bool SetProp(IntPtr window, string key, IntPtr value);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr window, string key);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr RemoveProp(IntPtr window, string key);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);

        private static string Key(string session) { return "UnifiedPeek.UpdateWindow." + session; }

        internal static Rectangle WorkArea(int parent)
        {
            IntPtr active = Native.GetForegroundWindow();
            return parent > 0 && Native.OwnedBy(active, parent)
                ? Screen.FromHandle(active).WorkingArea : Screen.PrimaryScreen.WorkingArea;
        }

        internal static void Register(Form form, string session, int parent)
        {
            IntPtr hwnd = form.Handle;
            string key = Key(session);
            if (SetProp(hwnd, key, new IntPtr(parent)))
                form.FormClosed += delegate { RemoveProp(hwnd, key); };
            if (Native.OwnedBy(Native.GetForegroundWindow(), parent)) form.Activate();
        }

        internal static IntPtr Find(string session)
        {
            string key = Key(session);
            var owner = new IntPtr(UpdateRunner.Pid);
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hwnd, IntPtr state) {
                uint pid;
                if (GetProp(hwnd, key) != owner || !Native.IsWindowVisible(hwnd) ||
                    Native.GetWindowThreadProcessId(hwnd, out pid) == 0 ||
                    !string.Equals(ElevatedPipe.ProcessImage((int)pid), PortableData.Executable,
                        StringComparison.OrdinalIgnoreCase)) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        internal static Point Center(Rectangle owner, Size dialog, Rectangle area)
        {
            int x = owner.Left + (owner.Width - dialog.Width) / 2;
            int y = owner.Top + (owner.Height - dialog.Height) / 2;
            return new Point(Math.Max(area.Left, Math.Min(x, area.Right - dialog.Width)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - dialog.Height)));
        }

        internal static void Show(Form settings, string session, bool firstShow)
        {
            if (!settings.Visible || settings.WindowState == FormWindowState.Minimized) return;
            IntPtr window = Find(session);
            if (window == IntPtr.Zero) return;
            IntPtr active = Native.GetForegroundWindow();
            // A slow launch must not steal focus if the user moved to another app.
            bool activate = !firstShow || active == settings.Handle || active == window;
            IntPtr insertAfter = IntPtr.Zero;
            if (!activate)
            {
                // Keep intervening apps in front. Insert immediately above settings
                // only if the dialog is still below it in the Z order.
                if (!Above(settings.Handle, window)) return;
                insertAfter = GetWindow(settings.Handle, 3); // GW_HWNDPREV
            }
            const uint noSize = 1, noMove = 2, noActivate = 0x10, noOwnerOrder = 0x200, asyncPosition = 0x4000;
            uint flags = noSize | noActivate | noOwnerOrder | asyncPosition;
            Point at = Point.Empty;
            Native.Rect bounds;
            if (IsIconic(window)) ShowWindowAsync(window, 9); // SW_RESTORE
            if (firstShow && Native.GetWindowRect(window, out bounds))
                at = Center(settings.Bounds, new Size(bounds.Right-bounds.Left, bounds.Bottom-bounds.Top),
                    Screen.FromControl(settings).WorkingArea);
            else flags |= noMove;
            // HWND_TOP raises it once, without making it a persistent topmost window.
            Native.SetWindowPos(window, insertAfter, at.X, at.Y, 0, 0, flags);
            if (activate) Native.SetForegroundWindow(window);
        }

        internal static bool Above(IntPtr upper, IntPtr lower)
        {
            bool above = false;
            EnumWindows(delegate(IntPtr hwnd, IntPtr state) {
                if (hwnd == upper) above = true;
                return !above && hwnd != lower;
            }, IntPtr.Zero);
            return above;
        }
    }
}
