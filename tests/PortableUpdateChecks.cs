using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            var area = new System.Drawing.Rectangle(-1920, 40, 1920, 1040);
            var size = new System.Drawing.Size(600,400);
            Assert(UpdateWindowFocus.Center(new System.Drawing.Rectangle(-1600,150,1000,700),size,area) ==
                new System.Drawing.Point(-1400,300),"center on the settings monitor");
            Assert(UpdateWindowFocus.Center(new System.Drawing.Rectangle(-400,780,900,700),size,area) ==
                new System.Drawing.Point(-600,680),"stay inside the working area");
            Assert(UpdateWindowFocus.Center(new System.Drawing.Rectangle(-2200,-300,700,500),size,area) ==
                area.Location,"respect negative origins and the taskbar");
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
            Assert(!manual.IsCurrent && !login.IsCurrent,"legacy tray tasks are never reusable");
            // The 0.5.5 updater produced its renewal fingerprint before replacing the files.
            manual.IsCurrent=login.IsCurrent=true;
            string approval=ElevatedLoginTask.RenewalDigest(source,manual,login,true);
            Assert(approval.Length==64 && approval==ElevatedLoginTask.RenewalDigest(source,manual,login,false),"same task records");
            Assert("-"==ElevatedLoginTask.RenewalDigest(source+"2",manual,login,true),"different package");
            Assert(approval!=ElevatedLoginTask.RenewalDigest(source,manual,null,false),"task removed");
            int done=0;
            ElevatedLoginTask.RenewPair(manual,login,(kind,previous,register,enabled,undo)=>{
                Assert(register==(kind==ElevatedTaskKind.Manual),"Only pad assistant may be elevated");
                done++;undo.Push(()=>done--);
            },undo=>done++);
            Assert(done==3,"ordinary login and pad, remove legacy login");
            done=0;
            Reject(()=>ElevatedLoginTask.RenewPair(manual,login,(kind,previous,register,enabled,undo)=>{
                if(previous==login)throw new IOException("second task failed");
                done++;undo.Push(()=>done--);
            },undo=>{done++;undo.Push(()=>done--);}),"failed update");
            Assert(done==0,"task and Run rollback");
            ElevationGuard.RememberImage();
            var launch = new[] {"--helper", "--launch-sha256", new string('0',64)};
            Assert(!ElevationGuard.CheckLaunch(ref launch), "reject a changed launch image");
            launch[2]=UpdatePackage.Hash(typeof(PortableUpdateChecks).Assembly.Location);
            Assert(ElevationGuard.CheckLaunch(ref launch) && launch.SequenceEqual(new[] {"--helper"}), "preserve exact helper arguments");
            Files();
            Console.WriteLine("Portable updater: {0} checks passed.",count);
            return count;
        }

        internal static int Interrupt(string id, string stageId, string stop)
        {
            if (!UpdatePackage.ValidId(id) || !UpdatePackage.ValidId(stageId) ||
                (stop != "README.md" && stop != "UnifiedPeek.exe" && stop != "tools/7-Zip/7z2606-src.7z")) return 1;
            var fixture = new UpdatePackage(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"update-fixture-"+id),stageId);
            fixture.Verify(UpdatePackage.Hash(fixture.Archive),new Version(9,10,1),CancellationToken.None,false);
            fixture.Install(delegate {}, name => { if (name == stop) Environment.Exit(77); });
            return 2;
        }

        private static void Files()
        {
            string id=Guid.NewGuid().ToString("N");
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"update-fixture-"+id);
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
            bool updateTools = false;
            Action<bool> archive=unsafeEntry=>{
                using(var output=File.Create(pack.Archive))
                using(var zip=new ZipArchive(output,ZipArchiveMode.Create))
                    foreach(string file in UpdatePackage.Files)
                    {
                        string entry=unsafeEntry && file=="README.md" ? "../config/startup.txt" : file;
                        using(var stream=zip.CreateEntry(entry).Open())
                        {
                            byte[] bytes=file=="UnifiedPeek.exe" ? File.ReadAllBytes(fixture) :
                                Encoding.UTF8.GetBytes(file=="README.md" || (updateTools && file.StartsWith("tools/",StringComparison.Ordinal))
                                    ? "updated" : "original "+file);
                            stream.Write(bytes,0,bytes.Length);
                        }
                    }
            };
            Action stage=()=>pack.Verify(UpdatePackage.Hash(pack.Archive),target,CancellationToken.None,true);
            archive(true);
            Reject(stage,"unlisted ZIP entry");
            foreach (var change in new[] {"add","remove"})
            {
                archive(false);
                using (var file = File.Open(pack.Archive, FileMode.Open, FileAccess.ReadWrite))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Update))
                {
                    if (change == "add") zip.CreateEntry("other.dll");
                    else zip.GetEntry("System.Memory.dll").Delete();
                }
                Reject(stage,"unexpected package layout: " + change);
            }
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
            Action<string> interrupt = stop => {
                pack.Clear(); pack.Create(); archive(false); stage();
                using (ElevationGuard.PinRuntime(typeof(PortableUpdateChecks).Assembly.Location))
                using (var worker = Process.Start(new ProcessStartInfo(typeof(PortableUpdateChecks).Assembly.Location,
                    "--interrupt-fixture " + id + " " + pack.Id + " " + stop) { UseShellExecute=false, CreateNoWindow=true }))
                    Assert(worker.WaitForExit(15000) && worker.ExitCode==77, "worker stopped after "+stop);
            };
            if (!LoginStartup.IsAdministrator)
            {
                string readme = Path.Combine(root,"README.md");
                string record = Path.Combine(root,UpdatePackage.JournalName);
                pack.Clear(); pack.Create(); archive(false); stage();
                FileStream locked = null;
                bool incomplete = false;
                try
                {
                    pack.Install(delegate {}, name => {
                        locked = File.Open(readme,FileMode.Open,FileAccess.Read,FileShare.None);
                        throw new IOException("synthetic rollback failure");
                    });
                }
                catch (AggregateException) { incomplete = true; }
                finally { if (locked != null) locked.Dispose(); }
                Assert(incomplete && File.Exists(record) && UpdatePackage.Recover(root)!=null &&
                    File.ReadAllText(readme)=="original README.md","retry failed rollback after lock release");
                // Interrupt after every tool has been backed up, then simulate the missing subdirectory.
                updateTools = true;
                interrupt("tools/7-Zip/7z2606-src.7z");
                updateTools = false;
                var tools = UpdatePackage.Files.Where(f => f.StartsWith("tools/",StringComparison.Ordinal)).ToArray();
                foreach (string file in tools) File.Delete(Path.Combine(root, file));
                Directory.Delete(Path.Combine(root, "tools", "7-Zip"), false);
                Directory.Delete(Path.Combine(root, "tools"), false);
                Assert(UpdatePackage.Recover(root)!=null && tools.All(f => File.ReadAllText(Path.Combine(root,f))=="original "+f),
                    "restore a missing tools directory from verified backups");
                File.Delete(readme);
                interrupt("README.md");
                Assert(UpdatePackage.Recover(root)!=null && !File.Exists(readme),"remove verified new file without a predecessor");
                File.WriteAllText(readme,"original README.md");
                interrupt("README.md");
                Assert(File.ReadAllText(readme)=="updated" && File.Exists(record), "interrupted install recorded");
                string backup = Directory.GetFiles(pack.Stage,"old-*.bin").Single();
                File.WriteAllText(backup,"damaged");
                Reject(()=>UpdatePackage.Recover(root),"broken backup");
                Assert(File.Exists(record) && File.ReadAllText(readme)=="updated", "failed recovery preserves evidence");
                File.WriteAllText(backup,"original README.md");
                var bytes = File.ReadAllBytes(record);
                File.WriteAllText(record,"invalid");
                Reject(()=>UpdatePackage.Recover(root),"damaged journal");
                File.WriteAllBytes(record,bytes);
                File.WriteAllText(readme,"personal edit");
                Reject(()=>UpdatePackage.Recover(root),"unexpected local edit");
                Assert(File.ReadAllText(readme)=="personal edit" && File.Exists(record),"leave changes for inspection");
                File.WriteAllText(readme,"updated");
                Assert(UpdatePackage.Recover(root)!=null && File.ReadAllText(readme)=="original README.md" &&
                    UpdatePackage.Recover(root)==null,"startup restores partial update exactly once");
                interrupt("UnifiedPeek.exe");
                Assert(UpdatePackage.Recover(root)!=null && UpdatePackage.Hash(Path.Combine(root,"UnifiedPeek.exe"))==
                    UpdatePackage.Hash(fixture) && File.ReadAllText(readme)=="updated" && !File.Exists(record),
                    "verify completed file set after worker exit");
                File.WriteAllText(readme,"original README.md");
                File.WriteAllText(Path.Combine(root,"UnifiedPeek.exe"),"original UnifiedPeek.exe");
            }
            pack.Clear();pack.Create();archive(false);stage();
            pack.Install(delegate {
                string exe = Path.Combine(root,"UnifiedPeek.exe");
                using (pack.PinInstalled())
                {
                    Assert(UpdatePackage.ReadInstalledDigest(root)==pack.InstalledDigest(),"helper sees the verified bytes");
                    Reject(()=>File.Move(exe,exe+".moved"),"renaming the held EXE");
                    Reject(()=>File.WriteAllText(dll,"changed"),"modifying a held dependency");
                }
                Reject(()=>ElevationGuard.PinImage(exe,new string('0',64)).Dispose(),"wrong launch hash");
                string readme = Path.Combine(root,"README.md");
                File.WriteAllText(readme,"changed");
                Reject(()=>pack.PinInstalled().Dispose(),"post-verify change before handoff");
                File.WriteAllText(readme,"updated");
            },null);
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
