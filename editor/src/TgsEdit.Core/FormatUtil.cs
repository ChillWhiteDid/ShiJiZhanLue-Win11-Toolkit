using System;
using System.Globalization;

namespace TgsEdit.Core
{
    /// <summary>显示用格式化（文件大小 / 数字 / 时间）。</summary>
    public static class FormatUtil
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>1,927,512 B / 56.3 KB / 12.4 MB 这类紧凑大小。</summary>
        public static string Size(long bytes)
        {
            if (bytes < 0) return "—";
            if (bytes < 1024) return bytes.ToString(Inv) + " B";
            if (bytes < 1024L * 1024L)
                return (bytes / 1024.0).ToString("0.#", Inv) + " KB";
            if (bytes < 1024L * 1024L * 1024L)
                return (bytes / (1024.0 * 1024.0)).ToString("0.#", Inv) + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.##", Inv) + " GB";
        }

        /// <summary>带千位分隔的整数。</summary>
        public static string Number(long value)
        {
            return value.ToString("N0", Inv);
        }

        /// <summary>HH:mm（今天）或 MM-dd（更早），用于「最近打开」。</summary>
        public static string When(DateTime time)
        {
            DateTime today = DateTime.Today;
            if (time.Date == today) return time.ToString("HH:mm", Inv);
            if (time.Date == today.AddDays(-1)) return "昨天";
            return time.ToString("MM-dd", Inv);
        }

        /// <summary>写盘备份用的时间戳：20261202-133501。</summary>
        public static string Stamp(DateTime time)
        {
            return time.ToString("yyyyMMdd-HHmmss", Inv);
        }

        /// <summary>相对路径显示（去掉公共根）。</summary>
        public static string Relative(string root, string path)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path)) return path;
            string r = root.TrimEnd('\\', '/');
            if (path.StartsWith(r, StringComparison.OrdinalIgnoreCase))
            {
                string rest = path.Substring(r.Length).TrimStart('\\', '/');
                return rest.Length == 0 ? "." : rest;
            }
            return path;
        }
    }
}