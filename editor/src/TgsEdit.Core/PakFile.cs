using System;

namespace TgsEdit.Core
{
    /// <summary>
    /// `.pak` = 24 B 头 + RLE 压缩的 BMP（依据分析报告 §3.1/§3.2，已做 1 字节级回写验证）。
    /// 头：+0 flag(1..0x100)、+4 u32、+8 宽、+0xC 高、+0x10 rawSize、+0x14 packedSize，+0x18 RLE 流。
    /// RLE：b&amp;0x80 → n=b&amp;0x7F 个 v（下一字节）；否则输出字面量 b；0x80 是空操作。
    /// </summary>
    public sealed class PakFile
    {
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int RawSize { get; private set; }
        public int PackedSize { get; private set; }
        public uint Flag { get; private set; }
        public byte[] BmpBytes { get; private set; }

        /// <summary>解压后的 BMP 位深（读 BITMAPINFOHEADER 的 biBitCount）；未知返回 -1。</summary>
        public int BmpBitCount
        {
            get
            {
                if (BmpBytes == null || BmpBytes.Length < 54) return -1;
                if (BmpBytes[0] != (byte)'B' || BmpBytes[1] != (byte)'M') return -1;
                return BitConverter.ToUInt16(BmpBytes, 28);
            }
        }

        public static PakFile Load(byte[] data, out string error)
        {
            error = null;
            int w, h, rawSize, packedSize;
            uint flag;
            if (!TryPeek(data, out flag, out w, out h, out rawSize, out packedSize, out error)) return null;
            if (0x18L + packedSize > data.Length) { error = "压缩流越界"; return null; }
            if (0x18L + packedSize > data.Length) { error = "压缩流越界"; return null; }

            var raw = new byte[rawSize];
            int outPos = 0;
            int p = 0x18;
            int end = 0x18 + packedSize;
            while (outPos < rawSize && p < end)
            {
                byte b = data[p++];
                if ((b & 0x80) != 0)
                {
                    int n = b & 0x7F;
                    if (n == 0) continue;
                    if (p >= end) { error = "RLE 流提前结束"; return null; }
                    byte v = data[p++];
                    for (int i = 0; i < n && outPos < rawSize; i++) raw[outPos++] = v;
                }
                else
                {
                    raw[outPos++] = b;
                }
            }
            if (outPos != rawSize) { error = "解压长度 " + outPos + " ≠ rawSize " + rawSize; return null; }
            if (raw.Length < 2 || raw[0] != (byte)'B' || raw[1] != (byte)'M') { error = "解压结果不是 BMP"; return null; }

            return new PakFile
            {
                Flag = flag,
                Width = w,
                Height = h,
                RawSize = rawSize,
                PackedSize = packedSize,
                BmpBytes = raw
            };
        }

        /// <summary>只读 24 B 头（不解压），用于资源列表。</summary>
        public static bool TryPeek(byte[] data, out uint flag, out int width, out int height,
            out int rawSize, out int packedSize, out string error)
        {
            flag = 0;
            width = height = rawSize = packedSize = 0;
            error = null;
            if (data == null || data.Length < 0x18) { error = "文件小于 24 B 头"; return false; }
            flag = BitConverter.ToUInt32(data, 0);
            if (flag < 1 || flag > 0x100) { error = "flag 非法：" + flag; return false; }
            width = BitConverter.ToInt32(data, 8);
            height = BitConverter.ToInt32(data, 12);
            rawSize = BitConverter.ToInt32(data, 16);
            packedSize = BitConverter.ToInt32(data, 20);
            if (width <= 0 || height <= 0 || rawSize <= 0 || packedSize < 0)
            {
                error = "头部尺寸/长度非法";
                return false;
            }
            return true;
        }
    }
}