# 世纪战略（TGS）Win11 工具包

《世纪战略》（1999 年 2D 回合制战略游戏，主程序 `Tgs.exe`）的 **Win11 运行中间层**与**数据 / 存档工具**仓库。
目标：让原版游戏在 Windows 11 上直接跑起来（**不改 EXE、不重写引擎**），并逐步提供 `data1.mfm` / `.mis` / `.ren` / `.Tgs` 等数据的读取与修改工具。

> **当前状态（2026-11-30）：P0/P1/P2 完成——原版可在 Win11 启动并进入关卡；P2.1 逻辑层 hook 模块（M1 骨架 + M2 分辨率 + M3 选中框 + M3b 地图栅格）完成；P3 数据格式、P4 编辑器未开始。**
>
> - ✅ **P0**：静态逆向分析（[`doc/reverse/core/世纪战略-分析报告.md`](doc/reverse/core/世纪战略-分析报告.md)，v1.5）；`data1.mfm` 容器工具 [`tools/mfm-tool.ps1`](tools/mfm-tool.ps1)（list / verify / extract / replace，本仓库已实测往返一致）。
> - ✅ **P1**：见 [`doc/shim/P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md)。结论：Win11 本机 `SetDisplayMode` 对 **8/16/24/32bpp 全部**返回 `DDERR_UNSUPPORTED`；原版请求 **16bpp 独占全屏**，失败后弹 `SetDisplayMode fail` 并**干净退出（退出码 0）**；**窗口模式补丁不足以绕过，中间层必需**。
> - ✅ **P2 中间层（呈现层）**：见 [`doc/shim/P2-中间层原型.md`](doc/shim/P2-中间层原型.md)。app-local `ddraw.dll` 假 `IDirectDraw4` + 16bpp RGB555 内存面 + DIB 呈现，已可启动 → 跳片头 → 标题 → 读档 / 新游戏进关卡；列表为空、白光标、滚动花屏等已修；`Tgs.exe` 哈希不变。
> - 🧩 **P2.1 逻辑层 hook（M1 + M2 + M3 + M3b 完成）**：见 [`doc/shim/P2.1-hook模块.md`](doc/shim/P2.1-hook模块.md)。独立 `tgs-hook.dll` 由 `ddraw.dll` 加载；目标校验 + IAT/inline/vtable 引擎 + `GetSystemMetrics` 链式 hook 实测 ALL PASS；M2 分辨率策略由逻辑层接管，16:9（1280x720/1600x900/1920x1080）与 4:3 均进关实测通过；**M3 选中框已修复**：根因是 SystemPak PAKB 的 555 变体数据损坏，启动时把 SelfFrame.pa1 加载 mode 改为 0（选 565 半）即恢复黄/红六边形，`Tgs.exe` 未改、非自绘；**M3b 地图栅格已修复**：栅格是把 `CellFrame.pa1` 平铺到六角格，同源误用损坏的 555 半（满屏红/黄条带），同样改为 mode=0 选 565 半后恢复细黑六角网格。
> - ⬜ **未实现**：`.mis` / `.ren` / `.Tgs` 解析（P3）、数据 / 存档修改器（P4）。
> - 路线见 [§6](#6-路线图)；Win11 侧现状与根因见 [`doc/shim/Win11运行现状与路线.md`](doc/shim/Win11运行现状与路线.md)。

---

## 1. 已有分析结论（摘要）

完整内容与证据等级见 [`doc/reverse/core/世纪战略-分析报告.md`](doc/reverse/core/世纪战略-分析报告.md)（v1.5）。四条对后续工作最关键的事实：

| # | 结论 | 证据等级 |
|---|---|---|
| 1 | `Tgs.exe` 是 **1999-05-08 构建**的 PE32 / i386 程序，MSVC + **静态 CRT**、**未加壳**（熵 6.24）、无 .NET / 无网络 / 纯 2D。SHA-256 `79A76037…B309F`，368,640 B。 | [观察] 报告 §2 |
| 2 | 资源高度外置：`data1.mfm` 是**未压缩的自定义容器**（658 个成员：580 个 `.pa1`、76 个 `.pak`、2 个 `.bmp`）；`.pak` = 24 字节头 + **RLE 压缩的 BMP**，解压 / 重压 / 回写往返已验证。 | [观察] 报告 §11 |
| 3 | 真正的瓶颈是**工程量而非工具**：约 900–1,500 个无符号函数；按模块重写或数据层修改才是高性价比路径。 | [推断] 报告 §5 |
| 4 | **Win11 不能运行的原因已定案**：`IDirectDraw::SetDisplayMode` 任意模式均 `DDERR_UNSUPPORTED`；原版请求 **16bpp** 独占全屏，失败后弹 `SetDisplayMode fail` → 退出码 0；窗口模式补丁不足，必须进程内 DirectDraw 中间层（P2 已完成，可启动并进关卡）。 | [观察] 报告 §12.9、[`doc/shim/P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md)、[`doc/shim/P2-中间层原型.md`](doc/shim/P2-中间层原型.md) |

