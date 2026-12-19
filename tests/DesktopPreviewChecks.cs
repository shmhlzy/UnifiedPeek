using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace TrackpadForceClick
{
    internal static partial class LocalPreviewChecks
    {
        private static string Sample(string name)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "preview-fixtures", name);
        }

        private static void Pack(string name, Dictionary<string,string> parts, string binaryPart, byte[] data)
        {
            using (var zip = new ZipArchive(File.Create(Sample(name)), ZipArchiveMode.Create))
            {
                foreach (var pair in parts)
                    using (var text = new StreamWriter(zip.CreateEntry(pair.Key).Open(), new UTF8Encoding(false)))
                        text.Write(pair.Value);
                using (var stream = zip.CreateEntry(binaryPart).Open()) stream.Write(data, 0, data.Length);
            }
        }

        // Pass a local, embeddable TTF whose family isn't installed. Never distribute the fixtures.
        internal static int PrepareDesktopPreviews(string fontPath)
        {
            if (LoginStartup.IsAdministrator) return 81;
            Directory.CreateDirectory(Sample(""));
            using (var drawings = new CadFixtures())
            {
                File.Copy(drawings.ClearDwg, Sample("无缩略图.dwg"), true);
                File.Copy(drawings.ClearDwg, Sample("无缩略图.dwt"), true);
                File.Copy(drawings.PngDwg, Sample("有缩略图.dwg"), true);
            }
            WritePdfFixture(Sample("pages.pdf"));
            File.WriteAllBytes(Sample("invalid.pdf"), new byte[16]);
            File.WriteAllBytes(Sample("invalid.7z"), new byte[16]);
            File.WriteAllBytes(Sample("archive.7z"), Convert.FromBase64String(
                "N3q8ryccAARt/d7sbwAAAAAAAAAhAAAAAAAAADtl6w4BAANEQVRBAAAAgTMHrg/OP8PniCoxHVtcPWSisXH9Sa5g9W1+lCqID2xDxbyz5I9KliIPtJQb/UF9FFgj7wmBIs2J/23tBmzKRdw3uD79lswMeuDWYd2NIne/yAdY2Ca3P6v3bEeGb+whxOKfKYAXBggBCWcABwsBAAEjAwEBBV0AEAAADICGCgEZ5Q0jAAA="));
            var font = new System.Windows.Media.GlyphTypeface(new Uri(Path.GetFullPath(fontPath)));
            string family = font.FamilyNames[System.Globalization.CultureInfo.GetCultureInfo("en-US")];
            Console.WriteLine("Embedded fixture face: " + family);
            using (var fonts = new OfficeFonts())
            {
                fonts.Family(family);
                if (!fonts.Missing(family)) throw new InvalidOperationException("Fixture face already installed.");
            }
            family = System.Security.SecurityElement.Escape(family);
            var bytes = File.ReadAllBytes(fontPath);
            const string r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            const string rel = "http://schemas.openxmlformats.org/package/2006/relationships";
            const string w = "xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main' xmlns:r='"+r+"'";
            Pack("font.docx", new Dictionary<string,string> {
                {"word/document.xml","<w:document "+w+"><w:body><w:p><w:r><w:rPr><w:rFonts w:ascii='"+family+
                    "' w:hAnsi='"+family+"'/></w:rPr><w:t>Office preview</w:t></w:r></w:p></w:body></w:document>"},
                {"word/fontTable.xml","<w:fonts "+w+"><w:font w:name='"+family+"'><w:embedRegular r:id='f'/></w:font></w:fonts>"},
                {"word/_rels/fontTable.xml.rels","<Relationships xmlns='"+rel+"'><Relationship Id='f' Type='"+r+
                    "/font' Target='fonts/font.ttf'/></Relationships>"}
            }, "word/fonts/font.ttf", bytes);
            const string p = "xmlns:p='http://schemas.openxmlformats.org/presentationml/2006/main' xmlns:a='http://schemas.openxmlformats.org/drawingml/2006/main' xmlns:r='"+r+"'";
            Pack("font.pptx", new Dictionary<string,string> {
                {"ppt/presentation.xml","<p:presentation "+p+"><p:sldIdLst><p:sldId id='256' r:id='s'/></p:sldIdLst>"+
                    "<p:embeddedFontLst><p:embeddedFont><p:font typeface='"+family+
                    "'/><p:regular r:id='f'/></p:embeddedFont></p:embeddedFontLst></p:presentation>"},
                {"ppt/_rels/presentation.xml.rels","<Relationships xmlns='"+rel+"'><Relationship Id='s' Type='"+r+
                    "/slide' Target='slides/slide1.xml'/><Relationship Id='f' Type='"+r+"/font' Target='fonts/font.fntdata'/></Relationships>"},
                {"ppt/slides/slide1.xml","<p:sld "+p+"><p:cSld><p:spTree><p:sp><p:spPr><a:xfrm><a:off x='0' y='0'/>"+
                    "<a:ext cx='6000000' cy='1800000'/></a:xfrm></p:spPr><p:txBody><a:bodyPr/><a:p><a:r><a:rPr sz='2500'>"+
                    "<a:latin typeface='"+family+"'/></a:rPr><a:t>Office preview</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld></p:sld>"}
            }, "ppt/fonts/font.fntdata", bytes);
            Pack("vector.vstx", new Dictionary<string,string> {
                {"_rels/.rels","<Relationships xmlns='"+rel+"'><Relationship Id='d' Type='http://schemas.microsoft.com/visio/2010/relationships/document' Target='visio/document.xml'/>"+
                    "<Relationship Id='c' Type='"+rel+"/metadata/thumbnail' Target='docProps/thumbnail.emf'/></Relationships>"},
                {"visio/document.xml","<VisioDocument xmlns='http://schemas.microsoft.com/office/visio/2012/main'/>"}
            }, "docProps/thumbnail.emf", Review054Checks.Drawing());
            File.Copy(Sample("vector.vstx"), Sample("only-vector.vstx"), true);
            using (var zip = new ZipArchive(File.Open(Sample("vector.vstx"), FileMode.Open, FileAccess.ReadWrite), ZipArchiveMode.Update))
            using (var stream = zip.CreateEntry("docProps/thumbnail.png").Open())
            using (var small = new Bitmap(16, 12))
                small.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return 0;
        }

        // Only the checks EXE has this fault injection. Stop the disposable worker
        // after the pipe client connects, without sending a reply.
        private static string StopName(string pid) { return @"Local\UnifiedPeek.Tests.EarlyExit." + pid; }

        internal static bool ExitPreviewEarly(string[] args)
        {
            if (args.Length != 4 || (args[0] != "--preview-desktop" && args[0] != "--preview-emf-raster") ||
                !UpdatePackage.ValidId(args[1]) || LoginStartup.IsAdministrator) return false;
            EventWaitHandle signal;
            if (!EventWaitHandle.TryOpenExisting(StopName(args[3]), EventWaitHandleRights.Synchronize, out signal)) return false;
            using (signal)
            using (var pipe = ElevatedPipe.CreateServer((args[0] == "--preview-desktop" ? "UnifiedPeek.Preview." : "UnifiedPeek.EMF.") + args[1]))
            {
                if (ElevatedPipe.WaitForConnection(pipe).Wait(4000)) Thread.Sleep(35);
            }
            return true;
        }

        internal static int CheckDesktopPreviews(bool admin)
        {
            if (LoginStartup.IsAdministrator != admin) return 80;
            ElevationGuard.RememberImage();
            int step = 10;
            Action<bool,string> test = (ok, name) => {
                if (!ok) throw new InvalidOperationException("Failed: " + name);
                Console.WriteLine("OK " + step++ + " " + name);
            };
            var token = CancellationToken.None;
            var size = new Size(720, 600);
            string drawing = Sample("无缩略图.dwg"), archive = Sample("archive.7z");
            try
            {
                var t = Stopwatch.StartNew();
                var dwg = LocalPreviewDwg.ReadDesktop(drawing, token);
                test(dwg.Issue == LocalPreviewIssue.None && HasCadLines(dwg.Image) && dwg.Image.PixelWidth == 1800,
                    "DWG geometry without a thumbnail " + dwg.Issue + " " + t.ElapsedMilliseconds + " ms");
                LocalPreviewContent first = null;
                var dwt = LocalPreviewCad.Read(Sample("无缩略图.dwt"), 0, size, token, page => first = page);
                test(first != null && first.PageImage == null && HasCadLines(dwt.PageImage), "DWT starts without thumbnail");
                var fallback = LocalPreviewCad.Read(Sample("有缩略图.dwg"), 0, size, token, page => first = page);
                test(first.PageImage != null && fallback.PageImage != null && fallback.Issue == LocalPreviewIssue.DwgRenderFailed,
                    "bad drawing retains its thumbnail");
                var seven = CompatibilityChecks.CheckDesktopSevenZip(token);
                test(seven.State == ComponentState.Verified, "7-Zip ordinary startup " + seven.State + " " + seven.Detail);
                var entries = new List<LocalPreviewSevenZip.Entry>();
                test(LocalPreviewSevenZip.ReadDesktopListing(archive, entries, token) &&
                    entries.Exists(e => e.Path.EndsWith("readme.txt") && e.Size == 4), "real 7-Zip listing");
                var tree = LocalPreviewContent.Read(archive, LocalPreviewKind.Archive, token);
                test(tree.Kind == LocalPreviewKind.Archive && tree.Entries[0].Children[0].Name == "readme.txt", "archive tree");
                foreach (string name in new[] { "font.docx", "font.pptx" })
                {
                    first = null;
                    var page = LocalPreviewOffice.Read(Sample(name), token, size, x => first = x);
                    test(page.PageImage != null && page.PageImage.IsFrozen && (page.Summary ?? "").IndexOf("字体已替代", StringComparison.Ordinal) < 0 &&
                        (!admin || (first != null && first.NeedsDesktopFont && first.PageImage != null && !page.NeedsDesktopFont)),
                        "embedded font " + name + " " + page.Summary);
                    if (!admin) test(LocalPreviewOffice.DesktopPage(Sample(name), size, page, token) != page, "office pipe " + name);
                }
                var vector = LocalPreviewVisio.Read(Sample("vector.vstx"), 0, size, token);
                test(vector.PageImage != null && vector.PageImage.PixelWidth == 80, "declared vector preferred");
                test(LocalPreviewPdf.Read(Sample("pages.pdf"), 0, size, token).PageImage != null, "PDF page");
                bool rejected = false;
                try { LocalPreviewPdf.Read(Sample("invalid.pdf"), 0, size, token); }
                catch (IOException) { rejected = true; }
                catch (InvalidDataException) { rejected = true; }
                test(rejected, "invalid PDF declined");
                var invalid = LocalPreviewContent.Read(Sample("invalid.7z"), LocalPreviewKind.Archive, token);
                test(invalid.Kind == LocalPreviewKind.Details && invalid.Issue != LocalPreviewIssue.None, "invalid archive shows file information");
                bool created;
                var access = new EventWaitHandleSecurity();
                access.SetAccessRule(new EventWaitHandleAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User,
                    EventWaitHandleRights.FullControl, AccessControlType.Allow));
                using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName(UpdateRunner.Pid.ToString()), out created, access))
                {
                    test(LocalPreviewDwg.ReadDesktop(drawing,token).Issue == LocalPreviewIssue.DwgRenderFailed, "DWG worker early exit");
                    foreach (string file in new[] { "font.docx", "font.pptx" })
                    {
                        var original = new LocalPreviewContent { Title = "fixture", PageImage = vector.PageImage };
                        test(LocalPreviewOffice.DesktopPage(Sample(file), size, original, token) == original, "preserve page on early exit " + file);
                    }
                    bool failed = false;
                    try { LocalPreviewSevenZip.ReadDesktopListing(archive, entries, token); }
                    catch (IOException) { failed = true; }
                    test(failed, "7-Zip early exit");
                    var retry = LocalPreviewContent.Read(archive, LocalPreviewKind.Archive, token);
                    test(retry.Kind == LocalPreviewKind.Archive || retry.Kind == LocalPreviewKind.Details, "tar or file info on worker failure");
                    if (admin)
                    {
                        var details = LocalPreviewCad.Read(drawing, 0, size, token);
                        test(details.Kind == LocalPreviewKind.Details && details.Issue == LocalPreviewIssue.DwgRenderFailed,
                            "aborted DWG without thumbnail uses details");
                        foreach (string doc in new[] { "font.docx", "font.pptx" })
                        {
                            var safe = LocalPreviewOffice.Read(Sample(doc), token, size);
                            test(safe.PageImage != null && safe.NeedsDesktopFont && safe.Summary.Contains("字体已替代"),
                                "aborted font process preserves local layout " + doc);
                        }
                        var text = LocalPreviewVisio.Read(Sample("only-vector.vstx"), 0, size, token);
                        test(text.PageImage == null && text.Summary.Contains("无法绘制"), "Visio fallback without bitmap");
                        var thumb = LocalPreviewVisio.Read(Sample("vector.vstx"), 0, size, token);
                        test(thumb.PageImage != null && thumb.PageImage.PixelWidth == 16, "Visio fallback on early exit");
                    }
                }
                var cancelledToken = new CancellationToken(true);
                foreach (Action read in new Action[] {
                    () => LocalPreviewSevenZip.ReadDesktopListing(archive, entries, cancelledToken),
                    () => LocalPreviewOffice.DesktopPage(Sample("font.docx"),size,null,cancelledToken),
                    () => LocalPreviewOffice.DesktopPage(Sample("font.pptx"),size,null,cancelledToken),
                    () => LocalPreviewVisio.Read(Sample("vector.vstx"),0,size,cancelledToken),
                    () => LocalPreviewPdf.Read(Sample("pages.pdf"),0,size,cancelledToken) })
                {
                    bool stopped = false;
                    try { read(); }
                    catch (OperationCanceledException) { stopped = true; }
                    test(stopped, "honor cancellation before file access");
                }
                using (var source = new CancellationTokenSource(25))
                {
                    bool cancelled = false;
                    try { LocalPreviewDwg.ReadDesktop(drawing,source.Token); }
                    catch (OperationCanceledException) { cancelled = true; }
                    test(cancelled, "cancel pending desktop read");
                }
                test(LocalPreviewDwg.ReadDesktop(drawing,token).Image != null, "subsequent render after cancellation and failures");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine("Step " + step + " " + error); return step; }
        }
    }
}
