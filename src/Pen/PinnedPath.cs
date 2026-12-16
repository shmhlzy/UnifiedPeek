using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SurfacePenPeek
{
    // Walk from the root, keeping each component open without delete sharing.
    // Inspect the opened object itself, never follow a junction while acquiring it.
    internal sealed class PinnedPath : IDisposable
    {
        private const uint ListDirectory = 1, ReadAttributes = 0x80, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        private const int FileAttributeTagInfo = 9, FileRenameInfo = 3, FileDispositionInfo = 4;
        private readonly Stack<IDisposable> handles = new Stack<IDisposable>();
        private readonly HashSet<string> directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share,
            IntPtr security, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out long info, int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] info, int size);

        private static IOException Error(string path)
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            return new IOException(path + " " + error.Message, error);
        }

        internal static PinnedPath DirectoryPath(string path, bool create)
        {
            var result = new PinnedPath();
            try
            {
                result.PinDirectory(path, create);
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        private void PinDirectory(string path, bool create)
        {
            var parts = new Stack<string>();
            for (var part = new DirectoryInfo(path); part != null && !directories.Contains(part.FullName); part = part.Parent)
                parts.Push(part.FullName);
            foreach (string part in parts)
            {
                if (create && !Directory.Exists(part)) Directory.CreateDirectory(part);
                // Attribute-only handles do not participate in Windows share checks.
                Open(part, ListDirectory | ReadAttributes, FileAttributes.Directory);
                directories.Add(part);
            }
        }

        private SafeFileHandle Open(string path, uint access, FileAttributes expected)
        {
            // Publishing a child entry needs write sharing on its parent directory.
            var share = expected == FileAttributes.Directory ? FileShare.ReadWrite : FileShare.Read;
            var handle = CreateFile(path, access, share, IntPtr.Zero, FileMode.Open,
                BackupSemantics | OpenReparsePoint, IntPtr.Zero);
            handles.Push(handle);
            long info;
            if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, FileAttributeTagInfo, out info, 8))
                throw Error(path);
            if (((FileAttributes)info & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != expected)
                throw new UnauthorizedAccessException("无法使用重定向路径：" + path);
            return handle;
        }

        internal Stream PinFile(string file)
        {
            PinDirectory(Path.GetDirectoryName(file), false);
            var input = new FileStream(Open(file, 0x80000000, 0), FileAccess.Read);
            handles.Push(input);
            return input;
        }

        internal static void Publish(string path, Action<Stream> write)
        {
            string directory = Path.GetDirectoryName(path);
            using (DirectoryPath(directory, true))
            {
                string pending = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                using (var file = new FileStream(pending, FileMode.CreateNew,
                    System.Security.AccessControl.FileSystemRights.Write | System.Security.AccessControl.FileSystemRights.Delete,
                    FileShare.None, 4096, FileOptions.None))
                {
                    bool published = false;
                    try
                    {
                        write(file);
                        file.Flush();
                        SettingsFile.VerifyPath(path, true);
                        // FILE_RENAME_INFO has an aligned HANDLE after its flag, then a byte count and WCHARs.
                        byte[] name = Encoding.Unicode.GetBytes(path);
                        int lengthOffset = 2 * IntPtr.Size;
                        byte[] info = new byte[lengthOffset + 4 + name.Length + 2];
                        info[0] = 1;
                        BitConverter.GetBytes(name.Length).CopyTo(info, lengthOffset);
                        name.CopyTo(info, lengthOffset + 4);
                        if (!SetFileInformationByHandle(file.SafeFileHandle, FileRenameInfo, info, info.Length))
                            throw Error(path);
                        published = true;
                    }
                    finally
                    {
                        if (!published)
                            SetFileInformationByHandle(file.SafeFileHandle, FileDispositionInfo, BitConverter.GetBytes(1), 4);
                    }
                }
            }
        }

        public void Dispose()
        {
            while (handles.Count != 0) handles.Pop().Dispose();
        }
    }
}
