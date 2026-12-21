using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using TrackpadForceClick;

namespace KeyboardPeek
{
    [Flags]
    internal enum Modifiers : uint { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

    internal struct Hotkey : IEquatable<Hotkey>
    {
        internal static readonly Hotkey Default = new Hotkey(Modifiers.Ctrl | Modifiers.Alt, Keys.Space);
        internal readonly Modifiers Modifiers;
        internal readonly Keys Key;

        internal Hotkey(Modifiers modifiers, Keys key) { Modifiers = modifiers; Key = key; }

        internal static Hotkey FromKeyData(Keys data)
        {
            Modifiers modifiers = Modifiers.None;
            if ((data & Keys.Control) != 0) modifiers |= Modifiers.Ctrl;
            if ((data & Keys.Alt) != 0) modifiers |= Modifiers.Alt;
            if ((data & Keys.Shift) != 0) modifiers |= Modifiers.Shift;
            if (Native.GetAsyncKeyState((int)Keys.LWin) < 0 || Native.GetAsyncKeyState((int)Keys.RWin) < 0)
                modifiers |= Modifiers.Win;
            return new Hotkey(modifiers, data & Keys.KeyCode);
        }

        internal static bool IsModifier(Keys key)
        {
            return key == Keys.ControlKey || key == Keys.LControlKey || key == Keys.RControlKey ||
                key == Keys.Menu || key == Keys.LMenu || key == Keys.RMenu ||
                key == Keys.ShiftKey || key == Keys.LShiftKey || key == Keys.RShiftKey ||
                key == Keys.LWin || key == Keys.RWin;
        }

        internal string ValidationError
        {
            get
            {
                if (Modifiers == Modifiers.None || IsModifier(Key)) return "请输入至少一个修饰键和一个主键。";
                if ((Modifiers & ~(Modifiers.Alt | Modifiers.Ctrl | Modifiers.Shift | Modifiers.Win)) != 0 || !IsMainKey(Key))
                    return "请选择字母、数字、空格、功能键或其他标准键盘按键。";
                if (Modifiers == Modifiers.Alt)
                    return "单独使用 Alt 容易激活窗口菜单，请同时使用 Ctrl 或 Shift。";
                if ((Modifiers & Modifiers.Win) != 0 || Key == Keys.F12 || IsReserved)
                    return "Windows 或文件窗口使用了这个组合，请换一组键。";
                return null;
            }
        }

        private static bool IsMainKey(Keys key)
        {
            return key >= Keys.A && key <= Keys.Z || key >= Keys.D0 && key <= Keys.D9 ||
                key >= Keys.NumPad0 && key <= Keys.Divide || key >= Keys.F1 && key <= Keys.F24 ||
                key >= Keys.Prior && key <= Keys.Down || key >= Keys.Oem1 && key <= Keys.Oemtilde ||
                key >= Keys.OemOpenBrackets && key <= Keys.OemQuotes || key == Keys.OemBackslash ||
                key == Keys.Space || key == Keys.Tab || key == Keys.Escape || key == Keys.Enter ||
                key == Keys.Delete || key == Keys.Insert || key == Keys.Back;
        }

        private bool IsReserved
        {
            get
            {
                const Modifiers ctrlAlt = Modifiers.Ctrl | Modifiers.Alt;
                const Modifiers ctrlShift = Modifiers.Ctrl | Modifiers.Shift;
                if (Key == Keys.Tab || Key == Keys.Escape) return true;
                if ((Modifiers & ctrlAlt) == ctrlAlt && Key == Keys.Delete) return true;
                bool selectionNavigation = Key == Keys.Prior || Key == Keys.Next ||
                    Key == Keys.End || Key == Keys.Home || Key >= Keys.Left && Key <= Keys.Down;
                if (Modifiers == Modifiers.Shift)
                    return Key == Keys.F10 || Key == Keys.Delete || Key == Keys.Insert || Key == Keys.Enter ||
                        Key == Keys.Space || Key == Keys.Back || selectionNavigation ||
                        Key >= Keys.A && Key <= Keys.Z || Key >= Keys.D0 && Key <= Keys.D9 ||
                        Key >= Keys.Oem1 && Key <= Keys.OemBackslash;
                if (Modifiers == ctrlShift)
                    return Key == Keys.N || Key == Keys.E || selectionNavigation;
                if (Modifiers != Modifiers.Ctrl) return false;
                return Key == Keys.A || Key == Keys.C || Key == Keys.D || Key == Keys.E || Key == Keys.F ||
                    Key == Keys.L || Key == Keys.N || Key == Keys.R || Key == Keys.T || Key == Keys.V ||
                    Key == Keys.W || Key == Keys.X || Key == Keys.Y || Key == Keys.Z || Key == Keys.Space ||
                    Key == Keys.Insert || Key == Keys.End || Key == Keys.Home || Key >= Keys.Left && Key <= Keys.Down ||
                    Key >= Keys.D1 && Key <= Keys.D9;
            }
        }

        internal bool IsHeld() { return IsHeld(Native.GetAsyncKeyState); }

