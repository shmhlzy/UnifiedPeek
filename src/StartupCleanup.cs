using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TrackpadForceClick
{
    internal sealed class CleanupPlan
    {
        internal readonly List<string> Items = new List<string>();
        internal readonly List<string> Skipped = new List<string>();
        private readonly List<string> identities = new List<string>();
        private readonly List<Action> actions = new List<Action>();

        internal void Add(string label, string identity, Action remove)
        {
            Items.Add(label);
            identities.Add(label + "\0" + identity);
            actions.Add(remove);
        }

        internal void Skip(string reason) { Skipped.Add(reason); }

        internal string Digest()
        {
            using (var sha = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(string.Join("\0\0", identities));
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
            }
        }

        internal void Execute(string expected)
        {
            if (expected != Digest()) throw new IOException("检查后项目有变动，请重新检查。");
            var errors = new List<string>();
            for (int i = 0; i < actions.Count; i++)
            {
                try { actions[i](); }
                catch (Exception ex) { errors.Add(Items[i] + "  " + ex.Message); }
            }
            if (errors.Count > 0) throw new IOException(string.Join("\r\n", errors));
        }
    }

    internal sealed class CleanupReview
    {
        internal readonly string Name;
        internal readonly CleanupPlan User = new CleanupPlan();
        internal CleanupPlan Protected = new CleanupPlan();
        internal CleanupReview(string name) { Name = name; }
        internal bool CanRemove { get { return User.Items.Count + Protected.Items.Count > 0; } }
        internal bool HasWarnings { get { return User.Skipped.Count + Protected.Skipped.Count > 0; } }

        internal string Summary()
        {
            var lines = User.Items.Concat(Protected.Items).Select(s => "•  " + s).ToList();
            if (lines.Count == 0) lines.Add("未发现可移除的启动登记或副本。");
            if (HasWarnings)
            {
                lines.Add("\r\n以下项目无法确认，将保留不动");
                lines.AddRange(User.Skipped.Concat(Protected.Skipped));
            }
            return string.Join("\r\n", lines);
        }
    }

    internal static partial class LoginStartup
    {
        internal static readonly string[] CleanupNames = {
            StartupName, "TrackpadForceClick", "KeyboardPeek", "SurfacePenPeek", "TrackpadPeek"
        };
        private const string ApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string LegacyPreference = "LaunchAsAdministrator";
        private const string CleanupArgument = "--remove-startup";

        internal static bool IsOwnedCommand(string name, string command)
        {
            const string suffix = "\" --tray";
            if (!CleanupNames.Contains(name) || string.IsNullOrEmpty(command) ||
                command.Length <= suffix.Length + 1 || command[0] != '"' ||
                !command.EndsWith(suffix, StringComparison.Ordinal)) return false;
            string exe = command.Substring(1, command.Length - suffix.Length - 1);
            try
            {
                return exe.IndexOf('"') < 0 && Path.IsPathRooted(exe) &&
                    string.Equals(Path.GetFullPath(exe), exe, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.GetFileName(exe), name + ".exe", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        private static string RegistryIdentity(RegistryValue value)
        {
            var data = value.Value as byte[];
            return value.Kind + "/" + (data == null ? Convert.ToString(value.Value) : Convert.ToBase64String(data));
        }

        private static void IncludeValue(CleanupPlan plan, string text, string key, string name, RegistryValue value)
        {
            string id = RegistryIdentity(value);
            plan.Add(text, key + "/" + name + "/" + id, delegate {
                var now = ReadValue(key, name);
                if (now.Value == null) return;
                if (RegistryIdentity(now) != id || (key == ApprovalKey && ReadValue(RunKey, name).Value != null))
                    throw new IOException("登记已变动，未删除。");
                WriteValue(key, name, new RegistryValue());
            });
        }

        private static CleanupPlan InspectMachine(string name)
        {
            if (name == StartupName || name == "TrackpadForceClick")
                return ElevatedLoginTask.InspectProtected(CurrentSid(), name != StartupName);
            return new CleanupPlan();
        }

        internal static CleanupReview Inspect(string name)
        {
            if (!CleanupNames.Contains(name)) throw new ArgumentException("未知程序。");
            var report = new CleanupReview(name);
            var plan = report.User;
            try
            {
                var run = ReadValue(RunKey, name);
                bool owned = run.Kind == RegistryValueKind.String && IsOwnedCommand(name, run.Value as string);
                if (owned) IncludeValue(plan, "登录启动  " + run.Value, RunKey, name, run);
                else if (run.Value != null) plan.Skip("同名 Run 命令与程序不符，保留该命令和启动状态。");
                if (owned || run.Value == null)
                {
                    var state = ReadValue(ApprovalKey, name);
                    if (state.Kind == RegistryValueKind.Binary && state.Value is byte[])
                        IncludeValue(plan, "任务管理器启动状态  " + name, ApprovalKey, name, state);
                    else if (state.Value != null) plan.Skip("启动状态格式无法确认。");
                }
            }
            catch (Exception ex) { plan.Skip("无法读取登录启动项，" + ex.Message); }
            if (name == StartupName || name == "TrackpadForceClick")
            {
                try
                {
                    string path = @"Software\" + name;
                    var flag = ReadValue(path, LegacyPreference);
                    if (flag.Kind == RegistryValueKind.DWord && ((int)flag.Value == 0 || (int)flag.Value == 1))
                        IncludeValue(plan, "旧版管理员启动偏好  " + LegacyPreference, path, LegacyPreference, flag);
                    else if (flag.Value != null) plan.Skip("旧版管理员启动偏好格式无法确认。");
                    using (var key = Registry.CurrentUser.OpenSubKey(path))
                    {
                        if (key != null && key.SubKeyCount == 0 && (key.ValueCount == 0 ||
                            (key.ValueCount == 1 && flag.Kind == RegistryValueKind.DWord && flag.Value != null)))
                            plan.Add("旧版设置键（仅在为空时移除）  HKCU\\" + path, path, delegate {
                                using (var current = Registry.CurrentUser.OpenSubKey(path))
                                    if (current == null || current.SubKeyCount != 0 || current.ValueCount != 0) return;
                                Registry.CurrentUser.DeleteSubKey(path, false);
                            });
                    }
                }
                catch (Exception ex) { plan.Skip("无法读取旧版偏好，" + ex.Message); }
                report.Protected = InspectMachine(name);
            }
            if (name == StartupName)
            {
                try
                {
                    string path = PortableData.Startup;
                    var pref = PortableData.LoadStartup(path);
                    if (pref != null)
                    {
                        plan.Add("本便携包启动偏好  config\\startup.txt", path + pref.Logon + pref.Administrator, delegate {
                            var current = PortableData.LoadStartup(path);
                            if (current == null || current.Logon != pref.Logon || current.Administrator != pref.Administrator)
                                throw new IOException("启动偏好已变更。");
                            PortableData.SaveStartup(path, null);
                        });
                    }
                    else if (File.Exists(path)) plan.Skip("config\\startup.txt 格式无法识别。");
                }
                catch (Exception ex) { plan.Skip("无法读取本包启动偏好，" + ex.Message); }
            }
            return report;
        }

        // The elevated helper accepts only a fixed app, the caller's SID and a digest.
        // It never accepts a file path, task name, registry path or command.
        private static bool RunCleanupHelper(string[] args)
        {
            Environment.ExitCode = WrongAccount;
            if (args.Length != 4 || !MatchesElevatedAccount(args[1]) ||
                (args[2] != StartupName && args[2] != "TrackpadForceClick") || args[3].Length != 64) return true;
            try
            {
                var fresh = InspectMachine(args[2]);
                if (fresh.Digest() != args[3]) { Environment.ExitCode = 4; return true; }
                fresh.Execute(args[3]);
                Environment.ExitCode = 0;
            }
            catch (Exception e) { Debug.WriteLine(e); Environment.ExitCode = UpdateFailed; }
            return true;
        }

        internal static async Task RemoveAsync(CleanupReview confirmed)
        {
            string name = confirmed.Name;
            string expected = confirmed.Protected.Digest();
            var fresh = await Task.Run(() => Inspect(name));
            if (fresh.Protected.Digest() != expected || fresh.User.Digest() != confirmed.User.Digest())
                throw new IOException("启动项或副本有变动，请重新检查。");
            var failures = new List<string>();
            if (confirmed.Protected.Items.Count > 0)
            {
                if (!IsAdministrator)
                {
                    string args = CleanupArgument + " " + CurrentSid() + " " + name + " " + expected;
                    using (var process = StartElevated(PortableData.Executable, args, true))
                    {
                        await Task.Run(() => process.WaitForExit());
                        if (process.ExitCode == WrongAccount) throw new IOException("请用当前 Windows 账户授权。");
                        if (process.ExitCode == 4) throw new IOException("管理员检查结果有变化，请重新检查。");
                        if (process.ExitCode != 0) failures.Add("部分任务或副本未移除。请先退出占用它们的托盘程序，再重试。");
                    }
                }
                else
                {
                    try { await Task.Run(() => fresh.Protected.Execute(expected)); }
                    catch (Exception ex) { failures.Add(ex.Message); }
                }
            }
            try { await Task.Run(() => fresh.User.Execute(confirmed.User.Digest())); }
            catch (Exception ex) { failures.Add(ex.Message); }
            if (failures.Count > 0) throw new IOException(string.Join("\r\n", failures));
        }
    }
}
