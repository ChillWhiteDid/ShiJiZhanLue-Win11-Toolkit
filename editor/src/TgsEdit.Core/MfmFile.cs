using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TgsEdit.Core
{
    /// <summary>data1.mfm 容器中的一个成员（文件）。</summary>
    public sealed class MfmEntry
    {
        public string Path;
        public long Offset;
        public long Length;
        public string Extension;

        public string Name
        {
            get
            {
                int i = Path.LastIndexOf('/');
                return i < 0 ? Path : Path.Substring(i + 1);
            }
        }

        public string Directory
        {
            get
            {
                int i = Path.LastIndexOf('/');
                return i <= 0 ? string.Empty : Path.Substring(0, i);
            }
        }
    }

    /// <summary>
    /// data1.mfm 容器（只读）：[u32 dataStart][13 字节前导] + 记录树 + 数据区。
    /// 记录 = [u32 type][u32 nameLen 含 NUL][name] + (文件: u32 len | 目录: 子记录... u32 0)。
    /// 偏移不存盘，运行时由 dataStart 逐条累加。依据：doc\reverse\core\世纪战略-分析报告.md §11 附录 A。
    /// </summary>
    public sealed class MfmFile
    {
        public string FilePath;
        public long FileSize;
        public uint DataStart;
        public long DirEnd;
        public long TailEnd;

        public readonly List<MfmEntry> Entries = new List<MfmEntry>();

        private byte[] _raw;

        /// <summary>不变量：sum(len) == filesize − dataStart，且末尾对齐、目录区不越界。</summary>
        public bool IntegrityOk
        {
            get
            {
                if (Entries.Count == 0) return false;
                long sum = 0;
                foreach (MfmEntry e in Entries) sum += e.Length;
                return sum == FileSize - DataStart && TailEnd == FileSize && DirEnd <= DataStart;
            }
        }

        /// <summary>打开并解析；失败返回 null，error 说明原因。</summary>
        public static MfmFile Open(string path, out string error)
        {
            error = null;
            var m = new MfmFile { FilePath = path };
            try
            {
                m._raw = File.ReadAllBytes(path);
                m.FileSize = m._raw.Length;
                if (m._raw.Length < 0x15)
                {
                    error = "文件太小（" + m._raw.Length + " B）";
                    return null;
                }

                m.DataStart = BitConverter.ToUInt32(m._raw, 0);
                if (m.DataStart < 0x18 || m.DataStart > m._raw.Length)
                {
                    error = "dataStart 非法：0x" + m.DataStart.ToString("X");
                    return null;
                }

                string treeError;
                int end = ReadDir(m._raw, 0x11, string.Empty, m.Entries, 0, out treeError);
                if (end < 0)
                {
                    error = treeError;
                    m.Entries.Clear();
                    return null;
                }
                m.DirEnd = end;

                long off = m.DataStart;
                foreach (MfmEntry e in m.Entries)
                {
                    e.Offset = off;
                    off += e.Length;
                }
                m.TailEnd = off;
                if (m.TailEnd != m.FileSize)
                {
                    // 不变量失败仍允许浏览，但调用方应提示
                    error = "末尾未对齐：累计 " + m.TailEnd + " / 文件 " + m.FileSize;
                }
                return m;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return null;
            }
        }

        private static int ReadDir(byte[] b, int p, string prefix, List<MfmEntry> acc, int depth, out string error)
        {
            error = null;
            if (depth > 32) { error = "目录嵌套过深"; return -1; }
            while (true)
            {
                if (p < 0 || p + 4 > b.Length) { error = "记录越界 @0x" + p.ToString("X"); return -1; }
                uint type = BitConverter.ToUInt32(b, p);
                if (type == 0) return p + 4;

                if (p + 8 > b.Length) { error = "记录头越界 @0x" + p.ToString("X"); return -1; }
                uint nameLen = BitConverter.ToUInt32(b, p + 4);
                if (nameLen < 1 || nameLen > 255) { error = "坏记录（nameLen=" + nameLen + "）@0x" + p.ToString("X"); return -1; }
                if (p + 8 + (int)nameLen > b.Length) { error = "名字越界 @0x" + p.ToString("X"); return -1; }

                string name = Encoding.ASCII.GetString(b, p + 8, (int)nameLen - 1);
                int after = p + 8 + (int)nameLen;
                if (after + 4 > b.Length) { error = "长度字段越界 @0x" + after.ToString("X"); return -1; }
                uint v = BitConverter.ToUInt32(b, after);

                bool isDir = false;
                if (v >= 1 && v <= 3 && after + 8 <= b.Length)
                {
                    uint n2 = BitConverter.ToUInt32(b, after + 4);
                    if (n2 >= 1 && n2 <= 255 && after + 8 + (int)n2 <= b.Length)
                    {
                        string probe = Encoding.ASCII.GetString(b, after + 8, (int)n2 - 1);
                        isDir = IsPrintableAscii(probe);
                    }
                }

                if (isDir)
                {
                    int next = ReadDir(b, after, prefix + "/" + name, acc, depth + 1, out error);
                    if (next < 0) return -1;
                    p = next;
                }
                else
                {
                    acc.Add(new MfmEntry
                    {
                        Path = prefix + "/" + name,
                        Length = v,
                        Extension = GetExtension(name)
                    });
                    p = after + 4;
                }
            }
        }

        private static bool IsPrintableAscii(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
            {
                if (c < 0x20 || c > 0x7E) return false;
            }
            return true;
        }

        private static string GetExtension(string name)
        {
            int i = name.LastIndexOf('.');
            return i < 0 ? string.Empty : name.Substring(i).ToLowerInvariant();
        }

        /// <summary>取某个成员的原始字节（用于后续 .pa1/.pak 解码）。</summary>
        public byte[] ReadEntry(MfmEntry entry)
        {
            if (entry == null || _raw == null) return null;
            if (entry.Offset < 0 || entry.Length < 0 || entry.Offset + entry.Length > _raw.Length) return null;
            var data = new byte[entry.Length];
            Array.Copy(_raw, entry.Offset, data, 0, entry.Length);
            return data;
        }
    }
}