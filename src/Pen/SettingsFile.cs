using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SurfacePenPeek
{
    internal static class SettingsFile
    {
        // Read at most the configured size from one open handle. A path check alone
        // cannot keep a parent directory stable between verification and opening.
        internal static MemoryStream ReadBounded(string path, int maximumBytes, bool alwaysPin = false)
        {
            if (maximumBytes <= 0) throw new ArgumentOutOfRangeException("maximumBytes");
            path = Path.GetFullPath(path);
            bool pin = alwaysPin || !PreviewToolPolicy.CanLaunchThirdParty;
            if (pin) VerifyPath(path, true);
            using (var pins = pin ? new PinnedPath() : null)
            using (var input = pin ? pins.PinFile(path) : File.OpenRead(path))
            {
                if (input.Length > maximumBytes) return null;
                byte[] data = new byte[(int)input.Length];
                int at = 0;
                while (at < data.Length)
                {
                    int read = input.Read(data, at, data.Length-at);
                    if (read == 0) throw new EndOfStreamException("设置文件已变化。");
                    at += read;
                }
                if (input.ReadByte() != -1) throw new IOException("设置文件已变化，请重新读取。");
                return new MemoryStream(data, false);
            }
        }

        internal static string[] ReadLines(string path, int maximumBytes, bool alwaysPin = false)
        {
            using (var input = ReadBounded(path,maximumBytes,alwaysPin))
            {
                if (input == null) return new string[0];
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
