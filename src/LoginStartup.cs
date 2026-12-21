using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TrackpadForceClick
{
    internal sealed class StartupOptions
    {
        internal readonly bool Logon, Administrator;

        internal StartupOptions(bool logon, bool administrator)
        {
            Logon = logon;
            Administrator = administrator;
        }

    }

    internal static partial class LoginStartup
    {
        internal const int CancelledByUser = 1223;
        private const string ConfigureArgument = "--configure-login-startup";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupName = "UnifiedPeek";
        private const int WrongAccount = 2, UpdateFailed = 3;

        internal static readonly bool IsAdministrator = IsAdministratorToken();

        private static bool IsAdministratorToken()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        internal static string CurrentSid()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return identity.User.Value;
        }

        internal static bool MatchesElevatedAccount(string sid)
        {
            return IsAdministrator && String.Equals(sid, CurrentSid(), StringComparison.Ordinal);
        }

        internal static StartupOptions Read()
        {
            var run = ReadValue(RunKey, StartupName);
            var saved = PortableData.LoadStartup(PortableData.Startup);
            bool registered=string.Equals(run.Value as string,OrdinaryCommand(),StringComparison.OrdinalIgnoreCase);
            return new StartupOptions(registered, saved!=null && saved.Administrator &&
                HasElevatedTask(CurrentSid(),false,PortableData.Executable,ElevatedTaskKind.Manual));
        }

        // Only the updater, after verifying the previous registrations, may
        // convert an old elevated logon task to an ordinary per-user Run value.
        internal static void RestoreOrdinaryLogon(System.Collections.Generic.Stack<Action> undo)
        {
            var previous=ReadValue(RunKey,StartupName);
            if (previous.Value!=null)
            {
                if (previous.Kind!=RegistryValueKind.String || !IsOwnedCommand(PortableData.Executable,previous.Value as string))
                    throw new IOException("已有其他登录启动命令，已保留。");
                return;
            }
            string command=OrdinaryCommand();
            WriteValue(RunKey,StartupName,new RegistryValue(command,RegistryValueKind.String));
            undo.Push(delegate {
                if (!object.Equals(ReadValue(RunKey,StartupName).Value,command))
                    throw new IOException("登录项已发生变化。");
                WriteValue(RunKey,StartupName,previous);
            });
        }

        private static string OrdinaryCommand()
        {
            return "\"" + PortableData.Executable + "\" --tray";
        }

        private static bool HasElevatedTask(string sid, bool mayHaveElevatedStartup, string package = null,
            ElevatedTaskKind kind = ElevatedTaskKind.Logon)
        {
            try { return ElevatedLoginTask.Exists(sid, kind, package); }
            catch (COMException) { if (mayHaveElevatedStartup) throw; return false; }
            catch (UnauthorizedAccessException) { if (mayHaveElevatedStartup) throw; return false; }
        }

        internal static async Task ApplyAsync(StartupOptions prior, StartupOptions desired, string executable)
        {
            string sid = CurrentSid();
            bool elevatedTask = NeedsConfigurationElevation(prior,desired) ||
                (!desired.Administrator && await Task.Run(delegate {
                    return HasElevatedTask(sid,false,PortableData.Executable,ElevatedTaskKind.Manual);
                }));
            if (IsAdministrator || !elevatedTask)
            {
                await Task.Run(delegate { Apply(desired, executable, sid); });
                return;
            }

            string command = ConfigureArgument + (desired.Logon ? " 1" : " 0") +
                (desired.Administrator ? " 1 " : " 0 ") + sid;
            using (var process = StartElevated(executable, command, true))
            {
                await Task.Run(delegate { process.WaitForExit(); });
                if (process.ExitCode == WrongAccount)
                    throw new InvalidOperationException("妙控板助手只能由当前 Windows 账户授权。");
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("未能更新妙控板助手授权。请核对是否有其他便携包的任务，并检查任务计划程序和目录权限。");
            }
        }

        internal static bool NeedsConfigurationElevation(StartupOptions prior, StartupOptions desired)
        {
            return prior.Administrator != desired.Administrator;
        }

        private static Process StartElevated(string executable, string arguments, bool helper)
        {
            return ElevationGuard.Start(executable, arguments, helper);
        }

        internal static bool RunHelperIfRequested(string[] args, string executable)
        {
            if (args.Length != 0 && args[0] == CleanupArgument)
                return RunCleanupHelper(args);
            if (args.Length == 0 || args[0] != ConfigureArgument) return false;
            if (args.Length != 4 || !MatchesElevatedAccount(args[3]) ||
                (args[1] != "0" && args[1] != "1") || (args[2] != "0" && args[2] != "1"))
            {
                Environment.ExitCode = WrongAccount;
                return true;
            }
            try
            {
                Apply(new StartupOptions(args[1] == "1", args[2] == "1"), executable, args[3]);
                Environment.ExitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                Environment.ExitCode = UpdateFailed;
            }
            return true;
        }

        private static void Apply(StartupOptions desired, string executable, string sid)
        {
            RegistryValue previousRun = ReadValue(RunKey, StartupName);
            if (previousRun.Value != null && (previousRun.Kind != RegistryValueKind.String ||
                !IsOwnedCommand(PortableData.Executable, previousRun.Value as string)))
                throw new InvalidOperationException("已有其他路径的登录启动项，已保留。请按 README.md 核对后再设置。");
            StartupOptions previousPreference = PortableData.LoadStartup(PortableData.Startup);
            var review=ReviewMigration();
            if (review.Blocked!=null || review.Found)
                throw new IOException(review.Blocked ?? "已有旧版启动登记，请先迁移。");
            bool hadManualTask=StartupMigration.Active(review.Manual);
            if (review.Manual!=null && !hadManualTask)
                throw new IOException("本包的助手任务已禁用，请先移除旧授权。");
            if (!IsAdministrator && hadManualTask!=desired.Administrator)
                throw new UnauthorizedAccessException("更改妙控板助手授权需要管理员确认。");
            ApplyManualMode(hadManualTask,desired.Administrator,
                delegate { ElevatedLoginTask.Register(sid,executable,ElevatedTaskKind.Manual); },
                delegate { ElevatedLoginTask.Remove(sid,ElevatedTaskKind.Manual); },delegate {
                    ApplyUserSettings(delegate {
                        PortableData.SaveStartup(PortableData.Startup,desired);
                        WriteValue(RunKey,StartupName,desired.Logon ?
                            new RegistryValue(OrdinaryCommand(),RegistryValueKind.String) : new RegistryValue());
                    },delegate {
                        try { WriteValue(RunKey,StartupName,previousRun); }
                        finally { PortableData.SaveStartup(PortableData.Startup,previousPreference); }
                    });
                });
        }

        internal static void ApplyManualMode(bool hadManualTask, bool wantsAdministrator,
            Action registerManual, Action removeManual, Action applyLogonAndPreference)
        {
            bool add = !hadManualTask && wantsAdministrator;
            bool remove = hadManualTask && !wantsAdministrator;
            if (add) registerManual();
            if (remove) removeManual();
            try { applyLogonAndPreference(); }
            catch (Exception failure)
            {
                if (add) TryRestore(failure, removeManual);
                if (remove) TryRestore(failure, registerManual);
                throw;
            }
        }

        internal static void ApplyUserSettings(Action writeSettings,Action restoreSettings)
        {
            try { writeSettings(); }
            catch (Exception failure) { TryRestore(failure,restoreSettings); throw; }
        }

        private static void TryRestore(Exception failure, params Action[] restore)
        {
            var failures = new System.Collections.Generic.List<Exception> { failure };
            foreach (Action action in restore)
            {
                try { action(); }
                catch (Exception rollback) { failures.Add(rollback); }
            }
            if (failures.Count > 1) throw new AggregateException("更新启动设置失败，部分设置恢复失败。", failures);
        }

        private struct RegistryValue
        {
            internal readonly object Value;
            internal readonly RegistryValueKind Kind;

            internal RegistryValue(object value, RegistryValueKind kind) { Value = value; Kind = kind; }
        }

        private static RegistryValue ReadValue(string path, string name)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(path))
            {
                object value = key == null ? null : key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value == null && key != null && Array.Exists(key.GetValueNames(), n => string.Equals(name,n,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("无法识别注册表值 " + name + "。");
                return value == null ? new RegistryValue() : new RegistryValue(value, key.GetValueKind(name));
            }
        }

        private static void WriteValue(string path, string name, RegistryValue value)
        {
            using (var key = value.Value == null ? Registry.CurrentUser.OpenSubKey(path, true) :
                Registry.CurrentUser.CreateSubKey(path))
            {
                if (value.Value != null) key.SetValue(name, value.Value, value.Kind);
                else if (key != null) key.DeleteValue(name, false);
            }
        }
    }
}
