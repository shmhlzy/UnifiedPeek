using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace TrackpadForceClick
{
    internal sealed class StartupBinding
    {
        internal ElevatedTaskKind Kind;
        internal string Xml, File, Source;
        internal bool Enabled, IsCurrent;
        internal bool From(string path) { return string.Equals(Source,path,StringComparison.OrdinalIgnoreCase); }

        internal string Describe()
        {
            string path=Source ?? File;
            return (Kind==ElevatedTaskKind.Manual ? (Path.GetFileName(File)==PadWire.Image ? "妙控板助手授权" : "旧版手动管理员授权") : "旧版管理员登录任务")+
                (Enabled ? "" : "（已禁用）")+"\r\n    "+path;
        }
    }

    internal static class TransferTransaction
    {
        internal static string Digest(params string[] parts)
        {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\0",parts)))).Replace("-","");
        }

        internal static void Run(Action<Stack<Action>> work)
        {
            var undo=new Stack<Action>();
            try { work(undo); }
            catch (Exception failure)
            {
                var errors=new List<Exception>{failure};
                while(undo.Count!=0)
                {
                    try { undo.Pop()(); }
                    catch(Exception ex) { errors.Add(ex); }
                }
                if(errors.Count>1)throw new AggregateException("启动登记恢复不完整，请检查计划任务。",errors);
                throw;
            }
        }
    }

    internal static partial class ElevatedLoginTask
    {
        internal static StartupBinding DecodeBinding(string sid, ElevatedTaskKind kind, string xml, string package, string dir)
        {
            if(xml==null)return null;
            string action;
            if (!MatchesTask(xml,sid,kind,out action))
                throw new InvalidOperationException("同名任务无法确认为 UnifiedPeek，已保留。");
            var doc=new XmlDocument { XmlResolver=null };
            doc.LoadXml(xml);
            var ns=TaskNamespaces(doc);
            var enabled=Text(doc,"t:Task/t:Settings/t:Enabled",ns);
            string source=TaskPackage(xml);
            return new StartupBinding {
                Xml=xml, Kind=kind, File=action, Source=source, Enabled=enabled!="false" && enabled!="0",
                IsCurrent=IsCurrentRegistration(xml,action,package,dir)
            };
        }

        internal static StartupBinding ReadBinding(string sid, ElevatedTaskKind kind, string dir)
        {
            string unused;
            return DecodeBinding(sid,kind,TaskSnapshot(sid,kind,null,out unused),PortableData.Executable,dir);
        }

        private static string RegistrationXml(string sid, ElevatedTaskKind kind, string executable, string source, bool enabled)
        {
            string xml=BuildTaskXml(sid,executable,kind,source);
            if(enabled)return xml;
            var document=new XmlDocument { XmlResolver=null };
            document.LoadXml(xml);
            document.SelectSingleNode("t:Task/t:Settings/t:Enabled",TaskNamespaces(document)).InnerText="false";
            return document.OuterXml;
        }

        // Never replay task XML as a command. Both forward and rollback registrations use our fixed template.
        private static void WriteBinding(string sid, ElevatedTaskKind kind, string expected, string executable,
            string source, bool enabled)
        {
            VerifyCurrentUser(sid,true);
            using(var scheduler=new Scheduler())
            {
                string oldFile;
                object prior=scheduler.GetManagedTask(sid,kind,out oldFile);
                try
                {
                    string actual=prior==null ? null : (string)((dynamic)prior).Xml;
                    if(actual!=expected)throw new IOException("计划任务已发生变化，请重新检查。");
                    if(executable==null)
                    {
                        if(prior!=null)scheduler.Folder.DeleteTask(TaskName(sid,kind),0);
                        return;
                    }
                    string directory;
                    if(!MatchesProtectedExecutable(executable,sid,out directory))throw new IOException("受保护的启动路径无效。");
                    VerifyRoot(UserRuntimeRoot(sid));
                    ReadCopy(directory,Path.GetFileName(directory),ValidateDirectory,ValidateProtectedFile);
                    string xml=RegistrationXml(sid,kind,executable,source,enabled);
                    int flags=(prior==null ? TaskCreate : TaskUpdate)|DontAddPrincipalAce;
                    object registered=scheduler.Folder.RegisterTask(TaskName(sid,kind),xml,flags,sid,null,InteractiveToken,
                        TaskSecurityDescriptor(sid,kind));
                    if(registered==null) throw new IOException("Windows 未完成任务登记。");
                    Release(registered);
                }
                finally { Release(prior); }
            }
        }

        internal static void ReplaceBinding(string sid, ElevatedTaskKind kind, StartupBinding prior,
            bool register, bool enabled, Stack<Action> undo)
        {
            if (!register && prior==null) return;
            VerifyCurrentUser(sid,true);
            string action=null;
            if (register)
            {
                if (kind!=ElevatedTaskKind.Manual) throw new IOException("不再登记管理员托盘。");
                action=PrepareRuntime(sid,typeof(ElevatedLoginTask).Assembly.Location);
                if (!string.Equals(Path.GetDirectoryName(action),CurrentCopy(sid),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("便携包内容已改变，请从新目录重启。");
            }
            WriteBinding(sid,kind,prior==null?null:prior.Xml,action,PortableData.Executable,enabled);
            undo.Push(delegate {
                string target;
                var xml=TaskSnapshot(sid,kind,null,out target);
                if ((action==null && xml!=null) || (action!=null && (xml==null ||
                    !string.Equals(target,action,StringComparison.OrdinalIgnoreCase) || !SamePackage(xml,PortableData.Executable))))
                    throw new IOException("任务在迁移中被外部更改。");
                WriteBinding(sid,kind,xml,prior==null?null:prior.File,prior==null?null:prior.Source,prior!=null && prior.Enabled);
            });
            var saved=ReadBinding(sid,kind,register?Path.GetDirectoryName(action):"");
            if (register ? saved==null || !saved.IsCurrent || saved.Enabled!=enabled : saved!=null)
                throw new IOException("迁移后的计划任务核对失败。");
        }

        // The updater may only renew tasks for the package path it just replaced.
        // Pin their old definitions before the tray exits and compare again after UAC.
        internal static string UpdateToken()
        {
            string sid=LoginStartup.CurrentSid();
            var dir=CurrentCopy(sid);
            var manual=ReadBinding(sid,ElevatedTaskKind.Manual,dir);
            var logon=ReadBinding(sid,ElevatedTaskKind.Logon,dir);
            return RenewalDigest(PortableData.Executable,manual,logon,true);
        }

        internal static string RenewalDigest(string package,StartupBinding manual,StartupBinding logon,bool before)
        {
            bool m=manual!=null && manual.From(package) && (!before || manual.IsCurrent);
            bool l=logon!=null && logon.From(package) && (!before || logon.IsCurrent);
            if(!m && !l)return "-";
            if((manual!=null && !m) || (logon!=null && !l))
                throw new IOException("两个管理员任务指向不同的便携包，请先处理旧版启动登记。");
            return TransferTransaction.Digest(package,manual==null?null:manual.Xml,logon==null?null:logon.Xml);
        }

        internal static void RenewAfterUpdate(string sid,string expected)
        {
            VerifyCurrentUser(sid,true);
            var dir=CurrentCopy(sid);
            var manual=ReadBinding(sid,ElevatedTaskKind.Manual,dir);
            var logon=ReadBinding(sid,ElevatedTaskKind.Logon,dir);
            if(!UpdatePackage.IsHash(expected) || expected!=RenewalDigest(PortableData.Executable,manual,logon,false))
                throw new IOException("原启动任务有变化，未迁移。");
            RenewPair(manual,logon,
                (kind,old,register,enabled,undo)=>ReplaceBinding(sid,kind,old,register,enabled,undo),
                LoginStartup.RestoreOrdinaryLogon);
        }

        internal static void RenewPair(StartupBinding manual,StartupBinding logon,
            Action<ElevatedTaskKind,StartupBinding,bool,bool,Stack<Action>> replace, Action<Stack<Action>> ordinary)
        {
            TransferTransaction.Run(undo=>{
                if (manual!=null || StartupMigration.Active(logon))
                    replace(ElevatedTaskKind.Manual,manual,true,manual!=null ? manual.Enabled : true,undo);
                if (logon!=null)
                {
                    if (logon.Enabled) ordinary(undo);
                    replace(ElevatedTaskKind.Logon,logon,false,false,undo);
                }
            });
        }
    }
}
