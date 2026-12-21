using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TrackpadForceClick
{
    // An explicit migration can take over an older UnifiedPeek registration.
    // Regular toggles and uninstall still use their strict current-copy checks.
    internal sealed class StartupMigration
    {
        internal string Package, Payload, Command, Approval, Preference;
        internal StartupBinding Logon, Manual;
        internal bool OtherRun;
        internal string Blocked;
        internal bool Found { get { return OtherRun || Older(Logon) || Older(Manual); } }
        internal static bool Older(StartupBinding task) { return task!=null && !task.IsCurrent; }
        internal static bool Active(StartupBinding task) { return task!=null && task.Enabled; }

        internal string PermissionNotice()
        {
            bool preference = Preference == "01" || Preference == "11";
            if (Manual != null && Manual.IsCurrent)
            {
                if (!Manual.Enabled) return "本包的妙控板助手任务已禁用。可在「移除启动项与管理员授权」中清理。";
                if (!preference) return "妙控板提权已关闭，但本包仍有助手授权。请点「移除启动项与管理员授权」核对并撤销。";
            }
            else if (preference && Manual == null)
                return "未找到妙控板助手授权。当前使用普通权限，开启开关后可重新确认。";
            return "";
        }

        internal static string CommandPath(string command)
        {
            const string suffix="\" --tray";
            if(string.IsNullOrEmpty(command) || command.Length<=suffix.Length+1 || command[0]!='"' ||
                !command.EndsWith(suffix,StringComparison.Ordinal))return null;
            string path=command.Substring(1,command.Length-suffix.Length-1);
            try
            {
                if(path.IndexOf('"')>=0 || path.IndexOfAny(new[]{'\r','\n','\0'})>=0 || !Path.IsPathRooted(path) ||
                    !string.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Path.GetFileName(path),"UnifiedPeek.exe",StringComparison.OrdinalIgnoreCase)) return null;
                return path;
            }
            catch(ArgumentException){return null;}
            catch(NotSupportedException){return null;}
            catch(IOException){return null;}
        }

        internal string Digest()
        {
            return TransferTransaction.Digest(Package,Payload,Command,Approval,Preference,
                Manual==null ? null : Manual.Xml,Logon==null ? null : Logon.Xml);
        }

        internal StartupOptions Suggested(StartupOptions requested)
        {
            return new StartupOptions(Command!=null || Active(Logon) || (requested!=null && requested.Logon),
                Active(Manual) || Active(Logon) || (requested!=null && requested.Administrator));
        }

        internal StartupOptions Remaining()
        {
            bool elevated=Active(Logon) && Logon.IsCurrent;
            return new StartupOptions((Command!=null && !OtherRun) || elevated,
                elevated || ((Preference=="01" || Preference=="11") && Active(Manual) && Manual.IsCurrent));
        }

        internal bool NeedsAdmin(StartupOptions desired)
        {
            if(desired==null)return Older(Manual)||Older(Logon);
            return Manual!=null || Logon!=null || desired.Administrator;
        }

        internal string Inventory()
        {
            var text=new StringBuilder();
            if(OtherRun)text.AppendLine("登录启动命令").Append("    ").AppendLine(CommandPath(Command));
            foreach(var task in new[]{Logon,Manual})
            {
                if(!Older(task))continue;
                text.AppendLine(task.Describe());
                if(task.From(Package))text.AppendLine("    文件夹相同，程序或依赖文件已更新。");
            }
            if(text.Length==0)text.AppendLine("未发现其他版本的启动登记。");
            if(Blocked!=null)text.AppendLine(Blocked);
            return text.ToString().TrimEnd();
        }

        // null means remove only the conflicting records, leaving current ones alone.
        internal void Execute(string expected,StartupOptions desired,
            Action<ElevatedTaskKind,StartupBinding,bool,Stack<Action>> task,
            Action<StartupOptions,Stack<Action>> user)
        {
            if(Blocked!=null || !Found || Digest()!=expected)
                throw new IOException("启动登记已有变化，请重新检查。");
            TransferTransaction.Run(undo=>{
                foreach (var kind in new[]{ElevatedTaskKind.Manual,ElevatedTaskKind.Logon})
                {
                    bool manual=kind==ElevatedTaskKind.Manual;
                    var prior=manual ? Manual : Logon;
                    if(desired==null)
                    {
                        if(Older(prior))task(kind,prior,false,undo);
                        continue;
                    }
                    bool enable=desired.Administrator && manual;
                    if(enable ? prior==null || !prior.IsCurrent || !prior.Enabled : prior!=null)
                        task(kind,prior,enable,undo);
                }
                user(desired,undo);
            });
        }
    }

    internal static partial class ElevatedLoginTask
    {
        internal static void ReadForMigration(StartupMigration review,string sid)
        {
            var dir=CurrentCopy(sid);
            review.Payload=Path.GetFileName(dir);
            review.Logon=ReadBinding(sid,ElevatedTaskKind.Logon,dir);
            review.Manual=ReadBinding(sid,ElevatedTaskKind.Manual,dir);
        }
    }

    internal static partial class LoginStartup
    {
        private const string MigrationArgument="--transfer-startup";

        internal static StartupMigration ReviewMigration()
        {
            var review=new StartupMigration { Package=PortableData.Executable };
            try
            {
                var value=ReadValue(RunKey,StartupName);
                if(value.Value!=null)
                {
                    string command=value.Value as string;
                    if(value.Kind!=RegistryValueKind.String || StartupMigration.CommandPath(command)==null)
                        throw new InvalidDataException("同名 Run 命令不符合 UnifiedPeek 格式，已保留。");
                    review.Command=command;
                    review.OtherRun=!IsOwnedCommand(review.Package,command);
                    var approval=ReadValue(ApprovalKey,StartupName);
                    if(approval.Value!=null && approval.Kind!=RegistryValueKind.Binary)
                        throw new InvalidDataException("未知的启动状态格式，已保留。");
                    review.Approval=RegistryIdentity(approval);
                }
                var pref=PortableData.LoadStartup(PortableData.Startup);
                review.Preference=pref==null ? "" : Flags(pref);
                ElevatedLoginTask.ReadForMigration(review,CurrentSid());
            }
            catch(Exception ex) { review.Blocked="无法核实启动登记，未执行迁移。"+ex.Message; }
            return review;
        }

        private static string Flags(StartupOptions desired)
        {
            return desired==null ? "remove" : (desired.Logon ? "1" : "0")+(desired.Administrator ? "1" : "0");
        }

        private static void ApplyMigration(string digest,StartupOptions desired)
        {
            var review=ReviewMigration();
            string sid=CurrentSid();
            if(review.NeedsAdmin(desired) && !IsAdministrator)throw new UnauthorizedAccessException("需要管理员确认。");
            review.Execute(digest,desired,
                (kind,prior,register,undo)=>ElevatedLoginTask.ReplaceBinding(sid,kind,prior,register,true,undo),
                delegate(StartupOptions selected,Stack<Action> undo) {
                    var previous=ReadValue(RunKey,StartupName);
                    var approval=ReadValue(ApprovalKey,StartupName);
                    var pref=PortableData.LoadStartup(PortableData.Startup);
                    if (!object.Equals(previous.Value,review.Command) ||
                        (previous.Value!=null && (previous.Kind!=RegistryValueKind.String || RegistryIdentity(approval)!=review.Approval)) ||
                        review.Preference!=(pref==null ? "" : Flags(pref)))
                        throw new IOException("登录启动登记已经变化。");
                    var after=selected ?? review.Remaining();
                    string command=selected==null ? (review.OtherRun ? null : review.Command) :
                        after.Logon ? OrdinaryCommand() : null;
                    if (command!=review.Command)
                    {
                        WriteValue(RunKey,StartupName,command==null ? new RegistryValue() :
                            new RegistryValue(command,RegistryValueKind.String));
                        undo.Push(delegate {
                            if(object.Equals(ReadValue(RunKey,StartupName).Value,command))
                                WriteValue(RunKey,StartupName,previous);
                            else throw new IOException("登录启动项已被其他程序更改。");
                        });
                        if(command==null && approval.Value!=null)
                        {
                            WriteValue(ApprovalKey,StartupName,new RegistryValue());
                            undo.Push(delegate { if(ReadValue(ApprovalKey,StartupName).Value==null) WriteValue(ApprovalKey,StartupName,approval); });
                        }
                    }
                    PortableData.SaveStartup(PortableData.Startup,after.Logon || after.Administrator ? after : null);
                    undo.Push(()=>PortableData.SaveStartup(PortableData.Startup,pref));
                    var verified=ReviewMigration();
                    if(verified.Blocked!=null || verified.Found || verified.Command!=command ||
                        (selected!=null && (verified.Remaining().Logon!=after.Logon ||
                            verified.Remaining().Administrator!=after.Administrator)))
                        throw new IOException("启动登记复查未通过，正在还原。");
                });
        }

        internal static async Task TransferAsync(StartupMigration confirmed, StartupOptions desired)
        {
            if (desired!=null && !desired.Logon && !desired.Administrator)
                throw new ArgumentException("请选择登录自启或妙控板助手授权，或使用“只移除旧登记”。","desired");
            string digest=confirmed.Digest();
            if(!confirmed.Found || confirmed.Blocked!=null)throw new IOException("没有可接管的启动项。");
            if(!IsAdministrator && confirmed.NeedsAdmin(desired))
            {
                string command=MigrationArgument+" "+CurrentSid()+" "+Flags(desired)+" "+digest;
                using(var process=StartElevated(PortableData.Executable,command,true))
                {
                    await Task.Run(()=>process.WaitForExit());
                    if(process.ExitCode==WrongAccount)throw new IOException("请使用当前 Windows 账户确认。");
                    if(process.ExitCode==5)throw new IOException("未能完整还原，请核对任务计划程序和当前启动设置。");
                    if(process.ExitCode!=0)throw new IOException("启动项未能迁移或移除，请重新检查列表和目录权限。");
                }
            }
            else await Task.Run(()=>ApplyMigration(digest,desired));
        }

        internal static bool HandleMigration(string[] args)
        {
            if(args.Length==0 || args[0]!=MigrationArgument)return false;
            Environment.ExitCode=WrongAccount;
            if(args.Length!=4 || !MatchesElevatedAccount(args[1]) || !UpdatePackage.IsHash(args[3])) return true;
            string flags=args[2];
            if(flags!="10" && flags!="01" && flags!="11" && flags!="remove")return true;
            try
            {
                ApplyMigration(args[3],flags=="remove" ? null : new StartupOptions(flags[0]=='1',flags[1]=='1'));
                Environment.ExitCode=0;
            }
            catch(AggregateException) { Environment.ExitCode=5; }
            catch(Exception e) { Debug.WriteLine(e); Environment.ExitCode=UpdateFailed; }
            return true;
        }
    }
}
