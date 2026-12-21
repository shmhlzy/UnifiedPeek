using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    // No archive entry is ever interpreted as a destination path. Paths come from Files only.
    internal sealed partial class UpdatePackage
    {
        internal const long MaxArchive = 64L*1024*1024;
        internal const string Prefix = ".UnifiedPeek-update-";
        internal const string DownloadName = "download.zip", Worker = "UpdateWorker.exe";
        internal static readonly string[] Files = { "ACadSharp.dll","System.Buffers.dll","System.Memory.dll",
            "System.Numerics.Vectors.dll","System.Runtime.CompilerServices.Unsafe.dll","CAD-DEPENDENCIES.txt",
            "README.md","THIRD-PARTY-NOTICES.txt","LICENSE","tools/7-Zip/7z.exe","tools/7-Zip/7z.dll",
            "tools/7-Zip/License.txt","tools/7-Zip/LGPL-2.1.txt","tools/7-Zip/7z2606-src.7z","UnifiedPeek.exe" };

        internal readonly string Root, Stage, Id;
        internal readonly string SignalId;

        // Each retry owns a separate folder. The elevated tray listens to the window's stable event.
        internal static UpdatePackage ForDownload(string root, string session)
        {
            return new UpdatePackage(root,Guid.NewGuid().ToString("N"),session);
        }
        internal string Archive { get { return Path.Combine(Stage,DownloadName); } }
        internal string Launcher { get { return Path.Combine(Stage,Worker); } }
        private readonly Dictionary<string,string> expected = new Dictionary<string,string>();
        private readonly Dictionary<string,string> before = new Dictionary<string,string>();
        internal readonly List<string> Changes = new List<string>();

        internal static bool IsHash(string text)
        {
            return text != null && text.Length==64 && text.All(Uri.IsHexDigit);
        }

        internal static string Hash(string file)
        {
            using (var f=File.OpenRead(file)) return Hash(f);
        }

        internal static string Hash(Stream stream)
        {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }

        internal static bool ValidId(string id)
        {
            Guid parsed;
            return Guid.TryParseExact(id,"N",out parsed);
        }

        internal UpdatePackage(string root, string id) : this(root,id,id) { }

        internal UpdatePackage(string root,string id,string signalId)
        {
            if(!ValidId(signalId))throw new ArgumentException("更新会话标识无效。");
            SignalId=signalId;
            if (!ValidId(id)) throw new ArgumentException("更新目录标识无效。");
            Root=Path.GetFullPath(root);
            Id=id;
            Stage=Path.Combine(Root,Prefix+id);
            CheckPath(Stage);
        }

        private static void CheckPath(string path)
        {
            SettingsFile.VerifyPath(path,true);
        }

        private string Part(string key, bool old)
        {
            return Path.Combine(Stage,(old ? "old-" : "new-")+Array.IndexOf(Files,key)+".bin");
        }

        internal void Create()
        {
            CheckPath(Stage);
            if (Directory.Exists(Stage)) throw new IOException("更新目录已被占用。");
            Directory.CreateDirectory(Stage);
            CheckPath(Stage);
        }

        internal void Verify(string hash, Version target, CancellationToken token, bool stage)
        {
            if (!IsHash(hash) || target==null || target<=ReleaseFeed.Current)
                throw new InvalidDataException("只允许安装经过校验的更高版本。");
            CheckPath(Archive);
            expected.Clear(); before.Clear(); Changes.Clear();
            using (var stream=File.OpenRead(Archive))
            {
                if (stream.Length>MaxArchive || Hash(stream)!=hash) throw new InvalidDataException("安装包 SHA-256 不匹配。");
                stream.Position=0;
                LocalPreviewContent.ValidateOfficeZip(stream,token);
                using (var archive=new ZipArchive(stream,ZipArchiveMode.Read))
                {
                    if (archive.Entries.Count!=Files.Length) throw new InvalidDataException(
                        "新版文件清单与当前更新器不兼容，未替换文件。请从发行页下载完整便携包并解压到新目录。");
                    long remaining=128L*1024*1024;
                    foreach (string name in Files)
                    {
                        token.ThrowIfCancellationRequested();
                        var entry=archive.GetEntry(name);
                        if (entry==null || entry.FullName!=name || entry.Length<=0 ||
                            entry.Length>MaxArchive || entry.Length>remaining)
                            throw new InvalidDataException("缺少或损坏的程序文件 "+name);
                        remaining-=entry.Length;
                        string local=Path.Combine(Root,name);
                        CheckPath(local);
                        if (Directory.Exists(local)) throw new IOException("目标被文件夹占用 "+name);
                        string old=File.Exists(local) ? Hash(local) : null;
                        string temp=Part(name,false);
                        CheckPath(temp);
                        using(var data=entry.Open())
                        using(var sha=SHA256.Create())
                        {
                            using (var output=stage ? new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None) : null)
                            {
                                long left=entry.Length;
                                var buffer=new byte[65536];
                                int count;
                                while ((count=data.Read(buffer,0,buffer.Length))!=0)
                                {
                                    token.ThrowIfCancellationRequested();
                                    if ((left-=count)<0) throw new InvalidDataException("文件解压超出预期大小。");
                                    if(output!=null) output.Write(buffer,0,count);
                                    sha.TransformBlock(buffer,0,count,buffer,0);
                                }
                                if (left!=0) throw new InvalidDataException("安装包文件不完整。");
                                if (output != null) output.Flush(true);
                                sha.TransformFinalBlock(new byte[0],0,0);
                            }
                            expected[name]=BitConverter.ToString(sha.Hash).Replace("-","");
                        }
                        before[name]=old;
                        if(old!=expected[name])
                        {
                            Changes.Add(name);
                            if (!File.Exists(temp) || Hash(temp)!=expected[name]) throw new IOException("暂存文件已变化。");
                        }
                        else if (stage) File.Delete(temp);
                    }
                }
            }
            const string exe="UnifiedPeek.exe";
            if (!Changes.Contains(exe)) throw new InvalidDataException("安装包没有新版主程序。");
            var identity=AssemblyName.GetAssemblyName(Part(exe,false));
            if (identity.Name!="UnifiedPeek" || identity.Version.ToString(3)!=target.ToString())
                throw new InvalidDataException("主程序身份或版本与发行页不符。");
        }

        // Use the verified archive's hashes, including components that did not
        // need replacing. Keep the files pinned until the elevated helper exits.
        internal PinnedPath PinInstalled()
        {
            if (expected.Count != Files.Length) throw new InvalidOperationException("尚未校验更新包。");
            var pin = PinnedPath.DirectoryPath(Root, false);
            try
            {
                foreach (string name in Files)
                    if (Hash(pin.PinFile(Path.Combine(Root, name))) != expected[name])
                        throw new IOException("更新文件已变化，已停止重新授权：" + name);
                return pin;
            }
            catch { pin.Dispose(); throw; }
        }

        internal string InstalledDigest()
        {
            return TransferTransaction.Digest(Files.Select(name => expected[name]).ToArray());
        }

        internal static string ReadInstalledDigest(string root)
        {
            return TransferTransaction.Digest(Files.Select(name => {
                string path = Path.Combine(root, name);
                CheckPath(path);
                return Hash(path);
            }).ToArray());
        }

        internal void Install(Action finish,Action<string> afterWrite)
        {
            if (Changes.Count==0 || expected.Count!=Files.Length) throw new InvalidOperationException("尚未校验更新包。");
            bool keepJournal = false;
            var journal = BeginJournal();
            try
            {
                InstallFiles(finish, afterWrite);
            }
            catch (AggregateException) { keepJournal = true; throw; }
            finally
            {
                journal.Dispose();
                if (!keepJournal) EndJournal();
            }
        }

        private void InstallFiles(Action finish, Action<string> afterWrite)
        {
            var written=new List<string>();
            try
            {
                foreach(string file in Changes)
                {
                    string dest=Path.Combine(Root,file), temp=Part(file,false), old=Part(file,true);
                    CheckPath(dest); CheckPath(temp); CheckPath(old);
                    if (File.Exists(old) || Hash(temp)!=expected[file] || (File.Exists(dest) ? Hash(dest) : null)!=before[file])
                        throw new IOException("更新期间文件发生变化 "+file);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    CheckPath(dest);
                    if (before[file]==null)
                    {
                        File.Move(temp,dest);
                        written.Add(file);
                    }
                    else
                    {
                        // Replace can report failure after moving the old file.
                        written.Add(file);
                        File.Replace(temp,dest,old);
                    }
                    if(afterWrite!=null) afterWrite(file);
                }
                foreach (string file in Files)
                {
                    string target=Path.Combine(Root,file);
                    CheckPath(target);
                    if (Hash(target)!=expected[file]) throw new IOException("替换后校验失败 "+file);
                }
                finish();
            }
            catch (Exception failure)
            {
                var errors=new List<Exception>{failure};
                written.Reverse();
                foreach (string name in written)
                {
                    try
                    {
                        RestoreFile(name, false);
                    }
                    catch (Exception ex) { errors.Add(ex); }
                }
                if (errors.Count>1) throw new AggregateException("未能完全恢复，备份保留在 "+Stage,errors);
                throw;
            }
        }

        // No recursive deletion, even when a download is cancelled.
        internal void Clear(bool keepBackups=false)
        {
            try
            {
                CheckPath(Stage);
                if (!Directory.Exists(Stage)) return;
                foreach(string file in Files)
                {
                    DeleteStageFile(Part(file,false));
                    if(!keepBackups) DeleteStageFile(Part(file,true));
                }
                DeleteStageFile(Archive);
                DeleteStageFile(Launcher);
                if(!keepBackups) Directory.Delete(Stage,false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void DeleteStageFile(string path)
        {
            CheckPath(path);
            if(File.Exists(path)) File.Delete(path);
        }
    }
}
