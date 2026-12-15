using System;
using System.IO;
using System.Security.Principal;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    // Never derive data paths from the working directory. PDF and CAD workers
    // return before initialization and do not read or write the tray's settings.
    internal static class PortableData
    {
        private static string package = typeof(PortableData).Assembly.Location;
        internal static string Executable { get { return package; } }
        internal static string Root { get { return Path.GetDirectoryName(package); } }
        internal static string Config { get { return Path.Combine(Root, "config"); } }
        internal static string Logs { get { return Path.Combine(Root, "logs"); } }
        internal static string General { get { return Path.Combine(Config, "settings.xml"); } }
        internal static string Keyboard { get { return Path.Combine(Config, "keyboard.txt"); } }
        internal static string Pen { get { return Path.Combine(Config, "pen.txt"); } }
        internal static string CustomSearch { get { return Path.Combine(Config, "search-programs.txt"); } }
        internal static string Startup { get { return Path.Combine(Config, "startup.txt"); } }
        internal static string RecentLog { get { return Path.Combine(Logs, "recent-deep-presses.log"); } }

        internal static void Initialize(string executable, string[] args)
        {
            package = Path.GetFullPath(executable);
            if (!LoginStartup.IsAdministrator) return;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                var kind = args.Length == 1 && args[0] == "--tray" ? ElevatedTaskKind.Logon : ElevatedTaskKind.Manual;
                package = ElevatedLoginTask.PackageForLaunch(identity.User.Value, package, kind);
            }
        }

        internal static StartupOptions LoadStartup(string path)
        {
            SettingsFile.VerifyPath(path, true);
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length > 256) return null;
            var lines = File.ReadAllLines(path);
            if (lines.Length != 2 || (lines[0] != "Logon=1" && lines[0] != "Logon=0") ||
                (lines[1] != "Administrator=1" && lines[1] != "Administrator=0")) return null;
            return new StartupOptions(lines[0] == "Logon=1", lines[1] == "Administrator=1");
        }

        internal static void SaveStartup(string path, StartupOptions options)
        {
            if (options == null)
            {
                SettingsFile.VerifyPath(path, true);
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            SettingsFile.WriteLines(path, new[] { options.Logon ? "Logon=1" : "Logon=0",
                                                   options.Administrator ? "Administrator=1" : "Administrator=0" }, true);
        }
    }
}
