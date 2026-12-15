using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;

namespace TrackpadForceClick
{
    internal static partial class ElevatedLoginTask
    {
        private static string TaskSnapshot(string sid, ElevatedTaskKind kind, bool legacy, string expected)
        {
            VerifyCurrentUser(sid, expected != null);
            using (var scheduler = new Scheduler())
            {
                string exe;
                object task = scheduler.GetManagedTask(sid, kind, out exe, legacy);
                if (task == null) return null;
                try
                {
                    string xml = ((dynamic)task).Xml;
                    if (expected != null)
                    {
                        if (xml != expected) throw new IOException("任务已改变，请重新检查。");
                        scheduler.Folder.DeleteTask(TaskName(sid, kind, legacy), 0);
                    }
                    return xml;
                }
                finally { Release(task); }
            }
        }

        internal static CleanupPlan InspectProtected(string sid, bool legacy)
        {
            VerifyCurrentUser(sid, false);
            var result = new CleanupPlan();
            bool knownTasks = true;
            foreach (var kind in new[] { ElevatedTaskKind.Logon, ElevatedTaskKind.Manual })
            {
                string name = TaskName(sid, kind, legacy);
                try
                {
                    string xml = TaskSnapshot(sid, kind, legacy, null);
                    if (xml == null) continue;
                    string source = TaskPackage(xml);
                    result.Add((kind == ElevatedTaskKind.Manual ? "手动管理员授权" : "管理员登录任务") +
                        "  " + name + (source == null ? "" : "\r\n    " + source), xml,
                        delegate { TaskSnapshot(sid, kind, legacy, xml); });
                }
                catch (Exception ex)
                {
                    knownTasks = false;
                    result.Skip(name + " 无法核实，" + ex.Message);
                }
            }
            string root = UserRuntimeRoot(sid, legacy);
            try
            {
                if (!PresentDirectory(root)) return result;
                if (!knownTasks)
                {
                    result.Skip("计划任务尚未核实，保留 " + root);
                    return result;
                }
                VerifyRoot(root);
                string[] entries = Directory.GetFileSystemEntries(root);
                Array.Sort(entries, StringComparer.Ordinal);
                foreach (string dir in entries)
                {
                    try
                    {
                        string id = Path.GetFileName(dir);
                        if (!IsPayloadId(id)) throw new IOException("目录名不符合旧版规则。");
                        var files = ReadCopy(dir, legacy, ValidateDirectory, ValidateProtectedFile);
                        var version = FileVersionInfo.GetVersionInfo(files[0]);
                        if (version.ProductName != (legacy ? "Trackpad ForceClick" : "UnifiedPeek"))
                            throw new IOException("程序名称不匹配。");
                        if (string.Equals(files[0], typeof(ElevatedLoginTask).Assembly.Location, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Skip("当前托盘正在使用 " + version.ProductVersion +
                                " 的副本。请从托盘退出，按住 Shift 双击便携包中的 UnifiedPeek.exe，再移除。");
                            continue;
                        }
                        result.Add("受保护副本  " + version.ProductVersion + "  ·  " + id.Substring(0,12),
                            dir, delegate {
                                VerifyCurrentUser(sid, true);
                                VerifyRoot(root);
                                // A failed removal or a newly registered task must keep its runtime.
                                foreach (var kind in new[] { ElevatedTaskKind.Logon, ElevatedTaskKind.Manual })
                                    if (TaskSnapshot(sid, kind, legacy, null) != null)
                                        throw new IOException("仍有计划任务，已保留副本。");
                                DeleteCopy(dir, legacy, ValidateDirectory, ValidateProtectedFile);
                            });
                    }
                    catch (Exception e) { result.Skip(dir + "  " + e.Message); }
                }
                if (entries.Length == 0 || result.Skipped.Count == 0)
                {
                    result.Add("副本目录（仅在清空后移除）\r\n    " + root, root, delegate {
                        VerifyCurrentUser(sid, true);
                        VerifyRoot(root);
                        if (Directory.GetFileSystemEntries(root).Length != 0) return;
                        Directory.Delete(root, false);
                        string parent = Path.GetDirectoryName(root);
                        if (Directory.GetFileSystemEntries(parent).Length == 0) Directory.Delete(parent, false);
                    });
                }
            }
            catch (Exception e) { result.Skip(root + "  " + e.Message); }
            return result;
        }

        private static void VerifyRoot(string root)
        {
            ValidateProgramFilesAncestors();
            ValidateDirectory(Path.GetDirectoryName(root));
            ValidateDirectory(root);
        }

        private static bool PresentDirectory(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.Directory) == 0)
                    throw new IOException("应为目录。");
                return true;
            }
            catch (DirectoryNotFoundException) { return false; }
            catch (FileNotFoundException) { return false; }
        }

        private static void ValidateProtectedFile(string path)
        {
            RejectReparsePoint(path);
            CheckProtection(File.GetAccessControl(path, AccessControlSections.Access | AccessControlSections.Owner), path);
        }

        // Historical bundles contain the application, optionally the CAD set, then the 7-Zip pair.
        // Only inspect those two nested folders. Never follow links or recursively delete a tree.
        internal static List<string> ReadCopy(string dir, bool legacy, Action<string> checkDir, Action<string> checkFile)
        {
            string id = Path.GetFileName(dir);
            if (!IsPayloadId(id)) throw new IOException("副本目录名称无效。");
            var files = new List<string>();
            var names = new List<string> { legacy ? "TrackpadForceClick.exe" : ExecutableName };
            RejectReparsePoint(dir);
            checkDir(dir);
            if (File.Exists(Path.Combine(dir, CadFiles[0]))) names.AddRange(CadFiles);
            foreach (string name in names) files.Add(Path.Combine(dir, name));
            string tools = Path.Combine(dir, "tools");
            if (PresentDirectory(tools))
            {
                RejectReparsePoint(tools);
                checkDir(tools);
                names.Add("tools");
                CheckContents(tools, new[] { "7-Zip" });
                string zip = Path.Combine(tools, "7-Zip");
                RejectReparsePoint(zip);
                checkDir(zip);
                CheckContents(zip, new[] { "7z.exe", "7z.dll" });
                files.Add(Path.Combine(zip, "7z.exe"));
                files.Add(Path.Combine(zip, "7z.dll"));
            }
            CheckContents(dir, names);
            using (var sha = SHA256.Create())
            {
                var hashes = new StringBuilder();
                foreach (string file in files)
                {
                    RejectReparsePoint(file);
                    checkFile(file);
                    using (var stream = File.OpenRead(file)) hashes.Append(BitConverter.ToString(sha.ComputeHash(stream)));
                }
                string digest = BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(hashes.ToString())))
                    .Replace("-", "").ToLowerInvariant();
                if (digest != id) throw new IOException("文件与副本目录的哈希不一致。");
            }
            return files;
        }

        private static void CheckContents(string dir, IEnumerable<string> names)
        {
            var actual = Directory.GetFileSystemEntries(dir).Select(Path.GetFileName);
            if (!actual.OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(names.OrderBy(n => n, StringComparer.Ordinal)))
                throw new IOException("目录中存在额外文件或缺少组件。");
        }

        internal static void DeleteCopy(string dir, bool legacy, Action<string> checkDir, Action<string> checkFile)
        {
            var files = ReadCopy(dir, legacy, checkDir, checkFile);
            if (string.Equals(files[0], typeof(ElevatedLoginTask).Assembly.Location, StringComparison.OrdinalIgnoreCase))
                throw new IOException("当前托盘正在使用这份副本。请从托盘退出，再从便携包打开并重新移除。");
            // Do not start deleting a set if one of its components is already in use.
            foreach (string file in files)
                using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) { }
            foreach (string file in files) File.Delete(file);
            if (files.Count == 3 || files.Count == CadFiles.Length + 3)
            {
                Directory.Delete(Path.Combine(dir, ZipDirectory), false);
                Directory.Delete(Path.Combine(dir, "tools"), false);
            }
            Directory.Delete(dir, false);
        }
    }
}
