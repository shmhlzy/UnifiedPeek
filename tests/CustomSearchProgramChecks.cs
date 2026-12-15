using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace TrackpadForceClick
{
    internal static partial class LocalPreviewChecks
    {
        internal static int RunCustomSearchPrograms()
        {
            int total = 0;
            Action<bool,string> test = (ok, label) => { Check(ok, label); total++; };
            string folder = Path.Combine(Path.GetTempPath(), "UnifiedPeek-search-" + Guid.NewGuid().ToString("N"));
            string original = PortableData.Executable;
            string name = "测试 " + Guid.NewGuid().ToString("N") + ".exe";
            string other = "test-" + Guid.NewGuid().ToString("N") + ".exe";
            string file = Path.Combine(folder,"config","search-programs.txt");
            try
            {
                PortableData.Initialize(Path.Combine(folder,"UnifiedPeek.exe"),new string[0]);
                CustomSearchPrograms.Load();
                test(!CustomSearchPrograms.HasEntries && CustomSearchPrograms.Count == 0 && !File.Exists(file),
                    "fresh installation has no implicit entries and creates no file");
                foreach (string builtin in new[]{"Everything.exe","Everything64.exe","EVERYTHING32.EXE"})
                    test(SearchResultSelection.Identify(builtin,"EVERYTHING_(1.5a)") == SearchSource.Everything,
                        "official Everything remains enabled");
                test(SearchResultSelection.Identify(other,"EVERYTHING") == SearchSource.None,"class alone cannot opt in");
                test(!SearchResultSelection.SupportsList(SearchSource.None,"EVERYTHING_LISTVIEW"),"no process match");
                test(!SearchResultSelection.SupportsList(SearchSource.Everything,"MY_LISTVIEW"),"no extension to official controls");
                test(SearchResultSelection.SupportsList(SearchSource.Custom,"MY_LISTVIEW") &&
                    SearchResultSelection.SupportsList(SearchSource.Custom,"WindowsForms10.SysListView32.app.0.1") &&
                    SearchResultSelection.SupportsList(SearchSource.Custom,"SysListView32") &&
                    !SearchResultSelection.SupportsList(SearchSource.Custom,"Edit") &&
                    !SearchResultSelection.SupportsList(SearchSource.Custom,"SysHeader32"),"compatible result lists only");
                object previous=CustomSearchPrograms.Identity;
                CustomSearchPrograms.Save(name+"\r\n"+name.ToUpperInvariant()+"\n"+other);
                test(CustomSearchPrograms.Count==2 && !ReferenceEquals(previous, CustomSearchPrograms.Identity),"dedup and invalidate keyboard cache");
                test(CustomSearchPrograms.ReadFile(file)[0]==name,"UTF-8 file round trip");
                test(SearchResultSelection.Identify(Path.Combine(folder,name.ToUpperInvariant()),"Client") == SearchSource.Custom,"explicit basename");
                test(SearchResultSelection.Identify(other,"EVERYTHING")==SearchSource.Custom,"listed compatible client");
                foreach(string alias in new[]{name.Replace(" ",""),name.Replace(" ","-"),name.Replace(".exe","64.exe"),
                    name.Replace(".exe","-x86.exe"),"unlisted-"+name})
                    test(SearchResultSelection.Identify(alias,"EVERYTHING")==SearchSource.None,"do not guess another executable");
                var identity=CustomSearchPrograms.Identity;
                foreach (string bad in new[] { "A*.exe", @"C:\Tools\Tool.exe", "tool", ".exe", "\"quoted.exe\"", "../other.exe" })
                {
                    bool rejected=false;
                    try { CustomSearchPrograms.Save(bad); } catch (FormatException) { rejected=true; }
                    test(rejected && ReferenceEquals(identity,CustomSearchPrograms.Identity) && CustomSearchPrograms.ReadFile(file).Length==2,
                        "invalid save preserves the previous selection");
                }
                CustomSearchPrograms.Load();
                test(CustomSearchPrograms.MatchesExecutable(name),"startup reads explicit names");
                CustomSearchPrograms.Save("");
                test(!CustomSearchPrograms.HasEntries && CustomSearchPrograms.ReadFile(file).Length==0,"clearing all is persistent");
                test(SearchResultSelection.Identify(name,"EVERYTHING")==SearchSource.None &&
                    SearchResultSelection.Identify("Everything.exe","EVERYTHING")==SearchSource.Everything,"only Everything remains");
                File.WriteAllText(file,"*.exe");
                CustomSearchPrograms.Load();
                test(!CustomSearchPrograms.HasEntries && !CustomSearchPrograms.MatchesExecutable(other),"invalid file fails closed");
                File.Delete(file);
                CustomSearchPrograms.Load();
                test(!CustomSearchPrograms.HasEntries && !File.Exists(file),"deleted list stays empty");
                using(var form=CustomSearchPrograms.CreateEditor(SystemFonts.MessageBoxFont,new Rectangle(0,0,900,700),CustomSearchPrograms.Save))
                {
                    var editor=(TextBox)form.Controls.Find("ExecutableNames",true)[0];
                    test(editor.Multiline && editor.Text.Length==0 && form.Controls.Find("ClearNames",true).Length==1,
                        "editor has an empty initial value and explicit clear action");
                }
                Console.WriteLine("Search program opt-in: {0} checks passed.",total);
                return total;
            }
            finally
            {
                PortableData.Initialize(original,new string[0]);
                CustomSearchPrograms.Load();
                if(File.Exists(file))File.Delete(file);
                if(Directory.Exists(Path.GetDirectoryName(file)))Directory.Delete(Path.GetDirectoryName(file));
                if(Directory.Exists(folder))Directory.Delete(folder);
            }
        }

        // Use the test executable itself as a temporary, user-listed search client.
        // No global input is generated and the real portable settings are untouched.
        internal static void CheckSearchWindow()
        {
            string path=typeof(Checks).Assembly.Location;
            string exe=Path.GetFileName(path);
            string folder=Path.Combine(Path.GetTempPath(),"UnifiedPeek-UI-"+Guid.NewGuid().ToString("N"));
            string original=PortableData.Executable;
            string settings=Path.Combine(folder,"config","search-programs.txt");
            try
            {
                PortableData.Initialize(Path.Combine(folder,"UnifiedPeek.exe"),new string[0]);
                CustomSearchPrograms.Load();
                using(var form=new Form{ShowInTaskbar=false,Opacity=0,ClientSize=new Size(620,380)})
                using(var list=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true})
                {
                    list.Columns.Add("Name",250);
                    list.Columns.Add("Path",360);
                    list.Items.Add(new ListViewItem(new[]{exe,Path.GetDirectoryName(path)}));
                    form.Controls.Add(list);
                    form.Show();
                    Application.DoEvents();
                    IntPtr root=form.Handle, hit=list.Handle;
                    Point row=list.PointToScreen(new Point(15,list.Items[0].Bounds.Top+4));
                    Func<PreviewTarget> pointer=()=>SearchResultSelection.Surface(row,hit,root,root);
                    Func<PreviewTarget> key=()=>SearchResultSelection.CaptureKeyboardList(root);
                    Check(pointer()==null && key()==null, "ignore a fresh non-Everything window");
                    CustomSearchPrograms.Save(Guid.NewGuid().ToString("N")+".exe");
                    Check(pointer()==null && key()==null, "an unrelated entry does not enable a window");
                    CustomSearchPrograms.Save(exe);
                    var clicked=pointer();
                    var selected=key();
                    Check(clicked!=null && clicked.Search==SearchSource.Custom && selected!=null &&
                        selected.KeyboardSelection && selected.ShellView==hit,"same window immediately recognized by keyboard and pointer");
                    var hovered=pointer();
                    hovered.HoverPosition=()=>row;
                    CustomSearchPrograms.Save("");
                    Check(pointer()==null && key()==null,"clearing revokes the same window without a restart");
                    SelectionIssue issue;
                    foreach(var target in new[]{clicked,selected,hovered})
                        Check(SearchResultSelection.Read(target,out issue)==null && issue==SelectionIssue.SearchRowChanged,
                            "pending requests cannot outlive removal of the client");
                    CustomSearchPrograms.Load();
                    Check(pointer()==null && key()==null,"removal survives restart");
                    Console.WriteLine("Live search-list identification, cache invalidation and pending keyboard, press and hover revocation passed.");
                }
            }
            finally
            {
                PortableData.Initialize(original,new string[0]);
                CustomSearchPrograms.Load();
                if(File.Exists(settings))File.Delete(settings);
                if(Directory.Exists(Path.GetDirectoryName(settings)))Directory.Delete(Path.GetDirectoryName(settings));
                if(Directory.Exists(folder))Directory.Delete(folder);
            }
        }
    }
}
