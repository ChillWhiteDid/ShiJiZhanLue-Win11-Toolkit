using System;
using System.Collections.Generic;

namespace TgsEdit.Core
{
    /// <summary>
    /// 一次「打开游戏目录」的识别结果。数据来源全部是本地文件系统只读探测。
    /// 数量类字段在对应文件缺失时为 0，并在 <see cref="Problems"/> 里说明。
    /// </summary>
    public sealed class GameDirectoryInfo
    {
        public string RootPath = string.Empty;

        // 游戏程序
        public string TgsExePath;
        public long TgsExeSize;
        public string TgsVersion;
        public bool HasDdrawDll;

        // 游戏数据
        public string UnitRenPath;
        public long UnitRenSize;
        public string MfmPath;
        public long MfmSize;
        public int MfmFileCount;
        public int MfmPa1Count;
        public int MfmPakCount;
        public int MfmBmpCount;
        public bool MfmIntegrityOk;

        // 任务与存档
        public int StandardMisCount;
        public int MissionMisCount;
        public int SaveCount;
        public string StandardDir;
        public string MissionDir;
        public string SaveDir;

        /// <summary>识别过程中发现的问题（缺文件/容器损坏等），中文短句。</summary>
        public List<string> Problems = new List<string>();

        /// <summary>最低可用条件：Tgs.exe 存在。</summary>
        public bool IsValid;

        public int TaskCount { get { return StandardMisCount + MissionMisCount; } }

        /// <summary>可编辑数据类别数（.mis / .Tgs / .ren 三类里存在几类）。</summary>
        public int EditableKindCount
        {
            get
            {
                int n = 0;
                if (TaskCount > 0) n++;
                if (SaveCount > 0) n++;
                if (!string.IsNullOrEmpty(UnitRenPath)) n++;
                return n;
            }
        }
    }
}