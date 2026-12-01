# tools\ —— 工具脚本

| 文件 | 用途 | 状态 |
|---|---|---|
| `mfm-tool.ps1` | `data1.mfm` 容器：`list` / `verify` / `extract` / `replace` | ✅ 可用（迁自 `世纪战略-Re`，2026-11-28） |
| `ren-parse.ps1` | `TgsUnit.ren` 单位数据：`list` / `dump` / `verify` / `export-csv`（容器 / 组 / 单位 / 10 级×8 变体槽网格；格式见 `doc\editor\TgsUnit.ren-格式.md`） | ✅ 可用（P3，2026-11-30；`verify` ALL PASS：18 单位 / 350 槽） |
| `mis-parse.ps1` | `.mis` 任务/关卡：`list` / `dump` / `verify` / `export-csv`（文件头 / 三段文本 / 地图网格 / 城市表 / 单位表；格式见 `doc\editor\mis-任务关卡格式.md`） | ✅ 可用（P3，2026-12-01；`verify` ALL PASS：23 文件 / 63,063 格 / 326 城市 / 2,286 单位，解析→重建逐字节一致） |
| `observe-game.ps1` | 运行原版并记录窗口/对话框/退出码/事件日志/文件变化；`-AutoOk` 自动点错误框，`-Screenshot` 用 PrintWindow | ✅ 可用（P1，2026-11-28） |
| `make-windowed-test.ps1` | 生成「强制窗口模式」只读测试副本（P1 补丁实验） | ✅ 可用（P1，2026-11-28） |
| `hook-smoke.ps1` | P2.1 逻辑层 hook 模块（`tgs-hook.dll`）自检：启动游戏 12 s，校验目标校验 / 引擎自检 / 链式 hook / **M2 分辨率策略** / **M3 选中框补丁**/**M3b 地图栅格补丁** / 日志；`-NoHook` 反向验证 | ✅ 可用（P2.1 M1–M3b，2026-11-30） |
| `start-game.cmd` | 双击包装器：`cd` 到 `tools\`，用 `-ExecutionPolicy Bypass` 调用 `start-game.ps1`，参数原样转发；失败保留窗口并提示日志路径 | ✅ 可用（2026-11-30） |
| `start-game.ps1` | 部署 `ddraw.dll` + `tgs-hook.dll` 并启动游戏（**默认 `-Screen 1920x1080`**、**默认不跳过片头**；`-SkipIntro` 跳过片头（调试用）、`-Screen`/`-Seconds`/`-Screenshot`/`-DeployOnly`/`-NoHook`/`-Restore`；`-DebugBlit` 自动打开 `TGS_DEBUG=1`）。会按 `user.dat` 记录的安装路径自动建 `C:\TgsFinal` 联接，并在**游戏退出后自动移除**（`-KeepJunction` 保留；该联接**非必需**，A/B 见 `doc\shim\evidence\P2-junction-ab.txt`）。日志 / DLL 备份 / 画面 dumps 统一写到仓库 `tmp\`（`.gitignore` 忽略），不写游戏目录 | ✅ 可用（P2/P2.1，2026-11-30） |
| `res-probe.ps1` | 分辨率探测：`TGS_RES` 强制 W×H → 自动进关 → 滚动采样帧率/CPU/内存/截图，输出 JSON 一行；用于 16:9 上限研究 | ✅ 可用（2026-11-30） |
| `pa1-parse.ps1` | `.pa1`（PAKB）图像库：`list` / `verify` / `export`（16bpp 565/555 双半区 + 8bpp 调色板 + 行 RLE；格式见 `doc\editor\PAKB-pa1格式.md`） | ✅ 可用（P3，2026-12-01；`verify` 580/580 通过） |
| `tgs-parse.ps1` | `.Tgs` 存档：`info` / `dump` / `verify`（0x1508 头 / 网格 / 城市 0x168 / 单位 0x34C / 附加 0xFC；格式见 `doc\editor\Tgs-存档格式.md`） | ✅ 可用（P3，2026-12-01；`verify` 4/4 通过） |
| `remove-install-junction.ps1` | 游戏退出后移除 `start-game.ps1` 创建的安装路径联接；只在目标确为指向本游戏目录的 junction 时才删 | ✅ 可用（P2，2026-11-30） |

## 1. `mfm-tool.ps1` 用法

> 本节原在仓库根 `README.md` 的「data1.mfm 容器工具」小节，2026-11-30 移入本文件（完整用法、实测与参数说明都在本节）。

```powershell
# 列出成员（可同时导出 CSV）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action list `
  -Mfm out\game\data1.mfm -Csv out\tmp\data1-files.csv

# 校验容器不变量
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action verify -Mfm out\game\data1.mfm

# 导出并解压一个 .pak（24 字节头 + RLE → BMP）；输出按当前工作目录拼接
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action extract `
  -Mfm out\game\data1.mfm -Path /SystemPak/Cursor.pak -File cursor.bmp

# 替换一个 .pak 并输出新容器（不覆盖原文件）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action replace `
  -Mfm out\game\data1.mfm -Path /SystemPak/Cursor.pak `
  -File doc\reverse\evidence\Cursor.bmp -Out data1.mod.mfm
```

参数：`-Action` 必填；`-Mfm` 容器路径（默认 `.\data1.mfm`）；`-Path` 容器内路径（如 `/SystemPak/Cursor.pak`）；`-File` extract 输出 / replace 输入；`-Out` replace 输出的新容器；`-Csv` list 导出清单。
`extract` / `replace` 的相对路径按**当前工作目录**解析，建议先 `cd out\tmp`（或 `out\mfm`）再执行。
前置：原版游戏放在 `out\game\`（含 `data1.mfm` 等，玩家自备、不入库）；`verify` 成功时输出 `VERDICT: OK（files 658, sum(len) 56321686）`。

## 2. 迁移后实测（2026-11-28）

对原版 `out\game\data1.mfm`（56,337,307 B，SHA-256 `B12BF46C…E71AAD`；游戏目录已移入仓库 `out\game\`）：

| 命令 | 结果 |
|---|---|
| `verify` | `VERDICT: OK`；files 658，dataStart 15,621，`sum(len)` 56,321,686，末尾对齐 56,337,307 |
| `extract /SystemPak/Cursor.pak` | 53,591 B 成员 → 216,248 B BMP，SHA-256 `EECB8338…CA8A2` = `doc\reverse\evidence\Cursor.bmp` |
| `replace`（用上一步 BMP） | 输出 56,326,969 B，SHA-256 `0B208B50…36AE` = 迁移的 `out\mfm\data1.mod.mfm`（两次输出逐字节相同） |

> 迁移时对脚本的唯一改动：头部注释里的报告引用路径改为新位置（`doc\reverse\core\世纪战略-分析报告.md §11 附录 A`）。脚本本体逻辑一字未改，BOM 保留、`Parser::ParseFile` 语法校验 0 错误。当前哈希 `C7591966…E793C`。
> 原始脚本（改前）SHA-256 `C20A735A…50671`，大小 6,208 B；现 6,257 B。

## 3. P1 工具（2026-11-28）

```powershell
# 探针构建（产物 shim\probe\probe.exe，不入库）
build\build-probe.bat

# 原版运行观察：记录窗口/对话框文本、退出码、事件日志、游戏文件变化
#   -AutoOk      自动点掉错误对话框（否则脚本 20s 后 kill）
#   -Screenshot  用 PrintWindow 截图（本机有挂起风险，默认关闭）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\observe-game.ps1 -Seconds 20 -AutoOk

# 生成窗口模式补丁副本（只读；原版 Tgs.exe 不动）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-windowed-test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\observe-game.ps1 -Seconds 15 -Exe (Join-Path $PWD 'out\p1\Tgs-windowed-test.exe')
```

实测结论与证据见 [`../doc/shim/P1-兼容性实测.md`](../doc/shim/P1-兼容性实测.md)。
注意：本机 `CopyFromScreen` 截图会挂起（实测），证据默认用窗口文本 + 退出码。

## 3.1 P2.1 hook 模块自检（2026-11-29；M2/M3 断言 2026-11-30 加入）

```powershell
# 构建逻辑层模块
build\build-hook.bat

# 正向验收：加载 tgs-hook.dll，检查目标校验/引擎自检/GetSystemMetrics 链式 hook/
#           M2 分辨率策略/M3 选中框/M3b 地图栅格补丁（ALL PASS，exit 0）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -Force

# 反向验收：TGS_HOOK=0 禁用逻辑层模块，游戏仍存活、无 hook 日志（ALL PASS，exit 0）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -NoHook -Force
```

> 诊断开关统一受 `TGS_DEBUG=1` 总开关约束（`TGS_TRACE_OPS`/`TGS_WATCH_MARKER`/`TGS_DEBUG_BLIT`/`TGS_HOOK_TRACE_GFX`）；正式运行不设 `TGS_DEBUG` 时不产生任何诊断日志。

说明与里程碑见 [`../doc/shim/P2.1-hook模块.md`](../doc/shim/P2.1-hook模块.md)。
## 3.2 P3 `ren-parse.ps1`（2026-11-30）

> 格式规格（容器 / 槽 / 字段表 / R1–R6 未解项）见 [`../doc/editor/TgsUnit.ren-格式.md`](../doc/editor/TgsUnit.ren-格式.md)。

```powershell
# 结构自检：期望 ALL PASS（18 个单位 / 350 个填充槽）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ren-parse.ps1 -Action verify

# 列出组 / 单位 / 变体（含记录偏移、槽填充数）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ren-parse.ps1 -Action list

# 打印一个单位的 10 级 × 5 变体槽表 + 槽明细（字段值、PIC/PAK 路径）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ren-parse.ps1 -Action dump -Unit 常规步兵

# 导出全部填充槽 CSV（默认 tmp\units.csv，350 行 × 94 列）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ren-parse.ps1 -Action export-csv
```

参数：`-Action` 必填；`-Ren` 指定文件（缺省 `$env:TGS_GAME_DIR\TgsUnit.ren` 或 `out\game\TgsUnit.ren`）；`-Unit` 供 dump；`-Out` 供 export-csv。

## 3.3 P3 `mis-parse.ps1`（2026-12-01）

> 格式规格（文件头 / 文本 / 地图格 / 城市表 / 单位表 / 未解项）见 [`../doc/editor/mis-任务关卡格式.md`](../doc/editor/mis-任务关卡格式.md)。

```powershell
# 结构自检：期望 ALL PASS（23 个文件 / 63,063 格 / 326 城市 / 2,286 单位；解析→重建逐字节一致）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action verify

# 列出 Mission\ + Standard\ 全部 .mis：标题 / A / WxH / 城市数 / 单位数
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action list

# 打印单文件详情（头字段、三段文本、城市表、单位摘要、地形直方图）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action dump -Mis out\game\Mission\DuneFox.mis

# 导出城市表 + 单位表 CSV（默认 tmp\mis-cities.csv / tmp\mis-units.csv）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action export-csv
```

参数：`-Action` 必填；`-Mis` 供 dump；`-Dir` 指定游戏目录（缺省 `$env:TGS_GAME_DIR` 或 `out\game`）；`-Out` 供 export-csv（输出前缀）。

真实数据校验（2026-12-01）：`verify` **ALL PASS**——23 文件 / 63,063 格 / 326 城市 / 2,286 单位，尺寸恒等式与解析→重建逐字节比对全部通过；`export-csv` 得 326 行城市 + 2,286 行单位。

## 3.4 P3 `pa1-parse.ps1`（2026-12-01）

> 格式规格（PAKB 0x24 头 / 行偏移表 / 565·555 双半区 / 8bpp 调色板 / 未解项）见 [`../doc/editor/PAKB-pa1格式.md`](../doc/editor/PAKB-pa1格式.md)。

```powershell
# 结构自检：期望 580/580 通过（bpp8=566、bpp16=14，帧 0 解码）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\pa1-parse.ps1 -Action verify -Mfm out\game\data1.mfm -IndexCsv tmp\pa1-index.csv

# 列出成员头（w/h/帧数/bpp/模式）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\pa1-parse.ps1 -Action list -Mfm out\game\data1.mfm -IndexCsv tmp\pa1-index.csv

# 导出单个成员为 PNG
powershell -NoProfile -ExecutionPolicy Bypass -File tools\pa1-parse.ps1 -Action export -Mfm out\game\data1.mfm -Member '/TerrainPak/Terrain_Tree.pa1' -Frame 0 -Mode 1 -Out tmp\tree.png
```

参数：`-Action` 必填；`-Mfm` 指定容器（缺省 `out\game\data1.mfm`）；`-IndexCsv` 需先用 `mfm-tool.ps1 -Action list -Csv` 生成；`-Member` / `-Frame` / `-Mode` 供 export；`-Out` 输出 PNG。

## 3.5 P3 `tgs-parse.ps1`（2026-12-01）

> 格式规格（0x1508 头 / 网格 / 城市 0x168 / 单位 0x34C / 附加 0xFC）见 [`../doc/editor/Tgs-存档格式.md`](../doc/editor/Tgs-存档格式.md)；U10 改档结论见该规格 §10。

```powershell
# 结构自检：4/4 样本精确解析到文件尾
powershell -NoProfile -ExecutionPolicy Bypass -File tools\tgs-parse.ps1 -Action verify -SaveDir out\game\Save

# 头字段 + 标题/简报/胜负文本 + 网格尺寸
powershell -NoProfile -ExecutionPolicy Bypass -File tools\tgs-parse.ps1 -Action info -Tgs out\game\Save\1.Tgs

# 城市表 / 单位表 / 附加记录明细
powershell -NoProfile -ExecutionPolicy Bypass -File tools\tgs-parse.ps1 -Action dump -Tgs out\game\Save\1.Tgs
```

参数：`-Action` 必填（`info` / `dump` / `verify`）；`-Tgs` 供 info/dump；`-SaveDir` 供 verify（缺省 `out\game\Save`）；`-GameDir` 用于按标题匹配同名 `.mis`——存档本身不含 W/H/城市数/单位数。

## 4. 约定

1. **`.ps1` 必须是 UTF-8 带 BOM + LF**：PowerShell 5.1 读无 BOM 文件按 ANSI（GBK）处理，中文注释会直接引发语法错误。用编辑工具修改后**必须重新补 BOM**。
2. **本机执行策略禁止直接运行 `.ps1`**：一律 `powershell -NoProfile -ExecutionPolicy Bypass -File <脚本>`。
3. **`.bat` 必须纯 ASCII**（cmd 按 GBK 读行，GBK 尾字节可能是 `|` 或 `^`，`chcp` 救不了）。
4. 只读优先：解析 / 导出类操作不写源文件；`replace` 一律输出到新文件。

## 5. 计划中的工具

| 工具 | 用途 | 依赖 |
|---|---|---|
| `mfm-pack.ps1` | 正式化：批量导出 / 回写 + 容器不变量自检 | 格式结论（报告 §11） |

> 原表中 `pa1-dump` / `ren-parse` / `mis-parse` / `save-parse`·`save-edit` 四项均已实现，登记见 §1 工具表：`.pa1` → `pa1-parse.ps1`、`.ren` → `ren-parse.ps1`、`.mis` → `mis-parse.ps1`、`.Tgs` → `tgs-parse.ps1`（U10 已结案：存档无校验和，可直接改写）。