        internal bool IsHeld(Func<int, short> keyState)
        {
            return keyState((int)Key) < 0 &&
                ((Modifiers & Modifiers.Ctrl) == 0 || keyState((int)Keys.ControlKey) < 0) &&
                ((Modifiers & Modifiers.Alt) == 0 || keyState((int)Keys.Menu) < 0) &&
                ((Modifiers & Modifiers.Shift) == 0 || keyState((int)Keys.ShiftKey) < 0);
        }

        public bool Equals(Hotkey other) { return Key == other.Key && Modifiers == other.Modifiers; }
        public override bool Equals(object value) { return value is Hotkey && Equals((Hotkey)value); }
        public override int GetHashCode() { return ((int)Modifiers << 16) | (int)Key; }

        public override string ToString()
        {
            string name = Key == Keys.Space ? "Space" : Key >= Keys.D0 && Key <= Keys.D9
                ? ((int)Key - (int)Keys.D0).ToString() : Key.ToString();
            return ((Modifiers & Modifiers.Ctrl) != 0 ? "Ctrl+" : "") +
                ((Modifiers & Modifiers.Alt) != 0 ? "Alt+" : "") +
                ((Modifiers & Modifiers.Shift) != 0 ? "Shift+" : "") +
                ((Modifiers & Modifiers.Win) != 0 ? "Win+" : "") + name;
        }
    }

    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int HotkeyMessage = 0x0312, ScopeMessage = 0x8001;
        private const uint NoRepeat = 0x4000;
        private const uint ForegroundEvent = 3, ShowEvent = 0x8002, FocusEvent = 0x8005;
        private readonly Action pressed, scopeChanged;
        private readonly Native.WinEvent windowEvent;
        private readonly IntPtr foregroundHook, focusHook, showHook;
        private bool scopeQueued;
        private int nextId, registeredId;
        private Hotkey registered;

        internal HotkeyWindow(Action pressed, Action scopeChanged, bool observeScope = true)
        {
            this.pressed = pressed;
            this.scopeChanged = scopeChanged;
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
            if (!observeScope) return;
            windowEvent = OnWindowEvent;
            foregroundHook = Native.SetWinEventHook(ForegroundEvent, ForegroundEvent, IntPtr.Zero, windowEvent, 0, 0, 0);
            focusHook = Native.SetWinEventHook(FocusEvent, FocusEvent, IntPtr.Zero, windowEvent, 0, 0, 0);
            showHook = Native.SetWinEventHook(ShowEvent, ShowEvent, IntPtr.Zero, windowEvent, 0, 0, 0);
        }

        private void OnWindowEvent(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time)
        {
            if (scopeQueued) return;
            if (kind == ShowEvent && (obj != 0 || child != 0 || Native.ClassName(window) != "SHELLDLL_DefView")) return;
            IntPtr foreground = Native.GetForegroundWindow();
            if (kind == ForegroundEvent || window == foreground ||
                (foreground != IntPtr.Zero && Native.IsChild(foreground, window)))
                scopeQueued = Native.PostMessage(Handle, ScopeMessage, IntPtr.Zero, IntPtr.Zero);
        }

        internal string Probe(Hotkey shortcut)
        {
            string invalid = shortcut.ValidationError;
            if (invalid != null || IsRegistered(shortcut)) return invalid;
            int id = NextId();
            string error = Register(id, shortcut);
            if (error == null) UnregisterHotKey(Handle, id);
            return error;
        }

        internal string Acquire(Hotkey shortcut)
        {
            if (IsRegistered(shortcut)) return null;
            string invalid = shortcut.ValidationError;
            if (invalid != null) return invalid;
            int id = NextId();
            string error = Register(id, shortcut);
            if (error != null) return error;
            Release();
            registeredId = id;
            registered = shortcut;
            return null;
        }

        internal bool IsRegistered(Hotkey shortcut) { return registeredId != 0 && registered.Equals(shortcut); }

        internal void Release()
        {
            if (registeredId == 0) return;
            UnregisterHotKey(Handle, registeredId);
            registeredId = 0;
        }

        private int NextId()
        {
            do { nextId = nextId % 0xbfff + 1; } while (nextId == registeredId);
            return nextId;
        }

        private string Register(int id, Hotkey shortcut)
        {
            if (RegisterHotKey(Handle, id, (uint)shortcut.Modifiers | NoRepeat, (uint)shortcut.Key)) return null;
            int error = Marshal.GetLastWin32Error();
            return error == 1409 ? shortcut + " 已被其他程序或 Windows 占用。" :
                "Windows 无法注册 " + shortcut + "（" + error + "）。" + new Win32Exception(error).Message;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == ScopeMessage)
            {
                scopeQueued = false;
                scopeChanged();
                return;
            }
            if (message.Msg == HotkeyMessage)
            {
                if (registeredId != 0 && message.WParam.ToInt64() == registeredId) pressed();
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(foregroundHook);
            if (focusHook != IntPtr.Zero) Native.UnhookWinEvent(focusHook);
            if (showHook != IntPtr.Zero) Native.UnhookWinEvent(showHook);
            Release();
            DestroyHandle();
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
