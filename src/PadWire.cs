using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace TrackpadForceClick
{
    // The protocol has no strings, file handles, filenames, user-supplied waveforms
    // or variable length fields. A single slow peer cannot block the input pump.
    internal sealed class PadWire : IDisposable
    {
        internal const string Image = "UnifiedPeek.Trackpad.exe", Switch = "--trackpad-input";
        internal const int Configure = 11, Presented = 12, Reset = 13, Test = 14, Resume = 15;
        internal const int Ready = 6, Devices = 7, FeedbackFailed = 8;
        internal const int Words = 16;
        internal const int Button = 1, Bluetooth = 2, Deep = 4, Gap = 8;
        private readonly PipeStream pipe;
        private readonly BlockingCollection<int[]> queue = new BlockingCollection<int[]>(128);
        private readonly CancellationTokenSource stop=new CancellationTokenSource();
        private int stopped;

        internal static string PackageId(string path)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.Unicode.GetBytes(
                    Path.GetFullPath(path).ToUpperInvariant()))).Replace("-", "");
        }

        internal static string Name(string packageId)
        {
            using (var user = WindowsIdentity.GetCurrent())
            using (var self = Process.GetCurrentProcess())
                return "UnifiedPeek.Pad.1." + user.User.Value + "." + self.SessionId + "." + packageId;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("kernel32.dll")]
        private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
        [DllImport("advapi32.dll")]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        internal static Microsoft.Win32.SafeHandles.SafeWaitHandle ClientExit(PipeStream pipe)
        {
            int pid;
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid)) return null;
            // SYNCHRONIZE only. Some policies deny this right on elevated processes.
            return new Microsoft.Win32.SafeHandles.SafeWaitHandle(OpenProcess(0x100000,false,pid),true);
        }

        // The tray verifies the protected image before RunEx. The helper independently
        // checks the pipe owner's user, session, non-elevated token and registered path.
        internal static bool VerifyPeer(PipeStream pipe, bool serverPeer, string expected)
        {
            int pid;
            if (!(serverPeer ? GetNamedPipeServerProcessId(pipe.SafePipeHandle,out pid) :
                GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid))) return false;
            IntPtr process = OpenProcess(0x1000,false,pid);
            if (process==IntPtr.Zero) return false;
            try
            {
                using (var peer = Process.GetProcessById(pid))
                using (var self = Process.GetCurrentProcess())
                    if (peer.SessionId != self.SessionId || self.SessionId <= 0) return false;
                int size=32768;
                var path=new StringBuilder(size);
                if (!QueryFullProcessImageName(process,0,path,ref size)) return false;
                if (!serverPeer) return string.Equals(path.ToString(),expected,StringComparison.OrdinalIgnoreCase);
                if (PackageId(path.ToString())!=expected) return false;
                IntPtr token;
                if (!OpenProcessToken(process,10,out token)) return false;
                try
                {
                    using (var peer=new WindowsIdentity(token))
                    using (var self=WindowsIdentity.GetCurrent())
                        return peer.User.Equals(self.User) && !new WindowsPrincipal(peer).IsInRole(WindowsBuiltInRole.Administrator);
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(process); }
        }

        internal PadWire(PipeStream stream)
        {
            pipe=stream;
            new Thread(WriteLoop) { IsBackground=true, Name="Trackpad output" }.Start();
        }

        internal void Send(int[] data)
        {
            if (stopped!=0) return;
            try { if (data.Length!=Words || !queue.TryAdd(data)) Dispose(); }
            catch (InvalidOperationException) { Dispose(); }
        }

        private void WriteLoop()
        {
            try
            {
                byte[] bytes=new byte[Words*4];
                foreach (var data in queue.GetConsumingEnumerable())
                {
                    Buffer.BlockCopy(data,0,bytes,0,bytes.Length);
                    if (!Haptics.WaitIo(pipe.WriteAsync(bytes,0,bytes.Length,stop.Token),1500)) break;
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
            finally { Dispose(); }
        }

        internal int[] Read(int firstTimeout=0)
        {
            byte[] bytes=new byte[Words*4];
            for (int offset=0; offset<bytes.Length;)
            {
                var read=pipe.ReadAsync(bytes,offset,bytes.Length-offset,stop.Token);
                if ((offset!=0 || firstTimeout>0) && !Haptics.WaitIo(read,offset==0 ? firstTimeout : 1500))
                    throw new IOException("妙控板助手通信超时。");
                int n=read.GetAwaiter().GetResult();
                if (n==0) throw new EndOfStreamException();
                offset+=n;
            }
            var data=new int[Words];
            Buffer.BlockCopy(bytes,0,data,0,bytes.Length);
            return data;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref stopped,1)!=0) return;
            stop.Cancel();
            queue.CompleteAdding();
            pipe.Dispose();
        }
    }
}
