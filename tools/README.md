# tools\ —— 工具脚本

| 文件 | 用途 | 状态 |
|---|---|---|
| `mfm-tool.ps1` | `data1.mfm` 容器：`list` / `verify` / `extract` / `replace` | ✅ 可用（迁自 `世纪战略-Re`，2026-11-28） |
| `ren-parse.ps1` | `TgsUnit.ren` 单位数据：`list` / `dump` / `verify` / `export-csv`（容器 / 组 / 单位 / 10 级×8 变体槽网格；格式见 `doc\editor\TgsUnit.ren-格式.md`） | ✅ 可用（P3，2026-11-30；`verify` ALL PASS：18 单位 / 350 槽） |
| `observe-game.ps1` | 运行原版并记录窗口/对话框/退出码/事件日志/文件变化；`-AutoOk` 自动点错误框，`-Screenshot` 用 PrintWindow | ✅ 可用（P1，2026-11-28） |
| `make-windowed-test.ps1` | 生成「强制窗口模式」只读测试副本（P1 补丁实验） | ✅ 可用（P1，2026-11-28） |
| `hook-smoke.ps1` | P2.1 逻辑层 hook 模块（`tgs-hook.dll`）自检：启动游戏 12 s，校验目标校验 / 引擎自检 / 链式 hook / **M2 分辨率策略** / **M3 选中框补丁**/**M3b 地图栅格补丁** / 日志；`-NoHook` 反向验证 | ✅ 可用（P2.1 M1–M3b，2026-11-30） |
| `start-game.cmd` | 双击包装器：`cd` 到 `tools\`，用 `-ExecutionPolicy Bypass` 调用 `start-game.ps1`，参数原样转发；失败保留窗口并提示日志路径 | ✅ 可用（2026-11-30） |
| `start-game.ps1` | 部署 `ddraw.dll` + `tgs-hook.dll` 并启动游戏（**默认 `-Screen 1920x1080`**、**默认不跳过片头**；`-SkipIntro` 跳过片头（调试用）、`-Screen`/`-Seconds`/`-Screenshot`/`-DeployOnly`/`-NoHook`/`-Restore`；`-DebugBlit` 自动打开 `TGS_DEBUG=1`）。会按 `user.dat` 记录的安装路径自动建 `C:\TgsFinal` 联接，并在**游戏退出后自动移除**（`-KeepJunction` 保留；该联接**非必需**，A/B 见 `doc\shim\evidence\P2-junction-ab.txt`）。日志 / DLL 备份 / 画面 dumps 统一写到仓库 `tmp\`（`.gitignore` 忽略），不写游戏目录 | ✅ 可用（P2/P2.1，2026-11-30） |
| `res-probe.ps1` | 分辨率探测：`TGS_RES` 强制 W×H → 自动进关 → 滚动采样帧率/CPU/内存/截图，输出 JSON 一行；用于 16:9 上限研究 | ✅ 可用（2026-11-30） |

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

## 4. 约定

1. **`.ps1` 必须是 UTF-8 带 BOM + LF**：PowerShell 5.1 读无 BOM 文件按 ANSI（GBK）处理，中文注释会直接引发语法错误。用编辑工具修改后**必须重新补 BOM**。
2. **本机执行策略禁止直接运行 `.ps1`**：一律 `powershell -NoProfile -ExecutionPolicy Bypass -File <脚本>`。
3. **`.bat` 必须纯 ASCII**（cmd 按 GBK 读行，GBK 尾字节可能是 `|` 或 `^`，`chcp` 救不了）。
4. 只读优先：解析 / 导出类操作不写源文件；`replace` 一律输出到新文件。

## 5. 计划中的工具

| 工具 | 用途 | 依赖 |
|---|---|---|
| `mfm-pack.ps1` | 正式化：批量导出 / 回写 + 容器不变量自检 | 格式结论（报告 §11） |
| `pa1-dump` | `.pa1`（`PAKB`）帧表解析 / 导出 | U3 / U12 解决后 |
| `ren-parse` | `TgsUnit.ren` 单位记录解析 | U5 / U7 |
| `mis-parse` | `.mis` 任务结构解析 | U4 |
| `save-parse` / `save-edit` | `.Tgs` 存档只读解析 / 写入 | U10（校验和结论） |
