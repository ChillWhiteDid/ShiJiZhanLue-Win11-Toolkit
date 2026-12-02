using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TgsEdit.Core;

namespace TgsEdit.App.Services
{
    /// <summary>资源预览元信息（列表/检查器共用）。</summary>
    public sealed class ImageAssetInfo
    {
        public string Kind;        // PAKB / PAK / BMP / 其他
        public int Width;
        public int Height;
        public int Bpp;
        public int Frames;
        public int RawSize;
        public int PackedSize;
        public string FormatText;  // 8bpp / 16bpp / BMP 8bpp …
        public string Error;
    }

    /// <summary>
    /// 从 data1.mfm 成员解码图像预览（只读）：.pa1 走 Pa1File，.pak 解压 RLE→BMP 后交给 WPF 解码，
    /// .bmp 直接解码。UI 不重复实现格式解析。
    /// </summary>
    public static class ImageAssetService
    {
        public static bool IsImage(MfmEntry entry)
        {
            if (entry == null) return false;
            return entry.Extension == ".pa1" || entry.Extension == ".pak" || entry.Extension == ".bmp";
        }

        /// <summary>只读头信息，不解码像素（列表用）。</summary>
        public static ImageAssetInfo Describe(MfmEntry entry, byte[] data)
        {
            var info = new ImageAssetInfo { Kind = KindOf(entry), Bpp = -1, Frames = 1 };
            if (data == null) { info.Error = "成员读取失败"; return info; }
            if (info.Kind == "PAKB")
            {
                string error;
                Pa1File pa1 = Pa1File.Load(data, out error);
                if (pa1 == null) { info.Error = error; return info; }
                info.Width = pa1.Width;
                info.Height = pa1.Height;
                info.Bpp = pa1.Bpp;
                info.Frames = pa1.FrameCount;
                info.FormatText = pa1.Bpp + "bpp";
            }
            else if (info.Kind == "PAK")
            {
                uint flag;
                int w, h, raw, packed;
                string error;
                if (!PakFile.TryPeek(data, out flag, out w, out h, out raw, out packed, out error))
                {
                    info.Error = error;
                    return info;
                }
                info.Width = w;
                info.Height = h;
                info.RawSize = raw;
                info.PackedSize = packed;
                info.FormatText = "BMP · RLE";
            }
            else if (info.Kind == "BMP")
            {
                info.Width = Math.Abs(BitConverter.ToInt32(data, 18));
                info.Height = Math.Abs(BitConverter.ToInt32(data, 22));
                if (data.Length > 28) info.Bpp = BitConverter.ToUInt16(data, 28);
                info.FormatText = "BMP" + (info.Bpp > 0 ? " · " + info.Bpp + "bpp" : string.Empty);
            }
            else
            {
                info.RawSize = data.Length;
            }
            return info;
        }

        public static string KindOf(MfmEntry entry)
        {
            if (entry == null) return "其他";
            if (entry.Extension == ".pa1") return "PAKB";
            if (entry.Extension == ".pak") return "PAK";
            if (entry.Extension == ".bmp") return "BMP";
            return "其他";
        }

        /// <summary>解码一帧为 BitmapSource；失败返回 null 并给 error。</summary>
        public static BitmapSource LoadFrame(MfmEntry entry, byte[] data, int frame, out ImageAssetInfo info, out string error)
        {
            error = null;
            info = Describe(entry, data);
            if (!string.IsNullOrEmpty(info.Error)) { error = info.Error; return null; }

            try
            {
                if (info.Kind == "PAKB")
                {
                    Pa1File pa1 = Pa1File.Load(data, out error);
                    if (pa1 == null) return null;
                    if (frame < 0 || frame >= pa1.FrameCount) frame = 0;
                    Pa1Frame f = pa1.DecodeFrame(frame, 1);
                    if (f == null) { error = "解码帧失败"; return null; }
                    return BitmapFromArgb(f.Argb, f.Width, f.Height);
                }
                if (info.Kind == "PAK")
                {
                    PakFile pak = PakFile.Load(data, out error);
                    if (pak == null) return null;
                    info.Bpp = pak.BmpBitCount;
                    info.FormatText = "BMP · " + (info.Bpp > 0 ? info.Bpp + "bpp" : "RLE");
                    return BitmapFromBytes(pak.BmpBytes);
                }
                if (info.Kind == "BMP")
                {
                    return BitmapFromBytes(data);
                }
                error = "不是可预览的图像";
                return null;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return null;
            }
        }

        public static BitmapSource BitmapFromBytes(byte[] bytes)
        {
            using (var ms = new MemoryStream(bytes))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(ms,
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame frame = decoder.Frames[0];
                frame.Freeze();
                return frame;
            }
        }

        /// <summary>ARGB → BGRA BitmapSource，并裁到不透明像素包围盒（透明文件不裁）。</summary>
        public static BitmapSource BitmapFromArgb(int[] argb, int width, int height, bool crop = true)
        {
            int minX = width, minY = height, maxX = -1, maxY = -1;
            if (crop)
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if ((argb[y * width + x] & unchecked((int)0xFF000000)) == 0) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            if (maxX < minX || maxY < minY)
            {
                minX = 0; minY = 0; maxX = width - 1; maxY = height - 1;
            }
            else if (crop)
            {
                minX = Math.Max(0, minX - 2);
                minY = Math.Max(0, minY - 2);
                maxX = Math.Min(width - 1, maxX + 2);
                maxY = Math.Min(height - 1, maxY + 2);
            }

            int w = maxX - minX + 1;
            int h = maxY - minY + 1;
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int c = argb[(y + minY) * width + (x + minX)];
                    int i = (y * w + x) * 4;
                    pixels[i] = (byte)(c & 0xFF);
                    pixels[i + 1] = (byte)((c >> 8) & 0xFF);
                    pixels[i + 2] = (byte)((c >> 16) & 0xFF);
                    pixels[i + 3] = (byte)((c >> 24) & 0xFF);
                }
            }
            BitmapSource bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            bmp.Freeze();
            return bmp;
        }
    }
}