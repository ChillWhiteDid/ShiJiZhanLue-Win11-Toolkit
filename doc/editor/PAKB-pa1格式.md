# `.pa1`（PAKB）图像格式规格（《世纪战略》图库）

> **本文档性质**：P3「数据格式与工具」的 `.pa1` 格式规格。结论基于 REA 反编译 + data1.mfm 全量校验 + 截图/解码比对。
> 证据分级：**[观察]** 工具/数据直接可见；**[推断]** 由观察组合得出、未经证实；**[未知]** 当前无法确定，并写明缺什么。
> 基线：`out\game\Tgs.exe`（SHA-256 `79A76037…B309F`）+ `data1.mfm`（56,337,307 B，658 成员：580 `.pa1` / 76 `.pak` / 2 `.bmp`）。
> 版本：**v0.3（2026-12-02）**；状态：**16bpp + 8bpp 全部解析完成，580/580 校验通过**。

## 1. 结论摘要

| 类别 | 状态 |
|---|---|
| 16bpp PAKB（TerrainPak 基础地表 + 部分 SystemPak） | ✅ 已解并验证 |
| 8bpp PAKB（UnitPak 566 个 + TerrainPak 地物覆盖层） | ✅ 已解并验证（2026-12-01 第二轮：像素为 **u8 索引**，非 u16） |
| 全量校验 | ✅ **580/580 OK**（帧 0 解码，bpp8=566 / bpp16=14；覆盖率 min 1.1% / 中位 70.8% / max 100%） |
| 与 `.pak` 关系 | `.pak` 是 24B 头 RLE-BMP（另一规格）；`.pa1` 是 PAKB 图库，**两者格式不同** |

## 2. 容器与命名

- `data1.mfm` 内路径如 `/UnitPak/AM0A.pa1`、`/TerrainPak/Terrain_Tree.pa1`、`/SystemPak/SelfFrame.pa1`。
- 全部 `.pa1` 以魔数 **`PAKB`**（`0x424B4150`，小端）开头，版本恒 `1`；文件在 `data1.mfm` 中**未压缩**。

## 3. 头部（0x24 字节）

| 偏移 | 类型 | 含义 |
|---|---|---|
| `+0x00` | char[4] | `"PAKB"` |
| `+0x04` | u32 | 版本，必须 `1` |
| `+0x08` | u32 | 变体标志 `B`（观测 0/2/4；**具体语义 [未知]**，B==0 时尾部另有附加表） |
| `+0x0C` | u32 | `C`：8bpp 且 `B==0` 时为尾部附加表偏移；其余情况不参与解码 |
| `+0x10` | u32 | 宽 w |
| `+0x14` | u32 | 高 h（每帧） |
| `+0x18` | u32 | 帧数 N（Terrain_Full=20、Terrain_Sea=64、Terrain_Tree=12、AM0A=48） |
| `+0x1C` | u32 | bpp（16 或 8） |
| `+0x20` | u16 | 透明色/色键，模式 0 |
| `+0x22` | u16 | 透明色/色键，模式 1（**解码器不读**；透明由行 RLE 的 skip 表达，见 §5） |
| `+0x24` | — | 16bpp：行偏移表起点；8bpp：调色板 #0 起点 |

## 4. 数据布局

### 4.1 16bpp（双变体）

```
+0x24                        行偏移表：N × h × u32（帧优先：= frame*h + y）
+0x24 + N*4*h                像素第 1 半（565 管线）
+0x24 + N*4*h + halfLen      像素第 2 半（555 管线），halfLen = (fileLen - 表尾)/2
```

- 行偏移 = 该行压缩数据相对“本半像素基址”的字节偏移。
- loader `FUN_00421000`（`ev_657a05…`）：`mode==0 → 第一半`；`mode!=0 → 第一半 + halfLen`。

### 4.2 8bpp（调色板）

```
+0x24                        调色板 #0：256 × u16（模式 0 用）
+0x224                       调色板 #1：256 × u16（模式 1 用）
+0x424                       行偏移表：N × h × u32
+0x424 + N*4*h               像素数据（单份，字节流）
+0x0C（仅 B==0）             尾部附加表（动画/附加信息，[未知]）
```

- 调色板为 16 位颜色；本机 16bpp 管线下游戏选 **模式 1（0x224）**，按 **RGB555** 解释可得到自然色（树/河/路/桥/飞机均正确）；模式 0 调色板按 565 渲染的精确配色仍 [未知]（不影响游戏实际显示路径）。
- 8bpp 数据**只有一份**像素，两套调色板按显示模式二选一。

## 5. 行编码（RLE）[观察，解码器反编译]

