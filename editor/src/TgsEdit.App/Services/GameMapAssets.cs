using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using TgsEdit.Core;

namespace TgsEdit.App.Services
{
    /// <summary>
    /// 「游戏实际渲染」视图的资源提供器：把 .mis 单元格 5 字节按 REA 定案的渲染规则
    /// 映射到 data1.mfm 里的真实 PAKB 地形/地物贴图，并按单位记录的 组/类型/等级/变体
    /// 从 TgsUnit.ren 槽路径取真实单位立绘。投影按 REA：x*62 + 31*(y&amp;1)、y*53。
    /// 说明：单位动作/朝向→帧号的 MAN.LIB 映射尚未解析，单位帧使用资源包第 0 帧（按方向近似）。
    /// </summary>
    public sealed class GameMapAssets
    {
        private static readonly string[] BasePaks = { "Terrain_Full", "Terrain_Earth", "Terrain_Desert", "Terrain_Snow", "Terrain_Sea" };
        private static readonly string[] CoverPaks =
        {
            null, null, null, null, null,
            "Terrain_Hill", "Terrain_Tree", "Terrain_River", "Terrain_Road", "Terrain_Rail", "Terrain_Bridge", "Terrain_City"
        };

        private readonly MfmFile _mfm;
        private readonly RenFile _ren;
        private readonly Dictionary<string, MfmEntry> _entries = new Dictionary<string, MfmEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Pa1File> _pa1 = new Dictionary<string, Pa1File>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, BitmapSource> _tiles = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, BitmapSource> _units = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        public int LoadedTileCount { get; private set; }

        private GameMapAssets(MfmFile mfm, RenFile ren)
        {
            _mfm = mfm;
            _ren = ren;
        }

        public static GameMapAssets Create(GameDirectoryInfo game, MisFile mis, out string error)
        {
            error = null;
            if (game == null) { error = "未打开游戏目录"; return null; }
            MfmFile mfm = MfmFile.Open(game.MfmPath, out error);
            if (mfm == null) { error = "data1.mfm：" + error; return null; }
            RenFile ren = RenFile.Load(game.UnitRenPath, out error);
            if (ren == null) { error = "TgsUnit.ren：" + error; return null; }

            var assets = new GameMapAssets(mfm, ren);
            foreach (MfmEntry e in mfm.Entries)
            {
                if (!e.Path.EndsWith(".pa1", StringComparison.OrdinalIgnoreCase)) continue;
                assets._entries[e.Name] = e;
            }
            return assets;
        }

        // ================= 地形层 =================

        public BitmapSource BaseTile(byte b0, byte b1, byte b2)
        {
            string pak;
            int frame;
            if (b1 == 0 || b2 == 0)
            {
                pak = BasePaks[0];
                frame = b1 == 0 ? b0 % 4 : b1 * 4 + b0 % 4;
            }
            else if (b1 <= 3)
            {
                pak = BasePaks[b1];
                frame = b2;
            }
            else if (b1 == 4)
            {
                int variant = b0 % 4;
                pak = variant == 0 ? "Terrain_Sea" : "Terrain_Sea_" + variant.ToString(CultureInfo.InvariantCulture);
                frame = b2;
            }
            else
            {
                pak = BasePaks[0];
                frame = 0;
            }
            return Tile(pak, frame);
        }

        public BitmapSource CoverTile(byte b3, byte b4)
        {
            if (b3 < 5 || b3 >= CoverPaks.Length || CoverPaks[b3] == null) return null;
            return Tile(CoverPaks[b3], b4);
        }

        private BitmapSource Tile(string pakName, int frame)
        {
            string key = pakName + "#" + frame;
            BitmapSource cached;
            if (_tiles.TryGetValue(key, out cached)) return cached;

            Pa1File pa1 = Pa1(pakName);
            if (pa1 == null) return null;
            if (frame < 0) frame = 0;
            if (frame >= pa1.FrameCount) frame = pa1.FrameCount - 1;
            Pa1Frame f = pa1.DecodeFrame(frame, 1);
            if (f == null) return null;
            BitmapSource bmp = ImageAssetService.BitmapFromArgb(f.Argb, f.Width, f.Height);
            _tiles[key] = bmp;
            LoadedTileCount++;
            return bmp;
        }

        private Pa1File Pa1(string pakName)
        {
            Pa1File pa1;
            if (_pa1.TryGetValue(pakName, out pa1)) return pa1;
            MfmEntry entry;
            if (!_entries.TryGetValue(pakName + ".pa1", out entry)) return null;
            string error;
            pa1 = Pa1File.Load(_mfm.ReadEntry(entry), out error);
            _pa1[pakName] = pa1;
            return pa1;
        }

        // ================= 单位 =================

        /// <summary>按 .mis 单位记录的 组/类型/等级(1基)/变体 找 .ren 槽的动画包立绘。</summary>
        public BitmapSource UnitSprite(int group, int type, int level1, int variant)
        {
            if (_ren == null) return null;
            RenUnitInfo unit = null;
            foreach (RenUnitInfo u in _ren.Units)
            {
                if (u.GroupIndex == group && u.UnitIndexInGroup == type) { unit = u; break; }
            }
            if (unit == null) return null;

            int level = Math.Max(1, Math.Min(10, level1));
            int slotVariant = Math.Max(0, Math.Min(7, variant));
            if (!_ren.IsSlotFilled(unit.Index, level, slotVariant))
            {
                bool found = false;
                for (int v = 0; v < 5 && !found; v++)
                {
                    if (_ren.IsSlotFilled(unit.Index, level, v)) { slotVariant = v; found = true; }
                }
                for (int lv = 1; lv <= 10 && !found; lv++)
                {
                    for (int v = 0; v < 5 && !found; v++)
                    {
                        if (_ren.IsSlotFilled(unit.Index, lv, v)) { level = lv; slotVariant = v; found = true; }
                    }
                }
                if (!found) return null;
            }

            string key = unit.Index + "|" + level + "|" + slotVariant;
            BitmapSource cached;
            if (_units.TryGetValue(key, out cached)) return cached;

            string anim = _ren.GetSlotAnimPath(unit.Index, level, slotVariant);
            if (string.IsNullOrEmpty(anim)) anim = _ren.GetSlotPicPath(unit.Index, level, slotVariant);
            string name = Basename(anim);
            if (string.IsNullOrEmpty(name)) return null;
            string pakName = name.EndsWith(".pak", StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - 4)
                : Path.GetFileNameWithoutExtension(name);
            Pa1File pa1 = Pa1(pakName);
            if (pa1 == null) return null;
            Pa1Frame frame = pa1.DecodeFrame(0, 1);
            if (frame == null) return null;
            BitmapSource bmp = ImageAssetService.BitmapFromArgb(frame.Argb, frame.Width, frame.Height);
            _units[key] = bmp;
            return bmp;
        }

        private static string Basename(string pakPath)
        {
            if (string.IsNullOrEmpty(pakPath)) return null;
            string name = pakPath.Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            return slash >= 0 ? name.Substring(slash + 1) : name;
        }
    }
}