using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TrackpadForceClick
{
    internal sealed partial class UpdatePackage
    {
        internal const string JournalName = ".UnifiedPeek-update.pending";
        private const string JournalVersion = "UnifiedPeek/1";
        private string Journal { get { return Path.Combine(Root, JournalName); } }

        // The previous and next hashes give every file a recoverable state even
        // if the worker died between Replace and recording its return value.
        // No destination names or executable commands come from this record.
        private FileStream BeginJournal()
        {
            CheckPath(Journal);
            var lines = new List<string> { JournalVersion, Id };
            foreach (string name in Files)
                lines.Add((before[name] ?? "-") + " " + expected[name]);
            lines.Add(TransferTransaction.Digest(lines.ToArray()));
            byte[] bytes = Encoding.ASCII.GetBytes(string.Join("\n", lines));
            var output = new FileStream(Journal, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                output.Write(bytes, 0, bytes.Length);
                output.Flush(true);
                return output;
            }
            catch
            {
                output.Dispose();
                EndJournal();
                throw;
            }
        }

        private void EndJournal()
        {
            // A cleanup failure must never roll back an already renewed task.
            // A left-over record is safe to recheck on the next launch.
            try { CheckPath(Journal); File.Delete(Journal); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static UpdatePackage ReadJournal(string root, FileStream input)
        {
            const string invalid = "更新记录不完整，已保留原文件和备份。";
            if (input.Length > 4096) throw new InvalidDataException(invalid);
            string[] lines;
            using (var reader = new StreamReader(input, Encoding.ASCII, false, 4096, true))
                lines = reader.ReadToEnd().Split('\n');
            if (lines.Length != Files.Length + 3 || lines[0] != JournalVersion || !ValidId(lines[1]) ||
                lines[lines.Length-1] != TransferTransaction.Digest(lines.Take(lines.Length-1).ToArray()))
                throw new InvalidDataException(invalid);
            var package = new UpdatePackage(root, lines[1]);
            for (int i = 0; i < Files.Length; i++)
            {
                var pair = lines[i+2].Split(' ');
                if (pair.Length != 2 || !(pair[0] == "-" || IsHash(pair[0])) || !IsHash(pair[1]))
                    throw new InvalidDataException(invalid);
                package.before[Files[i]] = pair[0] == "-" ? null : pair[0];
                package.expected[Files[i]] = pair[1];
            }
            if (package.before["UnifiedPeek.exe"] == package.expected["UnifiedPeek.exe"])
                throw new InvalidDataException(invalid);
            return package;
        }

        private string CurrentHash(string name)
        {
            string path = Path.Combine(Root, name);
            CheckPath(path);
            if (Directory.Exists(path)) throw new IOException("程序文件被目录占用：" + name);
            return File.Exists(path) ? Hash(path) : null;
        }

        private void RestoreFile(string name, bool verifyOnly)
        {
            string dest = Path.Combine(Root, name), old = Part(name, true);
            string actual = CurrentHash(name);
            if (actual == before[name]) return;
            if (actual != null && actual != expected[name]) throw new IOException("更新后文件再次改变：" + name);
            if (before[name] != null)
            {
                CheckPath(old);
                if (Hash(old) != before[name]) throw new IOException("备份已改变：" + name);
            }
            if (verifyOnly) return;
            if (before[name] == null) File.Delete(dest);
            else if (actual == null)
            {
                using (var parent = SurfacePenPeek.PinnedPath.DirectoryPath(Path.GetDirectoryName(dest),true))
                {
                    CheckPath(dest);
                    File.Move(old,dest);
                }
            }
            else File.Replace(old, dest, null);
            if (CurrentHash(name) != before[name]) throw new IOException("恢复后校验失败：" + name);
        }

        // The EXE is replaced last and rolled back first. Never try to replace
        // the active image, run a staged binary or change task registrations here.
        internal static string Recover(string root)
        {
            string journal = Path.Combine(root, JournalName);
            if (!File.Exists(journal)) return null;
            if (LoginStartup.IsAdministrator) throw new IOException("请用普通权限从便携目录启动以恢复更新。");
            CheckPath(journal);
            UpdatePackage package;
            bool installed;
            using (var input = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                package = ReadJournal(root, input);
                const string exe = "UnifiedPeek.exe";
                string image = package.CurrentHash(exe);
                installed = image == package.expected[exe];
                if (image == null || (!installed && image != package.before[exe]))
                    throw new IOException("主程序与更新记录不符，未改动文件。");
                if (!installed)
                {
                    foreach (var name in Files)
                        if (name != exe) package.RestoreFile(name, true);
                    foreach (var name in Files)
                        if (name != exe) package.RestoreFile(name, false);
                }
                foreach (var name in Files)
                    if (package.CurrentHash(name) != (installed ? package.expected[name] : package.before[name]))
                        throw new IOException("无法核实更新文件：" + name);
            }
            package.EndJournal();
            if (!File.Exists(journal)) package.Clear();
            return installed ? "上次更新中断，新版文件已核实。请在「启动与权限」核对管理员任务，必要时处理旧版启动项。" :
                "上次更新中断，原版本文件已恢复。";
        }
    }
}