- **16bpp（`FUN_00422094`，`ev_ed9904…`）**：`u16 skip`、`u16 count`，再 `count × u16` 像素字（RGB565 或 555，取决于半区）。
- **8bpp（`FUN_00421EA4`，`ev_6649bd…`）**：同样 `u16 skip`、`u16 count`，但随后是 **`count × u8` 调色板索引**（解码器逐字节前进；早前按 u16 读是错的，导致图像错位）。
- `skip` = 透明/背景像素数，可直接把一行提前结束（不写任何像素）；因此透明无需色键。

### 5.1 行方向（2026-12-02 补充）[观察]

- **文件里的像素行 0 对应图像底部**，解码/导出需**垂直翻转**。
- 16bpp 证据：REA 反编译 `FUN_00422094`（`ev_f589194a…`）——目标行指针初始为 `(h-1)*stride`，每解一行 `dst -= stride`，而源行索引递增；即源第 0 行写到底部。
- 8bpp 证据：`UnitPak\IA_PIC.pa1` / `LE2A_PIC.pa1` 按源序导出时人物/战车上下颠倒；垂直翻转后与游戏单位面板立绘一致（`tmp\le2a_pic.png` vs `le2a_pic_flipped.png`）。
- 修正：`TgsEdit.Core.Pa1File` 解码已按此翻转（单位立绘、地形/地物贴图全部受影响）；`tools\pa1-parse.ps1 -Action export` 也已同步翻转。此前“目视正确”的地形贴图多为近似上下对称，未暴露该问题。

## 6. 剩余细节（不影响 580/580 解码）

- `B` 字段语义（0/2/4）与 `B==0` 时尾部附加表（`file+0x0C` 起，`+0x0D/+0x0E` 由 loader 计算）用途 [未知]。
- 模式 0 调色板的精确颜色解释（RGB555 vs RGB565、是否预转换）[未知]。
- `+0x20/+0x22` 色键在解码器中未被读取，保留用途 [未知]。

## 7. 验证证据

| 样本 | 结果 |
|---|---|
| `Terrain_Full.pa1` f0 565 | 草地六边形地砖 ✅ |
| `Terrain_Sea.pa1` f0 565 | 深蓝水面 ✅ |
| `SelfFrame.pa1` f0 565 / 555 | 黄外框+红内框六边形 / 横向红条（原版 555 数据损坏）✅ |
| `CellFrame.pa1` f0 565 | 黑色六边形轮廓 ✅ |
| `Terrain_Tree.pa1` f0/f1（8bpp/Mode1） | 森林地物贴图 ✅ |
| `Terrain_River.pa1` f0 | 河道+沙岸 ✅ |
| `Terrain_Road.pa1` f0 | 灰色道路 ✅ |
| `Terrain_Bridge.pa1` f0 | 桥跨河 ✅ |
| `AM0A.pa1` f0（UnitPak, 8bpp） | 飞机精灵 ✅ |
| `Terrain_Hill.pa1` f0（16bpp, 187×176） | 山丘地表 ✅ |
| 全量 | 580/580 帧0 解码通过（bpp8=566 / bpp16=14） |
| `UnitPak\LE2A_PIC.pa1` f0（8bpp） | 战车面板立绘：源序导出上下颠倒，垂直翻转后与游戏面板一致（2026-12-02）✅ |

对照图：`doc\editor\evidence\PAKB-decode.png`（16bpp 双变体）、`doc\editor\evidence\PAKB-overlays.png`（8bpp 地物/单位）。

## 8. 工具

`tools\pa1-parse.ps1`（`list` / `verify` / `export`）：

```
# 生成成员索引（一次）
tools\mfm-tool.ps1 -Action list -Mfm out\game\data1.mfm -Csv tmp\pa1-index.csv
# 全量校验
tools\pa1-parse.ps1 -Action verify -Mfm out\game\data1.mfm -IndexCsv tmp\pa1-index.csv -Mode 1
# 导出单帧
tools\pa1-parse.ps1 -Action export -Mfm out\game\data1.mfm -Member '/UnitPak/AM0A.pa1' -Frame 0 -Mode 1 -Out tmp\am0a.png
```

## 9. 版本记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v0.1 | 2026-12-01 | 16bpp 全解并验证；8bpp 记入未决（行表语义） |
| v0.2 | 2026-12-01 | 8bpp 结案：像素为 **u8 调色板索引**（非 u16）；调色板 0x24/0x224、行表 0x424；新增 `tools\pa1-parse.ps1`；580/580 全量校验通过；地物/单位贴图解码验证（Tree/River/Road/Bridge/AM0A） |
| v0.3 | 2026-12-02 | 补 **行方向**：文件行 0 = 图像底部；16bpp 由 `FUN_00422094` 目标行指针递减证实，8bpp 由 `_PIC` 立绘上下颠倒证实。`TgsEdit.Core.Pa1File` 与 `tools\pa1-parse.ps1 -Action export` 均改为垂直翻转 |