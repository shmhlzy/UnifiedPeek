using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal sealed partial class SettingsWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct InputRegistration
        {
            internal ushort Page, Usage;
            internal uint Flags;
            internal IntPtr Window;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRegisteredRawInputDevices([Out] InputRegistration[] devices,
            ref uint count, uint size);

        private static IntPtr Listener(int usage)
        {
            uint size = (uint)Marshal.SizeOf(typeof(InputRegistration));
            var data = new InputRegistration[64];
            uint count = (uint)data.Length;
            if (GetRegisteredRawInputDevices(data, ref count, size) == uint.MaxValue)
                throw new InvalidOperationException("Cannot query input registrations");
            foreach (var entry in data)
                if (entry.Page == 13 && entry.Usage == usage && (entry.Flags & 0x100) != 0)
                    return entry.Window;
            return IntPtr.Zero;
        }

        internal static void HostSmoke()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var prefs = new Preferences { KeyboardEnabled = true, PenEnabled = true, Enabled = true };
            using (var window = new SettingsWindow(true, false, prefs))
            {
                try
                {
                    window.Show();
                    Application.DoEvents();
                    if (!window.tray.Visible || window.Visible || window.settingsTabs.TabCount != 6)
                        throw new InvalidDataException("Hidden startup must own one tray and the settings pages");
                    if (!window.keyLock.Acquired || !window.padLock.Acquired || !window.penLock.Acquired)
                        throw new InvalidDataException("Standalone tool is active or listener unavailable: " +
                            window.keyLock.Acquired + "/" + window.padLock.Acquired + "/" + window.penLock.Acquired);
                    var pad = Listener(5);
                    var pen = Listener(2);
                    if (pad != window.Handle || pen == IntPtr.Zero || pad == pen ||
                        !window.keyboard.Listening || !window.pen.Listening)
                        throw new InvalidDataException("Missing concurrent input listeners");
                    Console.WriteLine("Tray hidden, six pages and concurrent trackpad, pen and keyboard listeners.");
                    prefs.Enabled = false;
                    window.ApplyInputs();
                    if (Listener(5) != IntPtr.Zero || Listener(2) != pen || !window.keyboard.Listening)
                        throw new InvalidDataException("Disabling the pad affected another listener");
                    prefs.Enabled = true;
                    prefs.PenEnabled = false;
                    window.ApplyInputs();
                    if (Listener(5) != pad || Listener(2) != IntPtr.Zero || !window.keyboard.Listening)
                        throw new InvalidDataException("Disabling the pen affected another listener");
                    prefs.PenEnabled = true;
                    prefs.KeyboardEnabled = false;
                    window.ApplyInputs();
                    if (Listener(5) != pad || Listener(2) == IntPtr.Zero || window.keyboard.Listening)
                        throw new InvalidDataException("Disabling hotkeys affected a device");
                    using (var other = new Mutex(false, @"Local\KeyboardPeek"))
                    {
                        prefs.KeyboardEnabled = true;
                        window.ApplyInputs();
                        if (window.keyboard.Listening || !window.pen.Listening || !window.registered)
                            throw new InvalidDataException("Duplicate listener did not yield to standalone app");
                    }
                    window.lastRetry = unchecked(Environment.TickCount - 5000);
                    window.RefreshOverview();
                    if (!window.keyboard.Listening || !window.pen.Listening || !window.registered)
                        throw new InvalidDataException("Retry failed to restore the keyboard");
                    Console.WriteLine("Module stop, restart, standalone conflict and retry passed.");
                }
                finally
                {
                    window.saveTimer.Stop();
                    window.exit = true;
                    window.Close();
                }
                if (window.keyLock.Acquired || window.padLock.Acquired || window.penLock.Acquired ||
                    Listener(5) != IntPtr.Zero || Listener(2) != IntPtr.Zero)
                    throw new InvalidDataException("Shutdown left registrations or locks behind");
                Console.WriteLine("Shutdown released registrations and locks.");
            }
        }
    }
}