`data1.mfm` 容器关键不变量（`tools/mfm-tool.ps1 -Action verify` 会校验）：

```
u32@0x00            == dataStart（15,621）
sum(所有成员长度)    == 文件大小 − dataStart（56,321,686 = 56,337,307 − 15,621）
末成员 offset + len == 文件大小
```

## 2. 仓库包含什么

| 目录 | 内容 | 状态 |
|---|---|---|
| [`doc/reverse/`](doc/reverse/README.md) | 逆向资料：分析报告（唯一权威，v1.5）、证据样本、迁移校验记录、专题（图形初始化链） | ✅ 已迁入 |
| [`tools/`](tools/README.md) | `mfm-tool.ps1`（容器工具）；`observe-game.ps1`（运行观察）；`make-windowed-test.ps1`（P1 补丁副本） | ✅ 可用 |
| [`doc/shim/`](doc/shim/Win11运行现状与路线.md) | P1 兼容性实测（含证据）；P2 中间层（呈现层，已可玩）；P2.1 逻辑层 hook（M1+M2+M3+M3b 完成）；Win11 不能运行原因定案（报告 §12.9） | ✅ P1 / ✅ P2 / ✅ P2.1 |
| [`doc/editor/`](doc/editor/数据与存档修改器规划.md) | 数据 / 存档修改器的可行性排序与分阶段计划 | 📝 规划 |
| `shim/` `build/` | DirectDraw 探针（✅ P1）/ 假 DirectDraw 代理（✅ P2，`shim\proxy\ddraw-proxy.c`）/ 逻辑层 hook 模块（✅ P2.1 M1–M3b，`shim\hook\*.c`）；`build-probe.bat` ✅ / `build-proxy.bat` ✅ / `build-hook.bat` ✅ | ✅ 主链路可用 |
| `editor/` `bin/` | 编辑器工程、运行时产物（预留） | ⬜ 预留 |
| [`dist/`](dist/README.md) | 便携包与发布（预留） | ⬜ 预留 |
| `out/` | 本地运行目录：只保留游戏副本 `out/game`（第三方版权，不入库）；派生容器 / 证据 / 临时文件可再生成、已清理（见 [`out/README.md`](out/README.md)） | 本地 |

## 3. 技术栈

