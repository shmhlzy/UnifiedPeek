using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace KeyboardPeek
{
    internal sealed class Settings
    {
        internal readonly Hotkey Shortcut;
        internal readonly bool Keep, CloseOnFocusLoss;
        internal static readonly Settings Defaults = new Settings(Hotkey.Default, false, false);

        internal Settings(Hotkey shortcut, bool keep, bool closeOnFocusLoss)
        {
            Shortcut = shortcut;
            Keep = keep;
            CloseOnFocusLoss = closeOnFocusLoss;
        }

        internal static Settings Load(string path, out string notice)
        {
            notice = null;
            try
            {
                SurfacePenPeek.SettingsFile.VerifyPath(path);
                if (!File.Exists(path)) return Defaults;
                var lines = SurfacePenPeek.SettingsFile.ReadLines(path, 16384);
                uint modifiers;
                ushort key;
                if (lines.Length != 4 ||
                    !uint.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out modifiers) ||
                    !ushort.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out key) ||
                    (lines[2] != "hold" && lines[2] != "keep") || (lines[3] != "0" && lines[3] != "1"))
                {
                    notice = "设置文件无法识别，已使用默认设置。";
                    return Defaults;
                }
                var shortcut = new Hotkey((Modifiers)modifiers, (Keys)key);
                if (shortcut.ValidationError == null)
                    return new Settings(shortcut, lines[2] == "keep", lines[3] == "1");
                notice = "设置文件里的快捷键不可用，已恢复默认快捷键。";
                return new Settings(Hotkey.Default, lines[2] == "keep", lines[3] == "1");
            }
            catch (IOException e) { notice = "读取设置失败。" + e.Message; }
            catch (UnauthorizedAccessException e) { notice = "读取设置失败。" + e.Message; }
            return Defaults;
        }

        internal void Save(string path)
        {
            SurfacePenPeek.SettingsFile.WriteLines(path, new[] { ((uint)Shortcut.Modifiers).ToString(CultureInfo.InvariantCulture),
                ((ushort)Shortcut.Key).ToString(CultureInfo.InvariantCulture), Keep ? "keep" : "hold",
                CloseOnFocusLoss ? "1" : "0" });
        }
    }
}
