using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using Size=System.Drawing.Size;

namespace TrackpadForceClick
{
    internal static class Review060Checks
    {
        private static int checks;
        private const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
        private const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Review 0.6.0: "+label);
            ++checks;
        }

        internal static int Run()
        {
            checks=0;
            Startup();
            Archives();
            Rendering();
            Selection();
            ReleaseEdges();
            Console.WriteLine("Review 0.6.0: {0} checks passed.",checks);
            return checks;
        }

        private static void Startup()
        {
            int starts=0,waits=0;
            string image=PadSession.Connect(()=>{ ++starts; return "verified"; },ms=>++waits==3,()=>false);
            Check(image=="verified" && starts==3 && waits==3,"IgnoreNew on two launches");
            int total=0;
            try { PadSession.Connect(()=>"verified",ms=>{total+=ms;return false;},()=>false); }
            catch(IOException) { }
            Check(total==8000,"bounded wait");
            bool refused=false;
            try {PadSession.Connect(()=>"unused",ms=>false,()=>true);}
            catch(OperationCanceledException) {refused=true;}
            Check(refused,"stop during startup");
            refused=false; starts=0;
            try {PadSession.Connect(()=>++starts==1 ? "original":"other",ms=>false,()=>false);}
            catch(IOException) {refused=true;}
            Check(refused && starts==2,"changed grant between attempts");
            var review=new StartupMigration {Manual=new StartupBinding{Enabled=true,IsCurrent=true},Preference="10"};
            Check(!review.Remaining().Administrator,"no grant from a residual scheduled task");
            review.Preference="01";
            Check(review.Remaining().Administrator,"grant requires opt-in and verified task");
            refused=false;
            try {LoginStartup.TransferAsync(review,new StartupOptions(false,false)).GetAwaiter().GetResult();}
            catch(ArgumentException) {refused=true;}
            Check(refused,"empty migration fails before UAC");
            var map=(IDictionary)typeof(RawPadInput).GetField("identities",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            lock(map)
            {
                map[new IntPtr(473)]=null;
                RawPadInput.ForgetAll();
                Check(map.Count==0,"device change clears cached handles");
            }
        }

        internal static void ArchiveTool(string path,bool reject)
        {
            var report=CompatibilityChecks.Run(CancellationToken.None);
            Check(reject ? report.SevenZip.Detail==LocalPreviewSevenZip.Repair :
                report.SevenZip.State==ComponentState.Verified,"tool diagnostic");
            var result=LocalPreviewContent.Read(path,LocalPreviewKind.Archive,CancellationToken.None);
            Check(result.Kind==LocalPreviewKind.Archive && result.Entries.Length==1 &&
                result.Entries[0].Name=="sample.txt" && result.Summary.Contains(LocalPreviewSevenZip.Repair)==reject,"tool fallback");
            Console.WriteLine(result.Summary);
        }

        private static void Archives()
        {
            byte[] normal;
            using(var stream=new MemoryStream())
            {
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)) Text(zip,"tiny.txt","ok");
                normal=stream.ToArray();
                LocalPreviewContent.ValidateOfficeZip(stream,CancellationToken.None);
                Check(stream.Position==0,"normal zip");
            }
            var comment=new byte[normal.Length+30];
            Buffer.BlockCopy(normal,0,comment,0,normal.Length);
            comment[normal.Length-2]=30;
            using(var stream=new MemoryStream(comment))
            {
                LocalPreviewContent.ValidateOfficeZip(stream,CancellationToken.None);
                Check(stream.Position==0,"normal zip comment");
            }
            Buffer.BlockCopy(normal,normal.Length-22,comment,normal.Length,22);
            bool invalid=false;
            try {using(var stream=new MemoryStream(comment)) LocalPreviewContent.ValidateOfficeZip(stream,CancellationToken.None);}
            catch(InvalidDataException) {invalid=true;}
            Check(invalid,"ambiguous zip tail");
            if (SurfacePenPeek.PreviewToolPolicy.CanLaunchThirdParty)
            {
                string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"bundle-"+Guid.NewGuid().ToString("N"));
                string folder=Path.Combine(root,@"tools\7-Zip");
                Directory.CreateDirectory(folder);
                string dummy=Path.Combine(folder,"7z.exe"),plugin=Path.Combine(folder,"unexpected.dll");
                try
                {
                    File.WriteAllText(dummy,"fixture");
                    bool denied;
                    Check(LocalPreviewSevenZip.LocateSevenZip(root,out denied)==null && denied,"partial bundle never uses installed 7-Zip");
                    File.WriteAllText(plugin,"not a plugin");
                    Check(LocalPreviewSevenZip.LocateSevenZip(root,out denied)==null && denied,"extra plugin rejected");
                }
                finally
                {
                    File.Delete(plugin); File.Delete(dummy); Directory.Delete(folder); Directory.Delete(Path.GetDirectoryName(folder)); Directory.Delete(root);
                }
            }
            foreach(var bytes in new[]{new byte[]{1},new byte[]{0xef,0xbb,0xbf,1}})
                using(var input=new MemoryStream(bytes))Check(PreviewJob.ReadGate(input),"job gate");
            using(var input=new MemoryStream(new byte[]{0xef,1}))
                Check(!PreviewJob.ReadGate(input),"invalid gate");
        }

        private static void Text(ZipArchive zip,string part,string text)
        {
            using(var writer=new StreamWriter(zip.CreateEntry(part).Open(),new UTF8Encoding(false))) writer.Write(text);
        }
        private static XmlDocument Xml(string text)
        {
            var document=new XmlDocument{XmlResolver=null};
            document.LoadXml(text);
            return document;
        }
        private static string Link(string id,string role,string target)
        {
            return "<Relationship Type='"+Rel+"/"+role+"' Id='"+id+"' Target='"+target+"'/>";
        }
        private static void Pixel(ZipArchive zip,string part,byte red,byte blue)
        {
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[]{blue,0,red,255},4)));
            using(var png=new MemoryStream())
            using(var stream=zip.CreateEntry(part).Open())
            {
                encoder.Save(png); png.Position=0; png.CopyTo(stream);
            }
        }
        private static void Rendering()
        {
            Check(PreviewRaster.WithinSourceBudget(8000,6000,24,true) && !PreviewRaster.WithinSourceBudget(8000,6000,24,false),"large unscaled raster");
            Check(!PreviewRaster.WithinSourceBudget(4096,4096,128,false) && !PreviewRaster.WithinSourceBudget(5,5,0,true),"depth estimates");
            Check(PreviewRaster.Fit(1,26000,64,1500,24000000,12000)==new Size(1,1500) &&
                PreviewRaster.Fit(1,26000,64,1500,24000000,11999).IsEmpty,"skinny high-bit-depth image");
            using(var input=new MemoryStream(Encoding.ASCII.GetBytes("unrecognized header here")))
            {
                input.Position=3;
                Check(!PreviewRaster.Embedded(input) && input.Position==3,"unknown bytes blocked");
            }
            using(var stream=new MemoryStream())
            {
                string wordLinks="<Relationships>";
                const string ph="<nvSpPr><nvPr><ph idx='7'/></nvPr></nvSpPr>";
                string geometry="<xfrm><off x='0' y='0'/><ext cx='952500' cy='952500'/><chExt cx='952500' cy='952500'/></xfrm>";
                string slide="<sld><cSld><spTree><grpSp><grpSpPr>"+geometry+"</grpSpPr><sp>"+ph+"<spPr/></sp></grpSp></spTree></cSld></sld>";
                string layout="<sldLayout xmlns:r='"+Rel+"'><cSld><spTree><sp>"+ph+"<spPr>"+geometry+
                    "<blipFill><blip r:embed='image'/></blipFill></spPr></sp></spTree></cSld></sldLayout>";
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
                {
                    Text(zip,"ppt/slides/slide1.xml",slide);
                    Text(zip,"ppt/layout.xml",layout);
                    Text(zip,"ppt/slides/_rels/slide1.xml.rels","<Relationships>"+Link("layout","slideLayout","../layout.xml")+
                        Link("image","image","../blue.png")+"</Relationships>");
                    Text(zip,"ppt/_rels/layout.xml.rels","<Relationships>"+Link("image","image","red.png")+"</Relationships>");
                    Pixel(zip,"ppt/blue.png",0,255); Pixel(zip,"ppt/red.png",255,0);
                    for(int i=0;i<17;i++)
                    {
                        wordLinks+=Link("x"+i,"image",i+".png");
                        Pixel(zip,"word/"+i+".png",255,0);
                    }
                }
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
                {
                    var package=new PowerPointPackage(zip,CancellationToken.None);
                    using(package.Fonts)
                    {
                        const string part="ppt/slides/slide1.xml";
                        Check(package.Target(part,"image","image")=="ppt/blue.png" &&
                            package.Target("ppt/layout.xml","image","image")=="ppt/red.png","relationship namespace per part");
                        bool partial;
                        var bitmap=PowerPointDrawing.Render(package,part,package.Read(part),100,100,new Size(100,100),out partial);
                        var pixel=new byte[4];
                        if(bitmap!=null) bitmap.CopyPixels(new System.Windows.Int32Rect(50,50,1,1),pixel,4,0);
                        Check(bitmap!=null && pixel[2]>200 && pixel[0]<35,"layout fill inside a group resolves against its own part");
                        var word=new WordPreviewLayout(zip,"word/document.xml",Xml(wordLinks+"</Relationships>"),null,null,true,
                            CancellationToken.None,package.Fonts);
                        var method=typeof(WordPreviewLayout).GetMethod("InlinePicture",Private);
                        Func<int,object> picture=i=>method.Invoke(word,new object[]{Xml("<p xmlns:r='"+Rel+"'><blip r:embed='x"+i+"'/></p>").DocumentElement,240d});
                        for(int i=0;i<16;i++) Check(picture(i)!=null,"Word image "+i);
                        Check(picture(16)==null && picture(0)!=null,"full Word image cache reuses existing entries");
                    }
                }
            }
            Fonts();
        }

        private static void Fonts()
        {
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"arial.ttf");
            if(!File.Exists(path)) {Console.WriteLine("No Arial fixture on this machine.");return;}
            var metadata=new GlyphTypeface(new Uri(path));
            string family=System.Linq.Enumerable.First(metadata.FamilyNames.Values);
            string table="<presentation xmlns:r='"+Rel+"'><embeddedFontLst>";
            foreach(string name in new[]{"MismatchedFamily",family})
                table+="<embeddedFont><font typeface='"+System.Security.SecurityElement.Escape(name)+"'/><regular r:id='f'/></embeddedFont>";
            var slides=Xml(table+"</embeddedFontLst></presentation>");
            var links=Xml("<Relationships>"+Link("f","font","font.ttf")+"</Relationships>");
            using(var stream=new MemoryStream())
            {
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
                using(var writer=zip.CreateEntry("ppt/font.ttf").Open())
                using(var file=File.OpenRead(path)) file.CopyTo(writer);
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
                using(var fonts=new OfficeEmbeddedFonts(zip,"ppt/presentation.xml",links,slides.DocumentElement,CancellationToken.None))
                {
                    var packages=(IDictionary)typeof(OfficeEmbeddedFonts).GetField("packages",Private).GetValue(fonts);
                    var resolve=typeof(OfficeEmbeddedFonts).GetMethod("Resolve",Private);
                    Func<string,bool,object> get=(name,bold)=>resolve.Invoke(fonts,new object[]{name,bold,false});
                    Check(get("MismatchedFamily",false)==null && packages.Count==0,"wrong family releases package");
                    var regular=get(family,false);
                    Check(regular!=null && ReferenceEquals(regular,get(family,true)) && packages.Count==1,"styles reuse one regular face");
                }
            }
        }

        private static void ReleaseEdges()
        {
            foreach (string prefix in new[]{@"\\?\",@"\\.\"})
            {
                foreach (string rest in new[]{@"Global\UNC\",@"GLOBALROOT\??\UNC\",@"GLOBALROOT\GLOBAL??\UNC\",@"GLOBALROOT\Device\RdpDr\"})
                    Check(PreviewNetwork.IsRemote(prefix+rest+@"server\share\file"),"remote namespace "+prefix+rest);
                Check(PreviewNetwork.DrivePath(prefix+@"Z:\dir")==@"Z:\dir","drive designator");
                Check(!PreviewNetwork.IsRemote(prefix+@"GLOBALROOT\Device\HarddiskVolume5\test"),"local device");
                Check(PreviewNetwork.UniversalPath(prefix+@"C:\path")==prefix+@"C:\path","unmapped name preserved");
            }
            using (var slots=new SemaphoreSlim(1,1))
            {
                foreach (Exception error in new Exception[]{new IOException("network"),new TimeoutException("network")})
                {
                    Exception seen=null;
                    try
                    {
                        PreviewNetwork.ReadAsync(slots,ct=>LocalPreviewSevenZip.ReadWithRejectedBundle(
                            ()=>{ throw error; },ct),CancellationToken.None).GetAwaiter().GetResult();
                    }
                    catch (Exception ex) { seen=ex; }
                    Check(object.ReferenceEquals(error,seen),"archive fallback preserves the remote error");
                }
            }
            bool local=false;
            try { LocalPreviewSevenZip.ReadWithRejectedBundle(()=>{throw new IOException();},CancellationToken.None); }
            catch(LocalPreviewReadException ex) { local=ex.Issue==LocalPreviewIssue.ArchiveToolInvalid; }
            Check(local,"local invalid bundle still prompts for repair");
            var bounds=new System.Windows.Rect(4,5,20,10);
            var row=new PreviewTarget {CommonPicker=true, PickerRowBounds=bounds, HoverBounds=bounds,
                ResolvedItem=ShellPreviewItem.FromNames("old.txt",@"C:\old.txt",@"C:\old.txt")};
            PreviewSession.ResetPickerRow(row);
            Check(row.ResolvedItem==null && row.PickerRowBounds.IsEmpty && row.HoverBounds.IsEmpty && row.CommonPicker,
                "picker retry forgets the row, preserves the dialog");
            var metadata=new PickerRowMetadata("1 KB",null);
            var started=new TaskCompletionSource<int>();
            PreviewPreparation pending=null;
            pending=new PreviewPreparation(row,false,
                delegate(PreviewTarget target,System.Windows.Automation.AutomationElement cached,out SelectionIssue issue) {
                    issue=SelectionIssue.None;
                    pending.Cancel();
                    int canceled=0;
                    try { metadata.Matches(null); } catch(OperationCanceledException) { ++canceled; }
                    try { PickerSearchIndex.Confirm(new[]{@"C:\old.txt"},"old.txt",null,metadata,
                        folder=>{throw new InvalidOperationException("canceled path reached scope check");},out issue); }
                    catch(OperationCanceledException) { ++canceled; }
                    started.TrySetResult(canceled);
                    return null;
                }, t=>true);
            pending.Resolve(row,result=>started.TrySetResult(0));
            Check(started.Task.Wait(2500) && started.Task.Result==2,"cancel before candidate or metadata I/O");
            Check(LocalPreviewCad.DecodeBitmap(new byte[]{137,80,78,71,13,10,26,10,0,0,0,0},new Size(64,64))==null,
                "malformed CAD bitmap remains eligible for fallback");
            Check(SurfacePenPeek.PenInput.ReentrantReleaseCheck(),"disposal during pen range change");
        }

        private static void Selection()
        {
            foreach(string path in new[]{@"\\.\GLOBALROOT\Device\Mup\server\dir",@"\\.\GLOBALROOT\Device\LanmanRedirector\server\dir",
                @"\\?\GLOBALROOT\Device\WebDavRedirector\server\dir"})
                Check(PreviewNetwork.IsRemote(path),"redirector path");
            Check(PreviewNetwork.IsRemote(@"\\.\Z:\folder")==PreviewNetwork.IsRemote(@"Z:\folder"),"device drive");
            var target=new PreviewTarget{CommonPicker=true};
            using(var done=new ManualResetEventSlim())
            {
                var p=new PreviewPreparation(target,false,delegate(PreviewTarget t,System.Windows.Automation.AutomationElement row,out SelectionIssue issue) {
                    throw new InvalidOperationException("transient provider");
                },t=>true);
                SelectionResult result=null;
                p.Resolve(target,r=>{result=r;done.Set();});
                Check(done.Wait(2500) && result.Failure==null && result.Issue==SelectionIssue.ProviderPending,"transient provider may retry");
                p.Cancel(); p.Cancel();
            }
            using(var slots=new SemaphoreSlim(1,1))
            {
                bool timeout=false;
                try
                {
                    PreviewNetwork.ReadAsync<int>(slots,ct=>{
                        ct.Register(()=>{throw new InvalidOperationException("simulated callback failure");});
                        ct.WaitHandle.WaitOne(1500);
                        return 1;
                    },CancellationToken.None,150).GetAwaiter().GetResult();
                }
                catch(TimeoutException) { timeout=true; }
                Check(timeout && slots.Wait(2000),"cleanup does not mask timeout or leak worker");
            }
        }
    }
}
