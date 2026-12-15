using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal static class StartupCleanupChecks
    {
        private static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidDataException("Startup cleanup: " + detail);
        }

        internal static int Run()
        {
            int count = 0;
            foreach (string app in LoginStartup.CleanupNames)
            {
                string command = "\"C:\\old folder\\已删除\\" + app + ".exe\" --tray";
                Require(LoginStartup.IsOwnedCommand(app, command), "moved " + app);
                foreach (string invalid in new[] { null, "", command + " --extra", command.Replace(".exe", "2.exe"),
                    command.Replace("C:\\", ""), command.Replace("old folder", "other.exe\" \"C:\\another"),
                    command.Replace("--tray", "--scheduled-manual") })
                {
                    Require(!LoginStartup.IsOwnedCommand(app, invalid), "unexpected command " + app);
                    ++count;
                }
                ++count;
            }
            var plan = new CleanupPlan();
            int attempts = 0;
            plan.Add("changed", "A", delegate { attempts++; throw new IOException("busy"); });
            plan.Add("other", "B", delegate { attempts++; });
            try { plan.Execute(new CleanupPlan().Digest()); } catch (IOException) { }
            Require(attempts == 0, "refuse stale confirmation");
            bool partial = false;
            try { plan.Execute(plan.Digest()); } catch (IOException ex) { partial = ex.Message.Contains("busy"); }
            Require(partial && attempts == 2, "report partial failure");
            const string sid = "S-1-5-21-12345-67890-11111-1001";
            foreach (var kind in new[] { ElevatedTaskKind.Logon, ElevatedTaskKind.Manual })
            {
                string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "UnifiedPeek Login Startup", sid, new string('a',64), "UnifiedPeek.exe");
                string xml = ElevatedLoginTask.BuildTaskXml(sid,file,kind)
                    .Replace("UnifiedPeek","TrackpadForceClick").Replace("<Enabled>true","<Enabled>false");
                string matched;
                Require(ElevatedLoginTask.MatchesTask(xml,sid,kind,out matched,true), "recognize disabled legacy task");
                Require(!ElevatedLoginTask.MatchesTask(xml,sid,kind,out matched), "keep legacy separate");
                Require(!ElevatedLoginTask.MatchesTask(xml.Replace("HighestAvailable","LeastPrivilege"),
                    sid,kind,out matched,true), "foreign task");
                count += 3;
            }
            foreach (bool legacy in new[] { false,true })
            foreach (bool cad in new[] { false,true })
            foreach (bool zip in new[] { false,true })
                count += CheckCopy(legacy,cad,zip);
            return count + 2;
        }

        private static int CheckCopy(bool legacy, bool cad, bool zip)
        {
            // Synthetic files only, in a fresh per-test directory inside the build tree.
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "copy-check-" + Guid.NewGuid().ToString("N"));
            string[] names = { legacy ? "TrackpadForceClick.exe" : "UnifiedPeek.exe", "ACadSharp.dll",
                "System.Buffers.dll","System.Memory.dll","System.Numerics.Vectors.dll",
                "System.Runtime.CompilerServices.Unsafe.dll",@"tools\7-Zip\7z.exe",@"tools\7-Zip\7z.dll" };
            var selected = names.Where((name,i) => i == 0 || (i < 6 ? cad : zip)).ToArray();
            var hashes = new StringBuilder();
            string dir;
            using (var sha = SHA256.Create())
            {
                foreach (string name in selected)
                    hashes.Append(BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(name))));
                string id = BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(hashes.ToString()))).Replace("-","").ToLowerInvariant();
                dir = Path.Combine(root,id);
            }
            foreach (string name in selected)
            {
                string file = Path.Combine(dir,name);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(file, Encoding.UTF8.GetBytes(name));
            }
            Action<string> check = path => Require(path == dir || path.StartsWith(dir + "\\",StringComparison.Ordinal), "outside fixture");
            Action delete = () => ElevatedLoginTask.DeleteCopy(dir,legacy,check,check);
            Action refuse = () => {
                bool refused = false;
                try { delete(); } catch (IOException) { refused = true; }
                Require(refused && selected.All(name => File.Exists(Path.Combine(dir,name))), "preserve whole set");
            };
            string extra = Path.Combine(dir,"keep.txt");
            File.WriteAllText(extra,"not ours");
            refuse();
            Require(File.ReadAllText(extra) == "not ours","foreign data");
            File.Delete(extra);
            string exe = Path.Combine(dir,selected[0]);
            File.AppendAllText(exe,"changed");
            refuse();
            File.WriteAllBytes(exe,Encoding.UTF8.GetBytes(selected[0]));
            using (File.Open(Path.Combine(dir,selected.Last()),FileMode.Open,FileAccess.Read,FileShare.Read)) refuse();
            delete();
            Require(!Directory.Exists(dir),"fixture removed");
            Directory.Delete(root,false);
            return 5;
        }

        internal static void InspectOnly()
        {
            foreach (string app in LoginStartup.CleanupNames)
            {
                var review = LoginStartup.Inspect(app);
                Console.WriteLine("{0} user={1}, protected={2}, skipped={3}", app, review.User.Items.Count,
                    review.Protected.Items.Count, review.User.Skipped.Count + review.Protected.Skipped.Count);
                foreach (string note in review.Protected.Skipped.Concat(review.User.Skipped)) Console.WriteLine(note);
            }
        }

        internal static void CheckWindow(string folder)
        {
            Application.EnableVisualStyles();
            Control.CheckForIllegalCrossThreadCalls = true;
            int removals = 0;
            foreach (int dpi in new[] {96,144,192,240,288})
            using (var font = new Font("Microsoft YaHei UI", 13f * dpi / 96,GraphicsUnit.Pixel))
            using (var window = new StartupCleanupWindow(font,new Rectangle(0,0,1366*dpi/96,740*dpi/96), name => {
                var r = new CleanupReview(name);
                if (name == "UnifiedPeek") r.User.Add("登录启动  旧文件夹","test",delegate { removals++; });
                return r;
            }))
            {
                window.ShowInTaskbar = false;
                window.Opacity = 0;
                window.Show();
                var inventory = (TextBox)window.Controls.Find("StartupInventory",true)[0];
                var programs = (ComboBox)window.Controls.Find("CleanupProgram",true)[0];
                var remove = (Button)window.Controls.Find("RemoveReviewed",true)[0];
                Action wait = delegate {
                    for (int i=0; i<300 && !programs.Enabled; ++i) { Application.DoEvents(); Thread.Sleep(5); }
                    Application.DoEvents();
                    Require(programs.Enabled && inventory.Height >= font.Height*4 && inventory.Bottom < remove.Parent.Top + remove.Top &&
                        remove.Right <= remove.Parent.ClientSize.Width, "dialog layout " + dpi + " " + inventory.Bounds + " " + remove.Parent.Bounds + " " + remove.Bounds);
                };
                Application.DoEvents();
                wait();
                Require(remove.Enabled && inventory.Text.Contains("旧文件夹"),"review");
                if (folder != null && dpi == 144)
                {
                    Directory.CreateDirectory(folder);
                    using (var bitmap = new Bitmap(window.Width,window.Height))
                    {
                        window.DrawToBitmap(bitmap, new Rectangle(Point.Empty,bitmap.Size));
                        bitmap.Save(Path.Combine(folder,"Cleanup.png"));
                    }
                }
                programs.SelectedIndex = 2;
                wait();
                Require(!remove.Enabled && !inventory.Text.Contains("旧文件夹") && removals == 0,"read only");
                window.Close();
            }
            Console.WriteLine("Cleanup dialog passed at five font scales.");
        }
    }
}
