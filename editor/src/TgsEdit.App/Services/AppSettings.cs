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
        [DataMember(Order = 4)] public List<RecentEntry> Recent { get; set; }

        public AppSettings()
        {
            LastGameDir = string.Empty;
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

        public static string SettingsFile
        {
            get { return Path.Combine(SettingsDir, "settings.json"); }
        }

        public static AppSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsFile)) return new AppSettings();
                using (var fs = File.OpenRead(SettingsFile))
                {
                    var ser = new DataContractJsonSerializer(typeof(AppSettings));
                    var s = ser.ReadObject(fs) as AppSettings;
                    if (s == null) return new AppSettings();
                    if (s.Recent == null) s.Recent = new List<RecentEntry>();
                    if (s.LastGameDir == null) s.LastGameDir = string.Empty;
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
            }
            catch
            {
                return new AppSettings();
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                using (var fs = File.Create(SettingsFile))
                {
                    var ser = new DataContractJsonSerializer(typeof(AppSettings));
                    ser.WriteObject(fs, this);
                }
            }
            catch
            {
                // 设置写不进去不影响使用（下次仍用默认值）
            }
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