using System.Text;

namespace TgsEdit.Core
{
    /// <summary>
    /// 文本编码：游戏内文本是 GBK(936)，文件读写一律按原始字节，显示层再用这里解码。
    /// 参考：doc\editor\编辑器UI开发说明.md §8.3、各格式规格。
    /// </summary>
    public static class TextCodec
    {
        private static readonly Encoding Gbk = CreateGbk();

        private static Encoding CreateGbk()
        {
            try
            {
                return Encoding.GetEncoding(936, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
            }
            catch
            {
                // 极端情况下系统缺 936 代码页：退化为默认编码，至少不崩溃（会在状态栏提示）
                return Encoding.Default;
            }
        }

        /// <summary>GBK(936) 编码实例（只读用途）。</summary>
        public static Encoding GbkEncoding { get { return Gbk; } }

        /// <summary>按 GBK 解码一段字节。</summary>
        public static string Decode(byte[] buffer, int offset, int count)
        {
            if (buffer == null || count <= 0) return string.Empty;
            if (offset < 0) offset = 0;
            if (offset + count > buffer.Length) count = buffer.Length - offset;
            if (count <= 0) return string.Empty;
            return Gbk.GetString(buffer, offset, count);
        }

        /// <summary>解码到第一个 NUL 为止（不含 NUL）。</summary>
        public static string DecodeZ(byte[] buffer, int offset, int maxCount)
        {
            if (buffer == null || maxCount <= 0 || offset < 0 || offset >= buffer.Length) return string.Empty;
            int end = offset;
            int limit = System.Math.Min(buffer.Length, offset + maxCount);
            while (end < limit && buffer[end] != 0) end++;
            return Decode(buffer, offset, end - offset);
        }

        /// <summary>按 GBK 编码成字节。</summary>
        public static byte[] Encode(string text)
        {
            return string.IsNullOrEmpty(text) ? new byte[0] : Gbk.GetBytes(text);
        }

        /// <summary>字符串的 GBK 字节数（用于文本容量校验）。</summary>
        public static int ByteCount(string text)
        {
            return string.IsNullOrEmpty(text) ? 0 : Gbk.GetByteCount(text);
        }
    }
}