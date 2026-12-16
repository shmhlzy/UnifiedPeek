using System;
using System.Diagnostics;
using System.IO;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    // Establish continuity with this launch. This is not publisher authentication:
    // it cannot vouch for a portable package already modified before startup.
    internal static class ElevationGuard
    {
        private static string initialHash;
        private const string ImageArgument = "--launch-sha256";

        internal static void RememberImage()
        {
            try { initialHash = UpdatePackage.Hash(typeof(ElevationGuard).Assembly.Location); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // The shell may return a process handle before the helper reaches Main.
        // Carry the caller's launch hash across that gap and recheck it before
        // any protected copy can be created from the portable image.
        internal static bool CheckLaunch(ref string[] args)
        {
            if (args.Length < 2 || args[args.Length - 2] != ImageArgument) return true;
            if (initialHash == null || initialHash != args[args.Length - 1]) return false;
            Array.Resize(ref args, args.Length - 2);
            return true;
        }

        internal static PinnedPath PinCurrent(string executable)
        {
            if (!string.Equals(Path.GetFullPath(executable), typeof(ElevationGuard).Assembly.Location,
                StringComparison.OrdinalIgnoreCase)) throw new IOException("提权程序路径与当前进程不符。");
            return PinImage(executable, initialHash);
        }

        internal static PinnedPath PinWorkerCopy(string worker)
        {
            return PinImage(worker, initialHash);
        }

        internal static PinnedPath PinImage(string executable, string expected)
        {
            var pin = PinnedPath.DirectoryPath(Path.GetDirectoryName(executable), false);
            try
            {
                if (expected == null || UpdatePackage.Hash(pin.PinFile(executable)) != expected)
                    throw new IOException("程序文件已变化或无法核实，已停止授权。请重新解压可信的便携包。");
                return pin;
            }
            catch { pin.Dispose(); throw; }
        }

        internal static PinnedPath PinRuntime(string executable)
        {
            var pin = PinCurrent(executable);
            try
            {
                var files = ElevatedLoginTask.RuntimeFiles(executable);
                for (int i = 1; i < files.Count; i++) pin.PinFile(files[i]);
                ElevatedLoginTask.HashPayload(files, true);
                return pin;
            }
            catch { pin.Dispose(); throw; }
        }

        internal static Process Start(string executable, string arguments, bool hidden)
        {
            using (PinRuntime(executable))
            {
                var process = Process.Start(new ProcessStartInfo(executable, arguments + " " + ImageArgument + " " + initialHash) {
                    WorkingDirectory = Environment.SystemDirectory, UseShellExecute = true, Verb = "runas",
                    WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
                });
                if (process == null) throw new InvalidOperationException("Windows 未启动管理员进程。");
                return process;
            }
        }
    }
}
