using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal static class SystemPointer
    {
        private const int IdcHand = 32649;

        [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
        private static extern IntPtr LoadCursor(IntPtr instance, IntPtr resource);

        // .NET Framework's WinForms hand is a fixed-size embedded cursor. The
        // predefined Windows hand follows the system cursor scheme, just like
        // the arrow. The shared native handle is owned by Windows.
        internal static readonly Cursor Hand = LoadHand();

        private static Cursor LoadHand()
        {
            IntPtr handle = LoadCursor(IntPtr.Zero, new IntPtr(IdcHand));
            return handle == IntPtr.Zero ? Cursors.Default : new Cursor(handle);
        }
    }
}