| 层 | 选型 | 版本 / 事实 | 用途 |
|---|---|---|---|
| 目标程序 | `Tgs.exe`（PE32 / i386） | MSVC + 静态 CRT、未加壳、1999-05-08 构建；368,640 B；SHA-256 `79A76037…B309F`；DirectDraw4（独占全屏 16bpp）/ DirectInput / MCI / GDI | 被改造对象，**文件不改** |
| 中间层（呈现层） | C99 / Win32 | `shim/proxy/ddraw-proxy.c`，2,294 行 / 97 KB；app-local `ddraw.dll` 假 `IDirectDraw4` 等 vtable；运行时转发真实 `SysWOW64\ddraw.dll` | 接管 DirectDraw；16bpp RGB555 内存面 + DIB 上屏；窗口/光标/消息子类 |
| 逻辑层 hook | C99 / Win32 | `shim/hook/tgs-hook.c` 470 行 + `tgs-hooks.c` 250 行 → `bin/tgs-hook.dll`（导出 `TgsHook_Init`/`TgsIatHook`/`TgsInlinePatch`/`TgsVtableHook`/`TgsLog`） | 目标指纹校验、IAT/inline/vtable hook 引擎、分辨率策略（M2）、选中框补丁（M3） |
| 编译器 | MinGW-w64 gcc | 10.4.0，`i686-msvcrt-posix-dwarf`（`REA\tools\mingw\mingw32\bin\gcc.exe`） | 构建 32 位 DLL（MinGW CRT 适配 Win10/11；Win9x 不适用） |
| 构建 | Windows 批处理 | `build\build-proxy.bat` / `build\build-hook.bat` / `build\build-probe.bat` | 无工程文件、无 CI；脚本可重复构建 `bin\*.dll` |
| 测试 / 自动化 | Windows PowerShell | 5.1；脚本一律 UTF-8 **带 BOM**；`tools\hook-smoke.ps1`（正/反向验收）、`tools\start-game.ps1`（部署/启动/截图/回滚）、`tools\observe-game.ps1`、`tools\mfm-tool.ps1` | 验收、启动、容器工具 |
| 界面自动化 | C# `Add-Type` + Win32 API | user32：`SetThreadDpiAwarenessContext(-4)`（避 DPI 虚拟化坐标错位）、`SetCursorPos`/`mouse_event`、`BitBlt` 截图 | 自动进关、点击选中、截图取证 |
| 运行时观察 | Frida（经 REA MCP `frida` provider） | `Interceptor.attach`、内存读写、`File.write` 导出 | 抓选中框绘制调用链、A/B 验证加载模式 |
| 硬件写断点 | 自实现 VEH + `Dr0..Dr3` | `SetThreadContext`（本目标 Frida 无 `Thread.setHardwareWatchpoint`） | 定位“直接写表面内存”的代码地址 |
| 逆向分析 | REA MCP：Ghidra + IDA | Ghidra 12.1.4（主）；IDA Professional 9.4 SP1 headless（辅，`provider=ida`，专补 Ghidra 函数空洞）；objdump（MinGW binutils）做指令级核对 | 反编译 / xref / 字节取证的权威来源 |
| 文档 | Markdown | UTF-8 BOM；唯一权威报告 `doc/reverse/core/世纪战略-分析报告.md` v1.5；分层文档 `doc/shim/*`；证据 `doc/shim/evidence/*` | 结论分级 `[观察]` / `[推断]` / `[未知]` |

> 关键运行机制：Windows 优先从**游戏目录**加载 `ddraw.dll`，所以中间层无需注册表/COM 劫持；代理在 `DllMain` 里 `LoadLibrary` 逻辑层 `tgs-hook.dll` 并调用 `TgsHook_Init()`，两层即可协同（呈现层管“画出来”，逻辑层管“游戏自己画错”）。

## 4. 仓库不含什么

- **游戏本体**：`Tgs.exe`、`data1.mfm`、`tgs.avi`、`TGS_Creater.avi`、`TgsUnit.ren`、`Mission/`、`Standard/`、`Save/`、`Sound/` 等全部由使用者自备（第三方版权），放 `out/game/`，被 `.gitignore` 忽略。
- **大体积派生物**：`data1.mod.mfm` / `data1.replace-test.mfm`（各 56,326,969 B，哈希相同）已随迁移放到 `out/mfm/`（不入库），可用 `mfm-tool.ps1` 从原版 `data1.mfm` 逐字节重建，哈希见 [`doc/reverse/README.md`](doc/reverse/README.md) §3。
- **构建产物 / 运行日志 / 发布 zip**：均由脚本重新生成，不入库。

## 5. 快速开始

### 5.0 在 Win11 上直接玩（P2 中间层）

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
> 16:9 上限受桌面窗口尺寸限制：本机（3838×1920 桌面）完整可见最大 3360×1890，更大尺寸会被
> Windows 裁剪导致画面错位；实测矩阵见 [`doc/shim/evidence/res16x9-matrix.txt`](doc/shim/evidence/res16x9-matrix.txt)。
>
> **片头**：默认**正常播放**片头 AVI（不发送 ESC）；自动化或调试需要跳过时加 `-SkipIntro`。
>
> **本地运行目录**：`tools\start-game.ps1` 会读取游戏目录里 `user.dat` 记录的安装路径（本测试副本是 `C:\TgsFinal`），启动时创建目录联接（junction）`C:\TgsFinal` → `out\game`，**游戏退出后自动移除该联接**（默认行为；只删“指向本游戏目录的 junction”，不动真实目录；`-KeepJunction` 可保留）。**该联接不是必需的**：2026-11-30 A/B 实测删掉联接后从 `out\game` 直接启动，读档列表（3 条）与独立战场列表（7 个战役）仍正常（详见 [`doc/shim/evidence/P2-junction-ab.txt`](doc/shim/evidence/P2-junction-ab.txt)）。
>
> **运行产物**：`out\tmp` / `out\p1` / `out\p2` / `out\mfm` / `out\logs` 都是可再生成的本地运行产物（已清理并在 `.gitignore` 中显式忽略）；游戏本体放 `out\game`（不入库）。

