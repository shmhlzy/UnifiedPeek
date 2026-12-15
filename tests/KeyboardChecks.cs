using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using TrackpadForceClick;

namespace KeyboardPeek
{
    internal static partial class Checks
    {
        private static int checks;
        internal static int Run()
        {
            CheckShortcutAndSettings();
            Console.WriteLine("Keyboard: {0} checks passed.", checks);
            return checks;
        }

        private static void CheckShortcutAndSettings()
        {
            Check(Hotkey.Default.ToString() == "Ctrl+Alt+Space" && Hotkey.Default.ValidationError == null, "default shortcut");
            Check(new Hotkey(Modifiers.None, Keys.Space).ValidationError != null, "reject bare key");
            Check(new Hotkey(Modifiers.Ctrl, Keys.ShiftKey).ValidationError != null, "reject modifier-only");
            Check(new Hotkey(Modifiers.Alt, Keys.Tab).ValidationError != null, "reject Windows task switcher");
            Check(new Hotkey(Modifiers.Alt, Keys.Space).ValidationError != null, "reject Windows system menu");
            Check(new Hotkey(Modifiers.Win, Keys.Space).ValidationError != null, "reject Windows language switcher");
            Check(new Hotkey(Modifiers.Alt, Keys.Q).ValidationError != null, "reject shortcuts that can activate the Alt menu");
            Check(new Hotkey(Modifiers.Alt, Keys.P).ValidationError != null, "preserve Explorer's preview pane shortcut");
            foreach (Keys key in new[] { Keys.Prior, Keys.Next, Keys.Back })
                Check(new Hotkey(Modifiers.Shift, key).ValidationError != null, "preserve Shift file navigation");
            foreach (Keys key in new[] { Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.Prior, Keys.Next })
                Check(new Hotkey(Modifiers.Ctrl | Modifiers.Shift, key).ValidationError != null, "preserve Ctrl+Shift file selection");
            Check(new Hotkey(Modifiers.Ctrl | Modifiers.Alt, Keys.Delete).ValidationError != null, "reject secure attention");
            Check(new Hotkey(Modifiers.Ctrl | Modifiers.Shift, Keys.F12).ValidationError != null, "reject reserved F12");
            Check(new Hotkey(Modifiers.Ctrl, Keys.C).ValidationError != null, "reject Explorer copy");
            var held = new HashSet<int> { (int)Keys.ControlKey, (int)Keys.Menu, (int)Keys.Space };
            Func<int, short> state = key => held.Contains(key) ? unchecked((short)0x8000) : (short)1;
            Check(Hotkey.Default.IsHeld(state), "recognize pressed combination");
            foreach (int key in new[] { (int)Keys.ControlKey, (int)Keys.Menu, (int)Keys.Space })
            {
                held.Remove(key);
                Check(!Hotkey.Default.IsHeld(state), "release any required key");
                held.Add(key);
            }
            string path = Path.Combine(Path.GetTempPath(), "KeyboardPeek-" + Guid.NewGuid().ToString("N") + ".settings");
            try
            {
                string notice;
                Settings fresh = Settings.Load(path, out notice);
                Check(!fresh.Keep && !fresh.CloseOnFocusLoss && notice == null, "factory settings");
                var custom = new Hotkey(Modifiers.Ctrl | Modifiers.Shift, Keys.F8);
                new Settings(custom, true, true).Save(path);
                var loaded = Settings.Load(path, out notice);
                Check(loaded.Shortcut.Equals(custom) && loaded.Keep && loaded.CloseOnFocusLoss && notice == null, "persist custom settings");
                new Settings(custom, false, true).Save(path);
                loaded = Settings.Load(path, out notice);
                Check(!loaded.Keep && loaded.CloseOnFocusLoss && notice == null, "preserve the keep-mode preference while holding");
                new Settings(new Hotkey(Modifiers.Alt, Keys.Q), true, true).Save(path);
                loaded = Settings.Load(path, out notice);
                Check(loaded.Shortcut.Equals(Hotkey.Default) && loaded.Keep && loaded.CloseOnFocusLoss && notice != null,
                    "migrate old single-Alt shortcuts without losing preview preferences");
                File.WriteAllText(path, "invalid");
                loaded = Settings.Load(path, out notice);
                Check(loaded.Shortcut.Equals(Hotkey.Default) && notice != null, "recover from malformed settings");
            }
            finally { File.Delete(path); }
        }

        private static void Check(bool condition, string purpose)
        {
            if (!condition) throw new InvalidOperationException(purpose);
            checks++;
        }

    }
}
