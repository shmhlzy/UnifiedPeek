using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SurfacePenPeek
{
    internal static class SettingsFile
    {
        internal static string[] ReadLines(string path, int maximumBytes)
        {
            using (var input = File.OpenRead(path))
            {
                if (input.Length > maximumBytes) return new string[0];
                var lines = new List<string>();
                using (var reader = new StreamReader(input))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null) lines.Add(line);
                }
                return lines.ToArray();
            }
        }

        internal static void VerifyPath(string path, bool? rejectReparsePoints = null)
        {
            if (!(rejectReparsePoints ?? !PreviewToolPolicy.CanLaunchThirdParty)) return;
            for (string part = Path.GetFullPath(path); !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
            {
                try
                {
                    if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                        throw new UnauthorizedAccessException("管理员实例无法使用重定向的设置文件路径。");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        internal static void WriteLines(string path, IEnumerable<string> lines, bool? rejectReparsePoints = null)
        {
            Write(path, stream => {
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true))
                    foreach (string line in lines) writer.WriteLine(line);
            }, rejectReparsePoints);
        }

        internal static void Delete(string path, bool? rejectReparsePoints = null)
        {
            path = Path.GetFullPath(path);
            VerifyPath(path, rejectReparsePoints);
            if (!File.Exists(path)) return;
            using ((rejectReparsePoints ?? !PreviewToolPolicy.CanLaunchThirdParty) ?
                PinnedPath.DirectoryPath(Path.GetDirectoryName(path), false) : null)
            {
                VerifyPath(path, rejectReparsePoints);
                File.Delete(path);
            }
        }

        internal static void Write(string path, Action<Stream> write, bool? rejectReparsePoints = null)
        {
            path = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(path);
            VerifyPath(path, rejectReparsePoints);
            if (rejectReparsePoints ?? !PreviewToolPolicy.CanLaunchThirdParty)
            {
                PinnedPath.Publish(path, write);
                return;
            }
            Directory.CreateDirectory(directory);

            string pending = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            bool created = false;
            try
            {
                VerifyPath(path, rejectReparsePoints);
                using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    write(stream);
                }

                VerifyPath(path, rejectReparsePoints);
                VerifyPath(pending, rejectReparsePoints);
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
                created = false;
            }
            finally
            {
                if (created)
                {
                    try
                    {
                        VerifyPath(pending, rejectReparsePoints);
                        File.Delete(pending);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}
