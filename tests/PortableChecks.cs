using System;
using System.IO;
using System.Windows.Forms;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    internal static class PortableChecks
    {
        private static bool WantsPad()
        {
            var settings=PortableData.LoadStartup(PortableData.Startup);
            return settings!=null && settings.Administrator;
        }

        internal static int Run()
        {
            int total = 0;
            Action<bool, string> check = (ok, detail) => {
                if (!ok) throw new InvalidOperationException("Portable settings: " + detail);
                total++;
            };
            string original = PortableData.Executable;
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable-" + Guid.NewGuid().ToString("N"));
            string first = Path.Combine(folder, "原目录 & One");
            string moved = Path.Combine(folder, "新目录 Two");
            string program = Path.Combine(first, "UnifiedPeek.exe");
            try
            {
                PortableData.Initialize(program, new string[0]);
                check(Preferences.Folder == Path.Combine(first, "config") && Preferences.SettingsFile == PortableData.General,
                    "general preferences beside exe");
                check(PortableData.Keyboard == Path.Combine(first, "config", "keyboard.txt"), "keyboard");
                check(HoverSettings.SettingsFile == Path.Combine(first, "config", "pen.txt"), "pen");
                check(PortableData.RecentLog == Path.Combine(first, "logs", "recent-deep-presses.log"), "log");
                check(PortableData.Startup == Path.Combine(first, "config", "startup.txt"), "startup");
                check(!WantsPad(), "no automatic elevation on first use");
                check(!Directory.Exists(first), "reading defaults leaves no files behind");
                check(Preferences.Read().Theme==ThemeMode.Light, "new copy starts light");
                Directory.CreateDirectory(first);
                bool held = false;
                using (PinnedPath.DirectoryPath(first, false))
                {
                    try { Directory.Move(first, moved); }
                    catch (IOException) { held = true; }
                    catch (UnauthorizedAccessException) { held = true; }
                }
                if (!held) Directory.Move(moved, first);
                check(held, "even an empty pinned directory cannot be renamed");
                Directory.Move(first, moved);
                Directory.Move(moved, first);
                new Preferences { Threshold = 183, KeyboardEnabled = false, KeepPreviewOpen = true, Theme=ThemeMode.Dark }.Save();
                new KeyboardPeek.Settings(KeyboardPeek.Hotkey.Default, true, true).Save(PortableData.Keyboard);
                new HoverSettings { Delay = 830 }.Save(HoverSettings.SettingsFile);
                check(CustomSearchPrograms.SettingsPath == Path.Combine(first, "config", "search-programs.txt"), "search list");
                CustomSearchPrograms.SaveFile(CustomSearchPrograms.SettingsPath, "Example.exe");
                PortableData.SaveStartup(PortableData.Startup, new StartupOptions(true, true));
                PortableData.SaveStartup(PortableData.Startup, new StartupOptions(false, true));
                check(!PortableData.LoadStartup(PortableData.Startup).Logon, "replace by open handle");
                bool pinned = false;
                try
                {
                    SettingsFile.Write(PortableData.Startup, output => {
                        try { Directory.Move(PortableData.Config, PortableData.Config + "-moved"); }
                        catch (IOException) { pinned = true; }
                        catch (UnauthorizedAccessException) { pinned = true; }
                        if (!pinned) Directory.Move(PortableData.Config + "-moved", PortableData.Config);
                        throw new IOException("synthetic failed write");
                    }, true);
                }
                catch (IOException) { }
                check(pinned && Directory.GetFiles(PortableData.Config, "*.tmp").Length == 0 &&
                    !PortableData.LoadStartup(PortableData.Startup).Logon, "failed write leaves protected file intact");
                PortableData.SaveStartup(PortableData.Startup, new StartupOptions(true, true));
                check(WantsPad(), "the administrator preference comes from this package");
                var log = new RecentDeepPressHistory(false, PortableData.RecentLog);
                log.Begin(0); log.Recognize(1); log.Complete(2, "test", 150, "up", "off"); log.Flush();
                check(!Directory.Exists(PortableData.Logs), "no persistent logs without opt-in");
                log.Enabled = true;
                for (int i = 0; i < 10; ++i)
                {
                    log.Begin(0); log.Recognize(1); log.Complete(2, "test", 177, "up", "item-" + i);
                }
                log.Flush();
                var entries = File.ReadAllLines(PortableData.RecentLog);
                check(entries.Length == 8 && entries[0].Contains("item-2") && entries[7].Contains("item-9"), "bounded history");
                PortableData.Initialize(Path.Combine(moved, "UnifiedPeek.exe"), new string[0]);
                check(!WantsPad() && Preferences.Read().KeyboardEnabled && !Directory.Exists(moved),
                    "second copy does not inherit another copy's settings");
                foreach (var sub in new[] { "config", "logs" })
                {
                    Directory.CreateDirectory(Path.Combine(moved, sub));
                    foreach (string file in Directory.GetFiles(Path.Combine(first, sub)))
                        File.Copy(file, Path.Combine(moved, sub, Path.GetFileName(file)));
                }
                var settings = Preferences.Read();
                check(settings.Theme==ThemeMode.Dark,"moved dark theme");
                settings.Theme=ThemeMode.FollowSystem;
                settings.Save();
                check(Preferences.Read().Theme==ThemeMode.FollowSystem,"follow Windows persists");
                check(settings.Threshold == 183 && !settings.KeyboardEnabled && settings.KeepPreviewOpen, "moved preferences");
                string notice;
                var keys = KeyboardPeek.Settings.Load(PortableData.Keyboard, out notice);
                check(keys.Keep && keys.CloseOnFocusLoss && notice == null, "moved shortcut settings");
                check(HoverSettings.Load(HoverSettings.SettingsFile).Delay == 830, "moved pen settings");
                check(WantsPad() && PortableData.LoadStartup(PortableData.Startup).Logon, "moved launch settings");
                check(CustomSearchPrograms.ReadFile(CustomSearchPrograms.SettingsPath)[0] == "Example.exe", "moved user-defined search list");
                log = new RecentDeepPressHistory(true, PortableData.RecentLog);
                check(log.Count == 8, "history reloads");
                log.Enabled = false;
                check(!File.Exists(PortableData.RecentLog) && File.Exists(Path.Combine(first, "logs", "recent-deep-presses.log")),
                    "disabling logging clears this copy alone");
                File.WriteAllText(PortableData.Startup, "invalid");
                check(!WantsPad(), "invalid preferences never trigger elevation");
                PortableData.SaveStartup(PortableData.Startup, null);
                check(!File.Exists(PortableData.Startup), "restore absent startup preference");
                foreach (string xml in new[] { "", "<Preferences>", "<unknown/>",
                    "<Preferences xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/>",
                    "<Preferences><Threshold>181</Threshold></Preferences><extra/>",
                    "<Preferences><Threshold>181</Threshold>" + new string(' ', 262144) + "</Preferences>" })
                {
                    File.WriteAllText(Preferences.SettingsFile, xml);
                    check(Preferences.ReadFile(Preferences.SettingsFile) == null && Preferences.Read().Threshold == 160 &&
                        File.ReadAllText(Preferences.SettingsFile) == xml, "bad preferences fall back without rewriting");
                }
                File.WriteAllText(PortableData.Pen, "HoverDelayMs=900\n" + new string(' ', 16384));
                check(HoverSettings.Load(PortableData.Pen).Delay == HoverSettings.DefaultDelay, "oversized pen settings");
                File.WriteAllText(PortableData.Keyboard, new string('0', 16385));
                check(KeyboardPeek.Settings.Load(PortableData.Keyboard, out notice) == KeyboardPeek.Settings.Defaults &&
                    notice != null, "oversized keyboard settings");
                const string sid = "S-1-5-21-31337311-77123092-232119429-1001";
                string runtime = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "UnifiedPeek Login Startup", sid, new string('a', 64), "UnifiedPeek.exe");
                foreach (var kind in new[] { ElevatedTaskKind.Manual, ElevatedTaskKind.Logon })
                {
                    string task = ElevatedLoginTask.BuildTaskXml(sid, runtime, kind, program);
                    string exe;
                    check(ElevatedLoginTask.MatchesTask(task, sid, kind, out exe) && exe == runtime,
                        "fixed protected command remains unchanged");
                    check(ElevatedLoginTask.TaskPackage(task) == program && !ElevatedLoginTask.SamePackage(task, PortableData.Executable),
                        "protected startup remembers only its originating package");
                    check(!ElevatedLoginTask.SamePackage(ElevatedLoginTask.BuildTaskXml(sid, runtime, kind), program),
                        "old tasks without a package must be rebound");
                }
                Console.WriteLine("Portable data: {0} checks passed.", total);
                return total;
            }
            finally
            {
                PortableData.Initialize(original, new string[0]);
                foreach (var dir in new[] { first, moved })
                {
                    foreach (var sub in new[] { "config", "logs" })
                    {
                        var path = Path.Combine(dir, sub);
                        if (!Directory.Exists(path)) continue;
                        foreach (string name in new[] { "settings.xml", "keyboard.txt", "pen.txt", "startup.txt",
                            "search-programs.txt", "recent-deep-presses.log" }) File.Delete(Path.Combine(path, name));
                        Directory.Delete(path);
                    }
                    if (Directory.Exists(dir)) Directory.Delete(dir);
                }
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
        }
    }
}
