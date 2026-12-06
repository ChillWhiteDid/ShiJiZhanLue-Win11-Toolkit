# 世纪战略（TGS）Win11 工具包

《世纪战略》（1999 年 2D 回合制战略游戏，主程序 `Tgs.exe`）的 **Win11 运行中间层**与**数据 / 存档工具**仓库。
目标：让原版游戏在 Windows 11 上直接跑起来（**不改 EXE、不重写引擎**），并逐步提供 `data1.mfm` / `.mis` / `.ren` / `.Tgs` 等数据的读取与修改工具。

> **当前状态（2026-12-06）：P0/P1/P2/P2.1 完成——原版可在 Win11 启动并进入关卡；P3 数据格式完成（`.pa1` / `.ren` / `.mis` / `.Tgs` 均有字段表 + 解析工具 + 无损往返，`.Tgs` 改档实测生效）；P4 数据编辑器 3.0 已完成并发布。**
>
> - ✅ **P0**：静态逆向分析（[`doc/reverse/core/世纪战略-分析报告.md`](doc/reverse/core/世纪战略-分析报告.md)，**v4.7**；摘要见 [`doc/reverse/README.md`](doc/reverse/README.md) §0）；`data1.mfm` 容器工具 [`tools/mfm-tool.ps1`](tools/mfm-tool.ps1)（list / verify / extract / replace，本仓库已实测往返一致）。
> - ✅ **P1**：见 [`doc/shim/P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md)。结论：Win11 本机 `SetDisplayMode` 对 **8/16/24/32bpp 全部**返回 `DDERR_UNSUPPORTED`；原版请求 **16bpp 独占全屏**，失败后弹 `SetDisplayMode fail` 并**干净退出（退出码 0）**；**窗口模式补丁不足以绕过，中间层必需**。
> - ✅ **P2 中间层（呈现层）**：见 [`doc/shim/P2-中间层原型.md`](doc/shim/P2-中间层原型.md)。app-local `ddraw.dll` 假 `IDirectDraw4` + 16bpp RGB555 内存面 + DIB 呈现，已可启动 → 跳片头 → 标题 → 读档 / 新游戏进关卡；列表为空、白光标、滚动花屏等已修；`Tgs.exe` 哈希不变。
> - 🧩 **P2.1 逻辑层 hook（M1 + M2 + M3 + M3b 完成）**：见 [`doc/shim/P2.1-hook模块.md`](doc/shim/P2.1-hook模块.md)。独立 `tgs-hook.dll` 由 `ddraw.dll` 加载；目标校验 + IAT/inline/vtable 引擎 + `GetSystemMetrics` 链式 hook 实测 ALL PASS；M2 分辨率策略由逻辑层接管，16:9（1280x720/1600x900/1920x1080）与 4:3 均进关实测通过；**M3 选中框已修复**：根因是 SystemPak PAKB 的 555 变体数据损坏，启动时把 SelfFrame.pa1 加载 mode 改为 0（选 565 半）即恢复黄/红六边形，`Tgs.exe` 未改、非自绘；**M3b 地图栅格已修复**：栅格是把 `CellFrame.pa1` 平铺到六角格，同源误用损坏的 555 半（满屏红/黄条带），同样改为 mode=0 选 565 半后恢复细黑六角网格。
> - 📦 **发布 v1.0（2026-11-30）**：[GitHub Releases](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v1.0) 提供便携包（两个 DLL + tools/build/doc + 空 `out\game`，**不含游戏本体**）；打包脚本 [`dist/make-release.ps1`](dist/make-release.ps1)。
> - ✅ **P3 数据格式完成（2026-11-30 至 2026-12-01）**：`TgsUnit.ren`（容器 / 组 / 单位 / 10 级×8 变体槽 / 加载器 / 战斗字段 / 关卡单位记录）、`.mis`（23 文件：头部 / 三段文本 / 网格 / 城市 / 单位表 + 单元格语义 + 渲染链）、`.pa1`（PAKB 16bpp+8bpp，580/580 全量解码）、`.Tgs`（存档布局 4/4 校验，U10 结案：无校验和、改档实测生效）全部解析并完成无损往返；四个解析工具 `verify` 全 PASS。规格与工具入口见 §1 的「P3 数据格式：规格与解析工具」表。
> - 📦 **发布 v2.0（2026-12-02）**：[数据编辑器 2.0](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v2.0) 便携包（`TgsEdit.exe` + `TgsEdit.Core.dll`，需 .NET Framework 4.8；**不含游戏本体**）；Win11 运行工具包仍为 v1.0。打包脚本 [`dist/make-editor-release.ps1`](dist/make-editor-release.ps1)。
> - 📦 **发布 v2.1（2026-12-02）**：[数据编辑器 2.1](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v2.1) 新增单位能力/地形移动消耗雷达图与六角地图任务栏图标；其余同 2.0。
> - 📦 **发布 v2.2（2026-12-02）**：[数据编辑器 2.2](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v2.2) 修复游戏渲染道路/河流错位，玩家蓝/敌人红，地形页新增默认选择、地形刷/拖动、撤销重做、滚轮缩放与边缘平移，帧字段改名并支持滚轮调整。
> - 📦 **发布 v2.4（2026-12-05）**：[数据编辑器 2.4](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v2.4) 关卡地图内可直接选中/新增/删除/拖动单位，队伍下拉并标注我方/友军/敌军，8 个战术带名称/tooltip/一键全选，7 属性名称化，悬停显示 `.ren` 20 项数据；单位编辑全部接入撤销/重做，指挥官/军官解析同步。
> - 📦 **发布 v3.0（2026-12-06）**：[数据编辑器 3.0](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v3.0) 新增随机地图生成（独立任务，可预览/种子复现）与「覆盖当前关卡」（标题保留、自动备份、原子写）、地形过渡（保留山体 +4 样式、山脚 2 格地表跟随、写盘前自动执行）；修复随机地图地形边界/河流/山体/道路连通性与阵营配色；同 Release 附 Win11 运行工具包 v1.0（`ddraw.dll` / `tgs-hook.dll` + `tools/` / `build/` / `doc/`，功能同 v1.0）。
> - ✅ **P4 数据编辑器（TgsEdit 3.0）**：net48 + WPF，13 页（游戏目录 / 单位数值 / 图像资源 / 关卡地形·城市·单位·摘要 / 存档头部·城市 / data1.mfm / 设置 / 关于），`.mis` / `.Tgs` / `.ren` 读写 + 真实 `.pa1`/`.pak` 预览 + 「游戏渲染」贴图视图 + 单位雷达图；关卡地图内单位编辑/批量刷写；地形编辑支持选择/地形刷/撤销重做/缩放平移；新增随机地图生成（独立任务 / 覆盖当前关卡，可预览与种子复现）与地形过渡（保留山体 `+4` 样式、山脚 2 格地表跟随、写盘前可自动执行）；关卡、单位、存档均支持从 `backup\` 恢复，写盘走备份/原子替换/重读校验。详见 [`editor/README.md`](editor/README.md)。
> - 路线见 [§5](#5-路线图)；数据层汇总见 [`doc/数据层分析总览.md`](doc/数据层分析总览.md)；Win11 侧现状与根因见 [`doc/shim/Win11运行现状与路线.md`](doc/shim/Win11运行现状与路线.md)。

---

## 1. 仓库包含什么

| 目录 | 内容 | 状态 |
|---|---|---|
| [`doc/reverse/`](doc/reverse/README.md) | 逆向资料：分析报告（唯一权威，**v4.7**）、分析结论摘要（§0）、证据样本（含引擎体检快照）、迁移校验记录、专题（图形初始化链） | ✅ 已迁入 |
| [`tools/`](tools/README.md) | `mfm-tool.ps1`（容器工具）；**`ren-parse.ps1` / `mis-parse.ps1` / `pa1-parse.ps1` / `tgs-parse.ps1`（P3 四格式解析）**；`observe-game.ps1`（运行观察）；`make-windowed-test.ps1`（P1 补丁副本）；`hook-smoke.ps1`（P2.1 验收）；`start-game.ps1`（部署 / 启动 / 回滚）；`res-probe.ps1`（分辨率探测）；`remove-install-junction.ps1`（安装路径联接清理） | ✅ 可用 |
| [`doc/shim/`](doc/shim/Win11运行现状与路线.md) | P1 兼容性实测（含证据）；P2 中间层（呈现层，已可玩）；P2.1 逻辑层 hook（M1+M2+M3+M3b 完成）；Win11 不能运行原因定案（报告 §12.9） | ✅ P1 / ✅ P2 / ✅ P2.1 |
| [`doc/editor/`](doc/editor/数据与存档修改器规划.md) | 数据 / 存档修改器的可行性排序与分阶段计划；`TgsUnit.ren` / `.mis` / `.pa1` / `.Tgs` 四份格式规格（P3） | ✅ 规格齐备 / 📝 修改器规划 |
| `shim/` `build/` | DirectDraw 探针（✅ P1）/ 假 DirectDraw 代理（✅ P2，`shim\proxy\ddraw-proxy.c`）/ 逻辑层 hook 模块（✅ P2.1 M1–M3b，`shim\hook\*.c`）；`build-probe.bat` ✅ / `build-proxy.bat` ✅ / `build-hook.bat` ✅ | ✅ 主链路可用 |
| `editor/` `bin/` | 数据编辑器 TgsEdit 3.0（net48 / WPF，13 页 + 随机地图生成/覆盖当前关卡 + 地形过渡 + 单位地图编辑/拖动/悬停 + 战术/属性标注 + 备份恢复 + 雷达图）；`bin\` 为 DLL 构建产物（`ddraw.dll` / `tgs-hook.dll`，可重建） | ✅ 编辑器 3.0 / ✅ DLL 可用 |
| [`dist/`](dist/README.md) | 便携包与发布：`make-release.ps1`（工具包 v1.0）、`make-editor-release.ps1`（编辑器 v2.0/v2.1/v2.2/v2.3/v2.4/v3.0） | ✅ v1.0 / v2.0 / v2.1 / v2.2 / v2.3 / v2.4 / v3.0 已发布 |
| `out/` | 本地运行目录：只保留游戏副本 `out/game`（第三方版权，不入库）；派生容器 / 证据 / 临时文件可再生成、已清理（见 [`out/README.md`](out/README.md)） | 本地 |

### P3 数据格式：规格与解析工具

> 六类数据格式的工作状态汇总见 [`doc/数据层分析总览.md`](doc/数据层分析总览.md)（v0.1）。四类主格式均按「字段表 + 解析脚本 + 无损往返」验收：

| 数据 | 格式规格 | 解析工具 | 校验结果 |
|---|---|---|---|
| `TgsUnit.ren` 单位库 | [`doc/editor/TgsUnit.ren-格式.md`](doc/editor/TgsUnit.ren-格式.md) | [`tools/ren-parse.ps1`](tools/ren-parse.ps1) | `verify` ALL PASS：18 单位 / 350 槽 |
| `.mis` 任务 / 关卡 | [`doc/editor/mis-任务关卡格式.md`](doc/editor/mis-任务关卡格式.md) | [`tools/mis-parse.ps1`](tools/mis-parse.ps1) | ALL PASS：23 文件 / 63,063 格 / 326 城市 / 2,286 单位，解析→重建逐字节一致 |
| `.pa1`（PAKB）图像 | [`doc/editor/PAKB-pa1格式.md`](doc/editor/PAKB-pa1格式.md) | [`tools/pa1-parse.ps1`](tools/pa1-parse.ps1) | 580/580 全量解码（16bpp 565/555 双半区 + 8bpp 调色板） |
| `.Tgs` 存档 | [`doc/editor/Tgs-存档格式.md`](doc/editor/Tgs-存档格式.md) | [`tools/tgs-parse.ps1`](tools/tgs-parse.ps1) | 4/4 精确校验；U10 实测无校验和，改档生效 |

容器侧：`data1.mfm`（658 成员）继续用 [`tools/mfm-tool.ps1`](tools/mfm-tool.ps1)（`list` / `verify` / `extract` / `replace`）；`.pak`（24 B 头 + RLE-BMP）格式已解并往返验证，暂无独立规格文档。

## 2. 技术栈

| 层 | 选型 | 版本 / 事实 | 用途 |
|---|---|---|---|
| 目标程序 | `Tgs.exe`（PE32 / i386） | MSVC + 静态 CRT、未加壳、1999-05-08 构建；368,640 B；SHA-256 `79A76037…B309F`；DirectDraw4（独占全屏 16bpp）/ DirectInput / MCI / GDI | 被改造对象，**文件不改** |
| 中间层（呈现层） | C99 / Win32 | `shim/proxy/ddraw-proxy.c`，2,294 行 / 97 KB；app-local `ddraw.dll` 假 `IDirectDraw4` 等 vtable；运行时转发真实 `SysWOW64\ddraw.dll` | 接管 DirectDraw；16bpp RGB555 内存面 + DIB 上屏；窗口/光标/消息子类 |
| 逻辑层 hook | C99 / Win32 | `shim/hook/tgs-hook.c` 470 行 + `tgs-hooks.c` 250 行 → `bin/tgs-hook.dll`（导出 `TgsHook_Init`/`TgsIatHook`/`TgsInlinePatch`/`TgsVtableHook`/`TgsLog`） | 目标指纹校验、IAT/inline/vtable hook 引擎、分辨率策略（M2）、选中框补丁（M3/M3b） |
| 编译器 | MinGW-w64 gcc | **i686（32 位目标）**；10.4.0 实测通过（其它版本未验证；用 `TGS_GCC` 或 `PATH` 指定，见 §4.1） | 构建 32 位 DLL（MinGW CRT 适配 Win10/11；Win9x 不适用） |
| 构建 | Windows 批处理 | `build\build-proxy.bat` / `build\build-hook.bat` / `build\build-probe.bat` | 无工程文件、无 CI；脚本可重复构建 `bin\*.dll` |
| 测试 / 自动化 | Windows PowerShell | 5.1；脚本一律 UTF-8 **带 BOM**；`tools\hook-smoke.ps1`（正/反向验收）、`tools\start-game.ps1`（部署/启动/截图/回滚）、`tools\observe-game.ps1`、`tools\mfm-tool.ps1` | 验收、启动、容器工具 |
| 界面自动化 | C# `Add-Type` + Win32 API | user32：`SetThreadDpiAwarenessContext(-4)`（避 DPI 虚拟化坐标错位）、`SetCursorPos`/`mouse_event`、`BitBlt` 截图 | 自动进关、点击选中、截图取证 |
| 运行时观察 | Frida（开发期） | `Interceptor.attach`、内存读写、`File.write` 导出 | 抓绘制调用链、A/B 验证加载模式（不参与构建/运行） |
| 硬件写断点 | 自实现 VEH + `Dr0..Dr3` | `SetThreadContext` | 定位“直接写表面内存”的代码地址（仅调试开关下启用） |
| 逆向分析 | REA MCP：Ghidra + IDA（开发期） | Ghidra 12.1.4（主）；IDA Professional 9.4 SP1 headless（辅，`provider=ida`，专补 Ghidra 函数空洞）；objdump（MinGW binutils）做指令级核对 | 反编译 / xref / 字节取证的权威来源（不参与构建/运行） |
| 文档 | Markdown | UTF-8 BOM；唯一权威报告 `doc/reverse/core/世纪战略-分析报告.md` **v4.7**；分层文档 `doc/shim/*`；数据格式规格 `doc/editor/*`（四份）；数据层汇总 `doc/数据层分析总览.md`；证据 `doc/reverse/evidence/*`、`doc/shim/evidence/*`、`doc/editor/evidence/*` | 结论分级 `[观察]` / `[推断]` / `[未知]` |

> 关键运行机制：Windows 优先从**游戏目录**加载 `ddraw.dll`，所以中间层无需注册表/COM 劫持；代理在 `DllMain` 里 `LoadLibrary` 逻辑层 `tgs-hook.dll` 并调用 `TgsHook_Init()`，两层即可协同（呈现层管“画出来”，逻辑层管“游戏自己画错”）。

## 3. 仓库不含什么

- **游戏本体**：`Tgs.exe`、`data1.mfm`、`tgs.avi`、`TGS_Creater.avi`、`TgsUnit.ren`、`Mission/`、`Standard/`、`Save/`、`Sound/` 等全部由使用者自备（第三方版权），放 `out/game/`，被 `.gitignore` 忽略。
- **大体积派生物**：`data1.mod.mfm` / `data1.replace-test.mfm`（各 56,326,969 B，哈希相同）可放到 `out/mfm/`（不入库），可用 `mfm-tool.ps1` 从原版 `data1.mfm` 逐字节重建，哈希见 [`doc/reverse/README.md`](doc/reverse/README.md) §3。
- **构建产物 / 运行日志 / 发布 zip**：均由脚本重新生成，不入库。

## 4. 快速开始

### 4.0 在 Win11 上直接玩（中间层 + 逻辑层 hook）

**最简单：双击 [`tools\start-game.cmd`](tools/start-game.cmd)**（推荐；双击即可，无需打开 PowerShell）。
这个 `.cmd` 是 `start-game.ps1` 的包装器：自动 `cd` 到 `tools\`、用 `-ExecutionPolicy Bypass` 调用脚本、把参数原样转发（命令行带参数示例：`tools\start-game.cmd -Screen 2560x1440`）；启动失败会保留窗口并提示日志路径，成功后提示“窗口可关闭”。
也可以直接下载 **v1.0 便携包**（[Releases](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v1.0)）：解压后把游戏放进 `out\game\`，双击 `tools\start-game.cmd` 即可（包内已含两个 DLL 与文档，不含游戏本体）。

```powershell
# 0) 把原版游戏放到 out\game\（Tgs.exe、data1.mfm、TgsUnit.ren、Mission\、Standard\、Save\、Sound\）
# 1) 部署中间层并启动（默认 1920x1080 16:9；自动备份旧 ddraw.dll；不改 Tgs.exe）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1
# 2) 其它分辨率（逻辑分辨率 = 窗口分辨率）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1 -Screen 2560x1440
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1 -Screen 1024x768
# 3) 只部署不启动 / 移除中间层恢复原状
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1 -DeployOnly
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1 -Restore
# 4) P2.1 逻辑层 hook 正/反向验收（自动启动、12 秒、断言日志）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -Force
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -NoHook -Force
```

> **分辨率**：默认 **1920×1080**（16:9，1:1 像素、UI 清晰），**这是目标分辨率，不再上探更高档位**。
> 16:9 上限受桌面窗口尺寸限制：开发机（3838×1920 桌面）完整可见最大 3360×1890，更大尺寸会被
> Windows 裁剪导致画面错位；实测矩阵见 [`doc/shim/evidence/res16x9-matrix.txt`](doc/shim/evidence/res16x9-matrix.txt)。
>
> **片头**：默认**正常播放**片头 AVI（不发送 ESC）；自动化或调试需要跳过时加 `-SkipIntro`。
>
> **关于 `.cmd` 与 `.ps1`**：双击 `tools\start-game.cmd` 与上面 PowerShell 命令等价；`.cmd` 只负责绕开执行策略、转发参数、失败时 pause。若你习惯命令行，直接用 `powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1 <参数>` 即可（本机执行策略禁止直接双击 `.ps1`）。
>
> **本地运行目录**：`tools\start-game.ps1` 会读取游戏目录里 `user.dat` 记录的安装路径（本测试副本是 `C:\TgsFinal`），启动时创建目录联接（junction）`C:\TgsFinal` → `out\game`，**游戏退出后自动移除该联接**（默认行为；只删“指向本游戏目录的 junction”，不动真实目录；`-KeepJunction` 可保留）。**该联接不是必需的**：2026-11-30 A/B 实测删掉联接后从 `out\game` 直接启动，读档列表（3 条）与独立战场列表（7 个战役）仍正常（详见 [`doc/shim/evidence/P2-junction-ab.txt`](doc/shim/evidence/P2-junction-ab.txt)）。
>
> **运行产物**：统一写到仓库根 `tmp\`（`.gitignore` 忽略；含 `logs\` 日志、`dumps\` 画面导出、`game-backup\` DLL 备份），**不写进游戏目录**；游戏本体放 `out\game`（不入库）。

### 4.1 从源码构建并运行（开发者）

> 只玩不改请用 §4.0；本节给需要**自己编译 / 改代码**的人。

**0. 前置条件**

- Windows 11 64 位 + Windows PowerShell 5.1（本机自带，无需安装）。
- 原版游戏文件已放到 `out\game\`（`Tgs.exe`、`data1.mfm`、`TgsUnit.ren`、`Mission\`、`Standard\`、`Save\`、`Sound\`）。
- **MinGW-w64 i686（32 位目标）gcc**。游戏是 32 位进程，64 位 mingw64 编出的 DLL 无法加载；必须用 i686 目标。装法二选一：

  **A. MSYS2（推荐）**
  ```bash
  pacman -S mingw-w64-i686-gcc
  ```
  gcc 默认在 `C:\msys64\mingw32\bin\gcc.exe`。

  **B. winlibs 免安装包**
  从 <https://winlibs.com/> 下载 **32-bit / i686** 的 zip，解压到任意目录（如 `C:\mingw32`），确认存在 `C:\mingw32\bin\gcc.exe`。

  构建脚本查找 gcc 的顺序：`%TGS_GCC%` → `PATH` 中的 `gcc.exe`。二选一让脚本找到它：

  ```powershell
  # 方式 1：加入 PATH（新开终端后生效）
  $env:PATH = 'C:\msys64\mingw32\bin;' + $env:PATH
  gcc -dumpmachine          # 必须包含 i686，例如 i686-w64-mingw32

  # 方式 2：设 TGS_GCC 指向 gcc.exe
  $env:TGS_GCC = 'C:\msys64\mingw32\bin\gcc.exe'
  ```

**1. 构建两个 DLL**

```powershell
build\build-proxy.bat     # -> bin\ddraw.dll（呈现层代理，含 M3/M3b 补丁与诊断开关）
build\build-hook.bat      # -> bin\tgs-hook.dll（逻辑层 hook：目标校验 / 分辨率 / 链式 hook）
# 可选：DirectDraw 能力探针（P1）
build\build-probe.bat     # -> shim\probe\probe.exe
```

说明：脚本把 `TMP`/`TEMP` 指到仓库内 `out\tmp\`（不写系统临时目录）；产物在 `bin\`（`.gitignore` 忽略），可重复构建；`Tgs.exe` 不会被修改。

**2. 部署 + 启动**

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1
# 只部署不启动（之后手动启动 out\game\Tgs.exe）：
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1 -DeployOnly
```

`start-game.ps1` 会把 `bin\ddraw.dll`、`bin\tgs-hook.dll` 复制到游戏目录（旧文件自动备份为 `*.bak.<时间戳>`），然后启动游戏；改完源码重新构建后再次运行即可（脚本按 SHA-256 判断是否需要替换）。

**3. 验收**

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -Force      # 正向：加载 hook，断言 ALL PASS
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -NoHook -Force  # 反向：不加载 hook，游戏仍可启动
```

`hook-smoke` 会打印 `Tgs.exe` 的 SHA-256（应始终为 `79A76037…B309F`，即原版文件未被改动）并校验关键日志行；详细断言说明见 [`tools/README.md`](tools/README.md)。

## 5. 路线图

| 阶段 | 目标 | 验收标准 | 状态 |
|---|---|---|---|
| **P0** | 仓库骨架 + 逆向资料迁移 | 资料哈希与源目录一致、`mfm-tool` 往返可复现 | ✅ 2026-11-28 |
| **P1** | Win11 兼容性实测 | DirectDraw 能力探针输出；定位原版启动的第一处失败调用 | ✅ 2026-11-28：`SetDisplayMode` 全模式 `DDERR_UNSUPPORTED`；第一处失败 = 独占全屏 `SetDisplayMode(桌面宽高, 16bpp)`；见 [`P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md) |
| **P2** | Win11 中间层（DirectDraw 替身，**16bpp**） | 原版启动 → 片头 → 主菜单 → 读档 / 新游戏进关卡可玩；`Tgs.exe` 哈希不变 | ✅ 2026-11-29：app-local `ddraw.dll` 中间层达成启动 → 跳片头 → 标题 → 进关卡；详见 [`P2-中间层原型.md`](doc/shim/P2-中间层原型.md) |
| **P2.1** | 游戏逻辑层 hook 模块（注入/hook 架构） | 目标校验 + hook 引擎自检 + 示范链式 hook 全 PASS；游戏行为不变；`tools\hook-smoke.ps1` 可复现 | ✅ M1 完成（2026-11-29）；✅ M2 分辨率（16:9/4:3 实测）；✅ M3 选中框（PAKB 555 变体损坏 → 启动时选 565 半）；✅ M3b 地图栅格（CellFrame 同源修复，细黑六角网格恢复）；见 [`P2.1-hook模块.md`](doc/shim/P2.1-hook模块.md) |
| **P3** | 数据格式与工具 | `.pa1`(PAKB) / `.ren` / `.mis` / `.Tgs` 各有字段表 + 解析脚本 + 无损往返 | ✅ 2026-12-01 完成：`TgsUnit.ren`（11-30，18 单位 / 350 槽）+ `.mis`（23 文件 / 63,063 格 / 326 城市 / 2,286 单位，逐字节重建一致）+ `.pa1`（580/580 全量解码）+ `.Tgs`（4/4 精确校验；U10 结案：无校验和、改档实测生效）；规格与工具入口见 §1 |
| **P4** | 数据 / 存档修改器 | 读改写出原版可接受的文件（U10 已证存档无校验和，写回可行）；写盘全流程可回滚 | ⬜ 未开始 |

**不做**：不重写游戏引擎、不逐函数还原源码、不做 Win9x 兼容、不打包 / 分发游戏本体。

## 6. 目录结构

```
ShiJiZhanLue-Win11-Toolkit\
├─ README.md                    本文件
├─ LICENSE                      MIT（仅覆盖本仓库的文档与代码，不含游戏本体）
├─ doc\
│  ├─ reverse\                  逆向资料（见其 README）
│  │  ├─ README.md              分析结论摘要 / 迁移清单 / SHA-256 / 校验记录
│  │  ├─ core\                  唯一权威分析报告（v4.7，含 §4.1–§4.3 数据格式、附录 B Win11 实测、§12.9 根因定案）
│  │  ├─ topics\                专题报告（图形初始化链）
│  │  └─ evidence\              data1.mfm 成员清单 CSV + Cursor.bmp + 引擎体检快照
│  ├─ 数据层分析总览.md          六类数据格式的工作状态汇总（P3）
│  ├─ shim\                     P1 兼容性实测（+ evidence\）、P2 中间层（呈现层）、P2.1 逻辑层 hook（M1–M3b）、中间层路线
│  └─ editor\                   数据 / 存档修改器规划 + 四份格式规格（`.ren` / `.mis` / `.pa1` / `.Tgs`）
├─ tools\                       mfm-tool / ren-parse / mis-parse / pa1-parse / tgs-parse / observe-game / make-windowed-test / hook-smoke / start-game（.cmd 双击包装器 + .ps1）/ res-probe / remove-install-junction
├─ shim\                        中间层（probe\probe.c ✅ P1；proxy\ddraw-proxy.c ✅ P2；hook\*.c ✅ P2.1 M1–M3b）
├─ editor\                      编辑器工程（预留，P4）
├─ build\                       构建脚本（build-probe.bat ✅；build-proxy.bat ✅；build-hook.bat ✅）
├─ bin\                         运行时产物（ddraw.dll / tgs-hook.dll，可重建）
├─ dist\                        便携包与发布（v1.0 已发布）
└─ out\                         本地运行目录（仅游戏副本 out\game；其余可再生成/已清理）
```

| 目录 | 职责 |
|---|---|
| `shim\` | 呈现层（`proxy\`）与逻辑层（`hook\`）C 源码；`probe\` 为 P1 探针 |
| `build\` | 三个批处理构建脚本；无工程文件、无 CI |
| `bin\` | 构建产物（DLL），不入库 |
| `tools\` | 容器 / 数据解析 / 启动 / 验收 / 观察 / 分辨率探测等 PowerShell 工具 |
| `doc\reverse\` | 逆向权威资料（报告 + 专题 + 证据样本） |
| `doc\shim\` | 中间层与逻辑层 hook 的实现记录、实测证据、路线 |
| `doc\editor\` | 数据 / 存档修改器规划（P4）+ 四份格式规格：`TgsUnit.ren` / `.mis` / `.pa1` / `.Tgs`（P3） |
| `editor\` | 编辑器工程（预留，P4） |
| `dist\` | 便携包与发布脚本（v1.0 已发布） |
| `out\` | 本地运行目录：游戏副本 + 可再生成的运行产物 |

## 7. 版权说明

- 本仓库的**文档与自写代码**：MIT，见 [LICENSE](LICENSE)。
- 《世纪战略》游戏本体（`Tgs.exe`、`data1.mfm`、视频、音乐、任务、存档等）版权归原权利方所有；本仓库**不包含**也不分发这些文件，使用者需自备合法副本。