### 5.1 `data1.mfm` 容器工具

```powershell
# 0) 准备原版游戏（示例：复制到仓库的 out\game\）
#    out\game\ 需要包含 Tgs.exe、data1.mfm、TgsUnit.ren、Mission\、Standard\、Save\、Sound\

# 1) 校验容器（只读）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action verify -Mfm out\game\data1.mfm
#    期望输出：VERDICT: OK  (files 658, sum(len) 56321686)

# 2) 列出成员（可导 CSV）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action list -Mfm out\game\data1.mfm -Csv out\tmp\data1-files.csv

# 3) 导出并解压一个 .pak（RLE→BMP）
#    注意：extract / replace 的输出按「当前工作目录」拼接，建议先 cd 到 out\tmp
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action extract -Mfm out\game\data1.mfm -Path /SystemPak/Cursor.pak -File cursor.bmp

# 4) 替换一个 .pak 并输出新容器（不覆盖原文件）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action replace -Mfm out\game\data1.mfm -Path /SystemPak/Cursor.pak -File cursor.bmp -Out data1.mod.mfm
```

> ⚠️ 本机执行策略禁止直接双击 / 直接运行 `.ps1`，必须按上面 `powershell -NoProfile -ExecutionPolicy Bypass -File ...` 调用。
> 工具脚本是 **UTF-8 带 BOM**（PowerShell 5.1 无 BOM 会按 ANSI 读，中文注释直接引发语法错误）；修改后必须保留 BOM。

### 5.2 P1 复现（不修改原版游戏）

```powershell
# 1) DirectDraw 能力探针（不运行游戏）
build\build-probe.bat
shim\probe\probe.exe > out\p1\probe.stdout.txt 2>&1

# 2) 原版启动观察：显示窗口/对话框/退出码；-AutoOk 自动点掉错误对话框
powershell -NoProfile -ExecutionPolicy Bypass -File tools\observe-game.ps1 -Seconds 20 -AutoOk

# 3) 窗口模式补丁实验（只读副本，原版不动）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-windowed-test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\observe-game.ps1 -Seconds 15 -Exe (Join-Path $PWD 'out\p1\Tgs-windowed-test.exe')
```

## 6. 路线图

