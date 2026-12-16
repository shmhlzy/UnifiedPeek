using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading;

namespace TrackpadForceClick
{
    internal static class PortableUpdateChecks
    {
        private static int count;
        private static void Assert(bool value,string detail)
        {
            if(!value) throw new Exception("Update test failed: "+detail);
            count++;
        }
        private static void Reject(Action action,string detail)
        {
            try { action(); }
            catch (InvalidDataException) { count++; return; }
            catch (IOException) { count++; return; }
            throw new Exception("Did not reject "+detail);
        }
        private static ReleaseInfo Parse(string data)
        {
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(data))) return ReleaseFeed.Parse(stream);
        }
        internal static int Run()
        {
            count=0;
            string response="{\"tag_name\":\"v9.10.1\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"size\":4321,\"name\":\""+
                ReleaseFeed.PackageName+"\",\"digest\":\"sha256:"+new string('a',64)+"\",\"browser_download_url\":\""+
                ReleaseFeed.Repo+"/releases/download/v9.10.1/"+ReleaseFeed.PackageName+"\"}]}";
            int owner;
            string[] fields=StandardUpdateLauncher.Arguments(Guid.NewGuid().ToString("N"),123).Split(' ');
            Assert(StandardUpdateLauncher.ReadArguments(fields,LoginStartup.CurrentSid(),out owner) && owner==123,"same-user handoff");
            Assert(!StandardUpdateLauncher.ReadArguments(fields,"other-account",out owner),"reject other account");
            Assert(!StandardUpdateLauncher.ReadArguments(fields.Concat(new[]{"extra"}).ToArray(),LoginStartup.CurrentSid(),out owner),"no extra args");
            fields[3]="-1";
            Assert(!StandardUpdateLauncher.ReadArguments(fields,LoginStartup.CurrentSid(),out owner),"no negative PID");
            fields[3]="123";fields[1]="bad id";
            Assert(!StandardUpdateLauncher.ReadArguments(fields,LoginStartup.CurrentSid(),out owner),"reject malformed id");
            string session=Guid.NewGuid().ToString("N");
            Assert(StandardUpdateLauncher.Arguments(session,0)==UpdateRunner.WindowArg+" "+session+" "+LoginStartup.CurrentSid()+" 0",
                "fixed command and identity");
            bool denied=false;
            try { StandardUpdateLauncher.Arguments("invalid --flag",0); } catch(ArgumentException) { denied=true; }
            Assert(denied,"invalid command");
            Assert(!UpdateRunner.Signaled(UpdateRunner.WindowSignal(session)),"no false window signal");
            using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset,UpdateRunner.WindowSignal(session)))
            {
                Assert(!UpdateRunner.Signaled(UpdateRunner.WindowSignal(session)),"window starting");
                signal.Set();
                Assert(UpdateRunner.Signaled(UpdateRunner.WindowSignal(session)) &&
                    !UpdateRunner.Signaled(UpdateRunner.Signal(session)),"visible and ready-to-install signals are separate");
            }
            var latest=Parse(response);
            Assert(latest.Newer && latest.Full.Size==4321 && latest.Full.Hash==new string('A',64),"eligible version");
            Assert(!Parse(response.Replace("9.10.1","0.1.0")).Newer,"no downgrade");
            Assert(!Parse(response.Replace("9.10.1",ReleaseFeed.Current.ToString())).Newer,"same version");
            Reject(()=>Parse(response.Replace("false","true")),"draft");
            Reject(()=>Parse(response.Replace("github.com","else.invalid")),"untrusted URL");
            Reject(()=>Parse(response.Replace("sha256:","bad:")),"bad digest");
            Assert(!ReleaseFeed.Allowed(new Uri("https://github.com.example.org/a")) &&
                !ReleaseFeed.Allowed(new Uri("http://github.com/a")) &&
                ReleaseFeed.Allowed(new Uri("https://release-assets.githubusercontent.com/example")),"redirect policy");

            const string sid="S-1-5-21-31337311-77123092-232119429-1001";
            string source=Path.Combine(Path.GetTempPath(),"portable","UnifiedPeek.exe");
            string old=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "UnifiedPeek Login Startup",sid,new string('a',64),"UnifiedPeek.exe");
            Func<ElevatedTaskKind,StartupBinding> binding=k=>ElevatedLoginTask.DecodeBinding(sid,k,
                ElevatedLoginTask.BuildTaskXml(sid,old,k,source),source,Path.GetDirectoryName(old));
            var manual=binding(ElevatedTaskKind.Manual);
            var login=binding(ElevatedTaskKind.Logon);
            string approval=ElevatedLoginTask.RenewalDigest(source,manual,login,true);
            Assert(approval.Length==64 && approval==ElevatedLoginTask.RenewalDigest(source,manual,login,false),"same task records");
            Assert("-"==ElevatedLoginTask.RenewalDigest(source+"2",manual,login,true),"different package");
            Assert(approval!=ElevatedLoginTask.RenewalDigest(source,manual,null,false),"task removed");
            int done=0;
            ElevatedLoginTask.RenewPair(manual,login,(previous,undo)=>{ done++;undo.Push(()=>done--); });
            Assert(done==2,"both tasks renewed");
            done=0;
            Reject(()=>ElevatedLoginTask.RenewPair(manual,login,(previous,undo)=>{
                if(previous==login)throw new IOException("second task failed");
                done++;undo.Push(()=>done--);
            }),"failed update");
            Assert(done==0,"task rollback");
            Files();
            Console.WriteLine("Portable updater: {0} checks passed.",count);
            return count;
        }

        private static void Files()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"update-fixture-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var pack=new UpdatePackage(root,Guid.NewGuid().ToString("N"));
            pack.Create();
            var target=new Version(9,10,1);
            string fixture=Path.Combine(root,"fixture.exe");
            var assembly=AppDomain.CurrentDomain.DefineDynamicAssembly(
                new AssemblyName("UnifiedPeek"){Version=new Version(9,10,1,0)}, AssemblyBuilderAccess.Save,root);
            assembly.DefineDynamicModule("fixture","fixture.exe");
            assembly.Save("fixture.exe");
            string[] personal={@"config\settings.xml",@"config\startup.txt",@"config\keyboard.txt",@"config\search-programs.txt",
                @"logs\recent-deep-presses.log","my-notes.txt"};
            foreach(var file in personal.Concat(UpdatePackage.Files))
            {
                string path=Path.Combine(root,file);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path,"original "+file);
            }
            var stamp=DateTime.UtcNow.AddDays(-2);
            string dll=Path.Combine(root,"ACadSharp.dll");
            File.SetLastWriteTimeUtc(dll,stamp);
            stamp=File.GetLastWriteTimeUtc(dll);
            Action<bool> archive=unsafeEntry=>{
                using(var output=File.Create(pack.Archive))
                using(var zip=new ZipArchive(output,ZipArchiveMode.Create))
                    foreach(string file in UpdatePackage.Files)
                    {
                        string entry=unsafeEntry && file=="README.md" ? "../config/startup.txt" : file;
                        using(var stream=zip.CreateEntry(entry).Open())
                        {
                            byte[] bytes=file=="UnifiedPeek.exe" ? File.ReadAllBytes(fixture) :
                                Encoding.UTF8.GetBytes(file=="README.md"?"updated":"original "+file);
                            stream.Write(bytes,0,bytes.Length);
                        }
                    }
            };
            Action stage=()=>pack.Verify(UpdatePackage.Hash(pack.Archive),target,CancellationToken.None,true);
            archive(true);
            Reject(stage,"unlisted ZIP entry");
            pack.Clear();pack.Create();archive(false);
            Reject(()=>pack.Verify(new string('F',64),target,CancellationToken.None,true),"archive hash");
            stage();
            Assert(pack.Changes.SequenceEqual(new[]{"README.md","UnifiedPeek.exe"}),"only changed files");
            pack.Verify(UpdatePackage.Hash(pack.Archive),target,CancellationToken.None,false);
            Reject(()=>pack.Install(()=>{throw new IOException("authorization cancelled");},null),"cancelled authorization");
            Assert(UpdatePackage.Files.All(f=>File.ReadAllText(Path.Combine(root,f))=="original "+f),"program restored");
            pack.Clear();pack.Create();archive(false);stage();
            Reject(()=>pack.Install(delegate{},name=>{throw new IOException("busy");}),"partial install");
            Assert(File.ReadAllText(Path.Combine(root,"README.md"))=="original README.md","partial rollback");
            pack.Clear();pack.Create();archive(false);stage();
            pack.Install(delegate{},null);
            Assert(UpdatePackage.Hash(Path.Combine(root,"UnifiedPeek.exe"))==UpdatePackage.Hash(fixture),"new exe");
            Assert(File.GetLastWriteTimeUtc(dll)==stamp,"unchanged component timestamp");
            Assert(personal.All(f=>File.ReadAllText(Path.Combine(root,f))=="original "+f),"settings and logs untouched");
            pack.Clear();
            foreach(var file in personal.Concat(UpdatePackage.Files)) File.Delete(Path.Combine(root,file));
            File.Delete(fixture);
            foreach(string sub in new[]{@"tools\7-Zip","tools","config","logs"})Directory.Delete(Path.Combine(root,sub),false);
            Directory.Delete(root,false);
        }
    }
}
