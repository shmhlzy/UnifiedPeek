using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Size = System.Drawing.Size;

namespace TrackpadForceClick
{
    // Only the EMF bytes and the requested canvas size cross the pipe. The response
    // is a bounded BGRA buffer, so the parent does not invoke an image decoder on it.
    internal static class MetafilePreviewWorker
    {
        internal const string Argument = "--preview-emf-raster";
        private const int TimeoutMs=4000, MaxSide=LocalPreviewCad.MaxPreviewEdge;
        [ThreadStatic] internal static string LastIssue;
        private static readonly SemaphoreSlim Slots=new SemaphoreSlim(2,2);

        private static int Remaining(Stopwatch clock)
        {
            int left=TimeoutMs-(int)clock.ElapsedMilliseconds;
            if(left<=0)throw new TimeoutException();
            return left;
        }

        private static void Stop(Process child)
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }

        private static bool Write(Stream stream,byte[] bytes,Stopwatch clock)
        {
            stream.Write(bytes,0,bytes.Length);
            stream.Flush();
            return true;
        }

        private static bool Read(Stream stream,byte[] bytes,Stopwatch clock)
        {
            int offset=0;
            while (offset<bytes.Length)
            {
                int n=stream.Read(bytes,offset,bytes.Length-offset);
                if (n==0)return false;
                offset+=n;
            }
            return true;
        }

        private static BitmapSource Exchange(Stream request,Stream response,byte[] data,Size limit,
            CancellationToken token,Stopwatch clock)
        {
            int width=Math.Max(1,Math.Min(limit.Width,MaxSide)), height=Math.Max(1,Math.Min(limit.Height,MaxSide));
            var header=new byte[12];
            Buffer.BlockCopy(new[]{width,height,data.Length},0,header,0,12);
            if(!Write(request,header,clock) || !Write(request,data,clock))return null;
            token.ThrowIfCancellationRequested();
            var dimensions=new byte[8];
            if(!Read(response,dimensions,clock))return null;
            int w=BitConverter.ToInt32(dimensions,0),h=BitConverter.ToInt32(dimensions,4);
            if(w<=0 || h<=0 || w>width || h>height)return null;
            var pixels=new byte[checked(w*h*4)];
            if(!Read(response,pixels,clock))return null;
            token.ThrowIfCancellationRequested();
            var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
            result.Freeze();
            return result;
        }

        internal static BitmapSource Render(byte[] data, Size limit, CancellationToken token)
        {
            LastIssue=null;
            if(data.Length>LocalPreviewCad.ImageByteLimit || !Slots.Wait(0,token))return null;
            try
            {
                var clock=Stopwatch.StartNew();
                using(var pin=ElevationGuard.PinWorkerCopy(PortableData.Executable))
                {
                    using(var child=Process.Start(new ProcessStartInfo(PortableData.Executable,Argument) {
                        UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory,CreateNoWindow=true,
                        RedirectStandardInput=true,RedirectStandardOutput=true }))
                    {
                        if(child==null)return null;
                        try
                        {
                            using(var cancel=token.Register(()=>Stop(child)))
                            using(var deadline=new Timer(_=>Stop(child),null,Remaining(clock),Timeout.Infinite))
                                return Exchange(child.StandardInput.BaseStream,child.StandardOutput.BaseStream,data,limit,token,clock);
                        }
                        finally { if(!child.WaitForExit(100)) Stop(child); }
                    }
                }
            }
            catch(OperationCanceledException) { throw; }
            catch(Exception e)
            {
                token.ThrowIfCancellationRequested();
                LastIssue=e.GetType().Name+" "+e.HResult.ToString("X8",CultureInfo.InvariantCulture);
                Debug.WriteLine(e);
                return null;
            }
            finally { Slots.Release(); }
        }

        internal static bool RunIfRequested(string[] args)
        {
            if(args.Length==0 || args[0]!=Argument)return false;
            Environment.ExitCode=2;
            if(LoginStartup.IsAdministrator || args.Length!=1) return true;
            try
            {
                using(var self=Process.GetCurrentProcess())
                using(var job=PreviewJob.Attach(self,512,false))
                using(var deadline=new Timer(delegate { Process.GetCurrentProcess().Kill(); },null,TimeoutMs+500,Timeout.Infinite))
                {
                    RenderRequest(Console.OpenStandardInput(),Console.OpenStandardOutput());
                }
            }
            catch(Exception ex) { Environment.ExitCode=ex.HResult; Debug.WriteLine(ex); }
            return true;
        }

        private static void RenderRequest(Stream input, Stream output)
        {
            var clock=Stopwatch.StartNew();
            var header=new byte[12];
            if(!Read(input,header,clock))return;
            if (header[0]==0xef && header[1]==0xbb && header[2]==0xbf)
            {
                Buffer.BlockCopy(header,3,header,0,9);
                var rest=new byte[3];
                if (!Read(input,rest,clock)) return;
                Buffer.BlockCopy(rest,0,header,9,3);
            }
            int width=BitConverter.ToInt32(header,0),height=BitConverter.ToInt32(header,4);
            int length=BitConverter.ToInt32(header,8);
            if(width<=0 || height<=0 || width>MaxSide || height>MaxSide ||
                length<88 || length>LocalPreviewCad.ImageByteLimit)return;
            var data=new byte[length];
            bool extended;
            if(!Read(input,data,clock) || !VisioTemplatePreview.ValidateEmf(data,out extended) || !extended)return;
            Size original;
            var bitmap=LocalPreviewCad.RenderMetafile(data,new Size(width,height),out original);
            if(bitmap==null)return;
            if(bitmap.Format!=PixelFormats.Bgra32)bitmap=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);
            int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
            if(w<=0 || h<=0 || w>width || h>height)return;
            var pixels=new byte[checked(w*h*4)];
            bitmap.CopyPixels(pixels,w*4,0);
            var dims=new byte[8];
            Buffer.BlockCopy(new[]{w,h},0,dims,0,8);
            if(Write(output,dims,clock) && Write(output,pixels,clock))Environment.ExitCode=0;
        }
    }
}