| 阶段 | 目标 | 验收标准 | 状态 |
|---|---|---|---|
| **P0** | 仓库骨架 + 逆向资料迁移 | 资料哈希与源目录一致、`mfm-tool` 往返可复现 | ✅ 2026-11-28 |
| **P1** | Win11 兼容性实测 | DirectDraw 能力探针输出；定位原版启动的第一处失败调用 | ✅ 2026-11-28：`SetDisplayMode` 全模式 `DDERR_UNSUPPORTED`；第一处失败 = 独占全屏 `SetDisplayMode(桌面宽高, 16bpp)`；见 [`P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md) |
| **P2** | Win11 中间层（DirectDraw 替身，**16bpp**） | 原版启动 → 片头 → 主菜单 → 读档 / 新游戏进关卡可玩；`Tgs.exe` 哈希不变 | ✅ 2026-11-29：app-local `ddraw.dll` 中间层达成启动 → 跳片头 → 标题 → 进关卡；详见 [`P2-中间层原型.md`](doc/shim/P2-中间层原型.md) |
| **P2.1** | 游戏逻辑层 hook 模块（注入/hook 架构） | 目标校验 + hook 引擎自检 + 示范链式 hook 全 PASS；游戏行为不变；`tools\hook-smoke.ps1` 可复现 | ✅ M1 完成（2026-11-29）；✅ M2 分辨率（16:9/4:3 实测）；✅ M3 选中框（PAKB 555 变体损坏 → 启动时选 565 半）；✅ M3b 地图栅格（CellFrame 同源修复，细黑六角网格恢复）；见 [`P2.1-hook模块.md`](doc/shim/P2.1-hook模块.md) |
| **P3** | 数据格式与工具 | `.pa1`(PAKB) / `.ren` / `.mis` / `.Tgs` 各有字段表 + 解析脚本 + 无损往返 | ⬜ 未开始 |
| **P4** | 数据 / 存档修改器 | 读改写出原版可接受的文件（存档需先确认校验和结论）；写盘全流程可回滚 | ⬜ 未开始 |

**不做**：不重写游戏引擎、不逐函数还原源码、不做 Win9x 兼容、不打包 / 分发游戏本体。

## 7. 目录结构

```
ShiJiZhanLue-Win11-Toolkit\
├─ README.md                    本文件
├─ LICENSE                      MIT（仅覆盖本仓库的文档与代码，不含游戏本体）
├─ doc\
│  ├─ reverse\                  逆向资料（迁自 世纪战略-Re；见其 README）
│  │  ├─ README.md              迁移清单 / SHA-256 / 校验记录
│  │  ├─ core\                  唯一权威分析报告（v1.5，含附录 B Win11 实测、§12.9 根因定案）
│  │  ├─ topics\                专题报告（图形初始化链）
│  │  └─ evidence\              data1.mfm 成员清单 CSV + Cursor.bmp 样本
│  ├─ shim\                     P1 兼容性实测（+ evidence\）、P2 中间层（呈现层）、P2.1 逻辑层 hook（M1–M3b）、中间层路线
│  └─ editor\                   数据 / 存档修改器规划
├─ tools\                       mfm-tool / observe-game / make-windowed-test / hook-smoke / start-game
├─ shim\                        中间层（probe\probe.c ✅ P1；proxy\ddraw-proxy.c ✅ P2；hook\*.c ✅ P2.1 M1–M3b）
├─ editor\                      编辑器工程（预留，P4）
├─ build\                       构建脚本（build-probe.bat ✅；build-proxy.bat ✅；build-hook.bat ✅）
├─ bin\                         运行时产物（ddraw.dll / tgs-hook.dll，可重建）
├─ dist\                        便携包与发布（预留）
└─ out\                         本地运行目录（仅游戏副本 out\game；其余可再生成/已清理）
```

与参考仓库 `..\..\ShuiHu\ShuiHu-Win11-Layer\` 的结构对应：

| 参考仓库 | 本仓库 | 状态 |
|---|---|---|
| `shim\`（中间层 C 源码） | `shim\` | ✅ probe（P1）+ proxy（P2）+ hook（P2.1 M1–M3b）；呈现层 / 逻辑层分层 |
| `editor\`（net48 + WPF 编辑器） | `editor\` | ⬜ 预留（P4） |
| `doc\shim\` / `doc\editor\` | 同 | ✅ P1/P2/P2.1 实测与实现；编辑器规划 |
| `doc\reverse\{core,topics,evidence}\` | 同 | ✅ 报告 v1.5 + 专题 1 份 + 迁移证据 2 个 |
| `tools\` | `tools\` | ✅ `mfm-tool` / `observe-game` / `make-windowed-test` / `hook-smoke` / `start-game` 可用 |
| `build\` `bin\` `dist\` `out\` | 同 | ✅ `build-probe` / `build-proxy` / `build-hook`；`dist` 预留 / `out` 本地 |
| `README.md` `.gitignore` `.gitattributes` `LICENSE` | 同 | ✅ |

## 8. 参考文献（同机先例）

- `..\..\ShuiHu\ShuiHu-Win11-Layer\` —— 同机《水浒传之梁山好汉》的 Win11 中间层 + 数据 / 存档编辑器，已发布多个版本。**本仓库的目录结构、中间层实现路线、写盘安全流程均参考它**；其中的 `doc\shim\中间层说明.md`、`shim\shim.c`、`doc\editor\` 是后续 P1–P4 的直接参考实现。

## 9. 版权说明

- 本仓库的**文档与自写代码**：MIT，见 [LICENSE](LICENSE)。
- 《世纪战略》游戏本体（`Tgs.exe`、`data1.mfm`、视频、音乐、任务、存档等）版权归原权利方所有；本仓库**不包含**也不分发这些文件，使用者需自备合法副本。
