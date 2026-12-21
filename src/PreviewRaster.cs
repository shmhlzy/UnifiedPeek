using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace TrackpadForceClick
{
    internal static class PreviewRaster
    {
        internal const long DocumentBytes=64L*1024*1024;
        internal static BitmapSource Read(byte[] data, int start, int length, int maxSide,ref long available)
        {
            if (data == null || start < 0 || length < 12 || length > 4 * 1024 * 1024 ||
                start > data.Length - length || !RasterSignature(data, start)) return null;
            try
            {
                using (var input = new MemoryStream(data, start, length, false))
                    return Decode(input,maxSide,12000000,ref available);
            }
            catch (IOException) { return null; }
            catch (FormatException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (ArgumentException) { return null; }
            catch (COMException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        internal static System.Drawing.Size Fit(int width,int height,int bits,int maxSide,long pixels,long available)
        {
            if (width<1 || height<1 || maxSide<1 || bits<1 || bits>128 || (long)width*height>pixels)
                return System.Drawing.Size.Empty;
            double scale=Math.Min(1,(double)maxSide/Math.Max(width,height));
            int w=Math.Max(1,(int)Math.Round(width*scale)), h=Math.Max(1,(int)Math.Round(height*scale));
            if ((long)w*h*Math.Max(4,(bits+7)/8)>available) return System.Drawing.Size.Empty;
            return new System.Drawing.Size(w,h);
        }

        // Some codecs allocate the full original even if a smaller target was requested.
        internal static bool WithinSourceBudget(int width,int height,int bits,bool jpeg)
        {
            if (width<=0 || height<=0 || bits<1 || bits>128) return false;
            long limit=jpeg ? 384L*1024*1024 : 128L*1024*1024;
            return (long)width*height<=limit/Math.Max(4,(bits+7)/8);
        }

        internal static BitmapSource Decode(Stream input,int maxSide,long pixels,ref long available)
        {
            if (available<4 || !Embedded(input)) return null;
            input.Position=0;
            var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            if (decoder.Frames.Count==0) return null;
            var frame=decoder.Frames[0];
            int width=frame.PixelWidth, height=frame.PixelHeight, bits=frame.Format.BitsPerPixel;
            if (!WithinSourceBudget(width,height,bits,decoder is JpegBitmapDecoder)) return null;
            var size=Fit(width,height,bits,maxSide,pixels,available);
            if (size.IsEmpty) return null;
            input.Position=0;
            var image=new BitmapImage();
            image.BeginInit();
            image.StreamSource=input;
            image.CacheOption=BitmapCacheOption.OnLoad;
            if (width!=size.Width || height!=size.Height)
            {
                image.DecodePixelWidth=size.Width;
                image.DecodePixelHeight=size.Height;
            }
            image.EndInit();
            bits=image.Format.BitsPerPixel;
            if (bits<1 || bits>128 || image.PixelWidth>maxSide || image.PixelHeight>maxSide) return null;
            long bytes=(long)image.PixelWidth*image.PixelHeight*Math.Max(4,(bits+7)/8);
            if (bytes>available) return null;
            image.Freeze();
            available-=bytes;
            return image;
        }

        // Only recognized embedded image containers may reach WIC.
        internal static bool Embedded(Stream input)
        {
            if (!input.CanSeek || input.Length < 12) return false;
            long position = input.Position;
            try
            {
                input.Position = 0;
                var header = new byte[(int)Math.Min(input.Length, 44)];
                for (int i = 0; i < header.Length;)
                {
                    int read = input.Read(header, i, header.Length-i);
                    if (read == 0) return false;
                    i += read;
                }
                return RasterSignature(header,0);
            }
            finally { input.Position = position; }
        }

        private static bool RasterSignature(byte[] data, int i)
        {
            return (data[i] == 0x89 && data[i + 1] == 'P' && data[i + 2] == 'N' && data[i + 3] == 'G' &&
                    data[i+4]==13 && data[i+5]==10 && data[i+6]==26 && data[i+7]==10) ||
                (data[i]=='B' && data[i+1]=='M') ||
                (data[i]=='I' && data[i+1]=='I' && data[i+2]==0xbc && data[i+3]==1) ||
                (data[i]=='I' && data[i+1]=='I' && data[i+2]==42 && data[i+3]==0) ||
                (data[i]=='M' && data[i+1]=='M' && data[i+2]==0 && data[i+3]==42) ||
                (data[i]==0 && data[i+1]==0 && data[i+2]==1 && data[i+3]==0 && (data[i+4]!=0 || data[i+5]!=0)) ||
                (data[i] == 0xff && data[i + 1] == 0xd8 && data[i + 2] == 0xff) ||
                (data[i] == 'G' && data[i + 1] == 'I' && data[i + 2] == 'F' && data[i + 3] == '8' && (data[i+4]=='7' || data[i+4]=='9') && data[i+5]=='a') ||
                (data[i] == 'R' && data[i + 1] == 'I' && data[i + 2] == 'F' && data[i + 3] == 'F' &&
                    data[i + 8] == 'W' && data[i + 9] == 'E' && data[i + 10] == 'B' && data[i + 11] == 'P');
        }
    }
}
