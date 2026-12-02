using System;
using System.Collections.Generic;

namespace TgsEdit.Core
{
    public sealed class Pa1Frame
    {
        public int Width;
        public int Height;
        /// <summary>0xAARRGGBB；A=0 表示该像素透明（行 RLE 的 skip）。</summary>
        public int[] Argb;
    }

    /// <summary>
    /// `PAKB`（.pa1）纹理解码（唯一权威实现）。依据：doc\editor\PAKB-pa1格式.md v0.2。
    /// 16bpp：行表 0x24，像素分 565/555 两半；8bpp：调色板 0x24/0x224，行表 0x424，像素单份。
    /// 行 RLE：u16 skip、u16 count，然后 count 个像素（16bpp u16 / 8bpp u8 调色板索引）。
    /// </summary>
    public sealed class Pa1File
    {
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int FrameCount { get; private set; }
        public int Bpp { get; private set; }
        public uint VariantB { get; private set; }
        public byte[] Data { get; private set; }

        private Pa1File() { }

        public static Pa1File Load(byte[] data, out string error)
        {
            error = null;
            if (data == null || data.Length < 0x24) { error = "文件小于 0x24"; return null; }
            if (data[0] != (byte)'P' || data[1] != (byte)'A' || data[2] != (byte)'K' || data[3] != (byte)'B')
            {
                error = "不是 PAKB 文件";
                return null;
            }
            uint version = BitConverter.ToUInt32(data, 4);
            if (version != 1) { error = "PAKB 版本不是 1：" + version; return null; }

            var f = new Pa1File
            {
                Data = data,
                VariantB = BitConverter.ToUInt32(data, 8),
                Width = (int)BitConverter.ToUInt32(data, 0x10),
                Height = (int)BitConverter.ToUInt32(data, 0x14),
                FrameCount = (int)BitConverter.ToUInt32(data, 0x18),
                Bpp = (int)BitConverter.ToUInt32(data, 0x1C)
            };
            if (f.Width <= 0 || f.Height <= 0 || f.FrameCount <= 0) { error = "PAKB 尺寸/帧数非法"; return null; }
            if (f.Bpp != 8 && f.Bpp != 16) { error = "不支持的 bpp：" + f.Bpp; return null; }

            long need = f.Bpp == 8
                ? 0x424L + (long)f.FrameCount * f.Height * 4 + 1
                : 0x24L + (long)f.FrameCount * f.Height * 4 + 1;
            if (need > data.Length) { error = "PAKB 数据长度不足"; return null; }
            return f;
        }

        /// <summary>解码一帧；mode=0 用第一套（16bpp 565 / 8bpp 调色板 #0），mode=1 用第二套（555 / 调色板 #1）。</summary>
        public Pa1Frame DecodeFrame(int frame, int mode)
        {
            if (frame < 0 || frame >= FrameCount) return null;
            return Bpp == 8 ? Decode8(frame, mode) : Decode16(frame, mode);
        }

        private Pa1Frame Decode16(int frame, int mode)
        {
            int table = 0x24;
            int pixelBase = 0x24 + FrameCount * Height * 4;
            int halfLen = (Data.Length - pixelBase) / 2;
            int baseOffset = pixelBase + (mode == 0 ? 0 : halfLen);
            int stride = Width;
            var argb = new int[stride * Height];

            for (int y = 0; y < Height; y++)
            {
                int rowOff = (int)BitConverter.ToUInt32(Data, table + (frame * Height + y) * 4);
                int pos = baseOffset + rowOff;
                if (pos < 0 || pos > Data.Length) continue;
                int x = 0;
                while (x < Width && pos + 4 <= Data.Length)
                {
                    int skip = BitConverter.ToUInt16(Data, pos);
                    int count = BitConverter.ToUInt16(Data, pos + 2);
                    pos += 4;
                    x += skip;
                    for (int i = 0; i < count && x < Width; i++, x++)
                    {
                        if (pos + 2 > Data.Length) break;
                        ushort c = BitConverter.ToUInt16(Data, pos);
                        pos += 2;
                        int r, g, b;
                        if (mode == 0)
                        {
                            r = ((c >> 11) & 0x1F) * 255 / 31;
                            g = ((c >> 5) & 0x3F) * 255 / 63;
                            b = (c & 0x1F) * 255 / 31;
                        }
                        else
                        {
                            r = ((c >> 10) & 0x1F) * 255 / 31;
                            g = ((c >> 5) & 0x1F) * 255 / 31;
                            b = (c & 0x1F) * 255 / 31;
                        }
                        // REA FUN_00422094：解码时目标行指针从 (h-1)*stride 开始、每行减 stride，
// 即文件里的行 0 画到底部。这里统一做垂直翻转，否则 _PIC 单位立绘/地形会上下颠倒。
                        argb[(Height - 1 - y) * stride + x] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
                    }
                    if (count == 0 && skip == 0) break;
                }
            }
            return new Pa1Frame { Width = Width, Height = Height, Argb = argb };
        }

        private Pa1Frame Decode8(int frame, int mode)
        {
            int palette = mode == 0 ? 0x24 : 0x224;
            int table = 0x424;
            int pixelBase = 0x424 + FrameCount * Height * 4;
            int stride = Width;

            var colors = new int[256];
            for (int i = 0; i < 256; i++)
            {
                ushort c = BitConverter.ToUInt16(Data, palette + i * 2);
                int r = ((c >> 10) & 0x1F) * 255 / 31;
                int g = ((c >> 5) & 0x1F) * 255 / 31;
                int b = (c & 0x1F) * 255 / 31;
                colors[i] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }

            var argb = new int[stride * Height];
            for (int y = 0; y < Height; y++)
            {
                int rowOff = (int)BitConverter.ToUInt32(Data, table + (frame * Height + y) * 4);
                int pos = pixelBase + rowOff;
                if (pos < 0 || pos >= Data.Length) continue;
                int x = 0;
                while (x < Width && pos + 4 <= Data.Length)
                {
                    int skip = BitConverter.ToUInt16(Data, pos);
                    int count = BitConverter.ToUInt16(Data, pos + 2);
                    pos += 4;
                    x += skip;
                    for (int i = 0; i < count && x < Width; i++, x++)
                    {
                        if (pos >= Data.Length) break;
                        argb[(Height - 1 - y) * stride + x] = colors[Data[pos]];
                        pos++;
                    }
                    if (count == 0 && skip == 0) break;
                }
            }
            return new Pa1Frame { Width = Width, Height = Height, Argb = argb };
        }
    }
}