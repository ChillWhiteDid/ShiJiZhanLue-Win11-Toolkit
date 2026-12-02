using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace TgsEdit.App.Services
{
    /// <summary>「最近打开」的一条记录。</summary>
    [DataContract]
    public sealed class RecentEntry
    {
        [DataMember(Order = 1)] public string Path { get; set; }
        [DataMember(Order = 2)] public string Kind { get; set; }      // mis / tgs / ren / mfm
        [DataMember(Order = 3)] public string Title { get; set; }
        [DataMember(Order = 4)] public string Subtitle { get; set; }
        [DataMember(Order = 5)] public DateTime OpenedAt { get; set; }
    }

    /// <summary>
    /// 用户设置。保存位置按设计稿 §6.11：%APPDATA%\TgsEdit\settings.json。
    /// 用 .NET Framework 自带 DataContractJsonSerializer，不引入第三方包。
    /// </summary>
    [DataContract]
    public sealed class AppSettings
    {
        [DataMember(Order = 1)] public string LastGameDir { get; set; }
        [DataMember(Order = 2)] public bool ShowUnknownFields { get; set; }
        [DataMember(Order = 3)] public bool CheckGameProcess { get; set; }
        [DataMember(Order = 6)] public bool CheckOnStart { get; set; }
        [DataMember(Order = 7)] public int SchemaVersion { get; set; }
        [DataMember(Order = 8)] public string LastBrowseDir { get; set; }
        [DataMember(Order = 4)] public List<RecentEntry> Recent { get; set; }

        public AppSettings()
        {
            LastGameDir = string.Empty;
            LastBrowseDir = string.Empty;
            ShowUnknownFields = true;
            CheckGameProcess = true;
            CheckOnStart = true;
            SchemaVersion = 1;
            Recent = new List<RecentEntry>();
        }

        public static string SettingsDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TgsEdit"); }
        }

        /// <summary>首选设置路径（%APPDATA%\TgsEdit\settings.json）。</summary>
        public static string SettingsFile
        {
            get { return Path.Combine(SettingsDir, "settings.json"); }
        }

        /// <summary>当前实际读/写成功的设置文件（可能回退到 LocalAppData 或 exe 同目录）。</summary>
        public static string CurrentFile { get; private set; }
        public static string LastSavePath { get; private set; }
        public static string LastSaveError { get; private set; }

        /// <summary>
        /// 候选设置文件：优先用户漫游配置；受限令牌/绿色版场景回退到 LocalAppData，
        /// 再回退到 exe 同目录（可移动目录下也能记住上次打开的路径）。
        /// </summary>
        private static IEnumerable<string> CandidateFiles()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
                yield return Path.Combine(appData, "TgsEdit", "settings.json");
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
                yield return Path.Combine(local, "TgsEdit", "settings.json");
            yield return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
        }

        public static AppSettings Load()
        {
            foreach (string file in CandidateFiles())
            {
                if (!File.Exists(file)) continue;
                try
                {
                    using (var fs = File.OpenRead(file))
                    {
                        var ser = new DataContractJsonSerializer(typeof(AppSettings));
                        var s = ser.ReadObject(fs) as AppSettings;
                        if (s == null) continue;
                        CurrentFile = file;
                        return Normalize(s);
                    }
                }
                catch (Exception)
                {
                    // 坏文件：尝试下一个候选位置
                }
            }
            return new AppSettings();
        }

        private static AppSettings Normalize(AppSettings s)
        {
            if (s.Recent == null) s.Recent = new List<RecentEntry>();
            if (s.LastGameDir == null) s.LastGameDir = string.Empty;
            if (s.LastBrowseDir == null) s.LastBrowseDir = string.Empty;
            // 旧版 settings.json 没有 SchemaVersion：DataContract 不会执行构造函数，布尔字段是 false，
            // 这里按当前默认值迁移一次，避免设置页把「已开启」显示成「已关闭」。
            if (s.SchemaVersion < 1)
            {
                s.ShowUnknownFields = true;
                s.CheckGameProcess = true;
                s.CheckOnStart = true;
                s.SchemaVersion = 1;
            }
            return s;
        }

        public void Save()
        {
            LastSaveError = null;
            LastSavePath = null;
            foreach (string file in CandidateFiles())
            {
                try
                {
                    string dir = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    using (var fs = File.Create(file))
                    {
                        var ser = new DataContractJsonSerializer(typeof(AppSettings));
                        ser.WriteObject(fs, this);
                    }
                    CurrentFile = file;
                    LastSavePath = file;
                    return;
                }
                catch (Exception ex)
                {
                    LastSaveError = ex.GetType().Name + "：" + ex.Message;
                }
            }
            // 全部候选都写不进去：只在临时目录留一条诊断，不影响程序继续使用。
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "TgsEdit-settings-save.log"),
                    DateTime.Now.ToString("s") + " FAIL 所有候选路径" + "\r\n" + (LastSaveError ?? "-") + "\r\n",
                    new System.Text.UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        /// <summary>把一次打开记录推到最前（同一路径去重，最多 8 条）。</summary>
        public void AddRecent(string path, string kind, string title, string subtitle)
        {
            if (string.IsNullOrEmpty(path)) return;
            for (int i = Recent.Count - 1; i >= 0; i--)
            {
                if (string.Equals(Recent[i].Path, path, StringComparison.OrdinalIgnoreCase))
                    Recent.RemoveAt(i);
            }
            Recent.Insert(0, new RecentEntry
            {
                Path = path,
                Kind = kind ?? string.Empty,
                Title = title ?? System.IO.Path.GetFileName(path),
                Subtitle = subtitle ?? string.Empty,
                OpenedAt = DateTime.Now
            });
            while (Recent.Count > 8) Recent.RemoveAt(Recent.Count - 1);
        }
    }
}