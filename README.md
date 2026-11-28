# 世纪战略（TGS）Win11 工具包

《世纪战略》（1999 年 2D 回合制战略游戏，主程序 `Tgs.exe`）的 **Win11 运行中间层**与**数据 / 存档工具**仓库。
目标：让原版游戏在 Windows 11 上直接跑起来（**不改 EXE、不重写引擎**），并逐步提供 `data1.mfm` / `.mis` / `.ren` / `.Tgs` 等数据的读取与修改工具。

> **当前状态（2026-11-28）：P0 资料迁移完成；P1 Win11 兼容性实测完成；P2 中间层原型进行中；Win11 不能运行的原因已定案（报告 v1.5 §12.9）。**
>
> - ✅ **P0**：静态逆向分析（[`doc/reverse/core/世纪战略-分析报告.md`](doc/reverse/core/世纪战略-分析报告.md)，v1.5）；`data1.mfm` 容器工具 [`tools/mfm-tool.ps1`](tools/mfm-tool.ps1)（list / verify / extract / replace，本仓库已实测往返一致）。
> - ✅ **P1**：见 [`doc/shim/P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md)。结论：Win11 本机 `SetDisplayMode` 对 **8/16/24/32bpp 全部**返回 `DDERR_UNSUPPORTED`；原版请求 **16bpp 独占全屏**，失败后弹 `SetDisplayMode fail` 并**干净退出（退出码 0）**；**窗口模式补丁不足以绕过，中间层必需**。
> - 🔶 **P2 原型**：见 [`doc/shim/P2-中间层原型.md`](doc/shim/P2-中间层原型.md)。app-local `ddraw.dll` 假 `IDirectDraw4` 已让原版通过图形初始化、播放 90 s 片头 AVI、进入渲染循环（18,970 次 `BltFast` / 4,440 帧上屏）；203 s 自动退出待查。
> - ⬜ **未实现**：`.mis` / `.ren` / `.Tgs` 解析（P3）、数据 / 存档修改器（P4）。
> - 路线见 [§5](#5-路线图)；Win11 侧现状与根因见 [`doc/shim/Win11运行现状与路线.md`](doc/shim/Win11运行现状与路线.md)。

---

## 1. 已有分析结论（摘要）

完整内容与证据等级见 [`doc/reverse/core/世纪战略-分析报告.md`](doc/reverse/core/世纪战略-分析报告.md)（v1.5）。四条对后续工作最关键的事实：

| # | 结论 | 证据等级 |
|---|---|---|
| 1 | `Tgs.exe` 是 **1999-05-08 构建**的 PE32 / i386 程序，MSVC + **静态 CRT**、**未加壳**（熵 6.24）、无 .NET / 无网络 / 纯 2D。SHA-256 `79A76037…B309F`，368,640 B。 | [观察] 报告 §2 |
| 2 | 资源高度外置：`data1.mfm` 是**未压缩的自定义容器**（658 个成员：580 个 `.pa1`、76 个 `.pak`、2 个 `.bmp`）；`.pak` = 24 字节头 + **RLE 压缩的 BMP**，解压 / 重压 / 回写往返已验证。 | [观察] 报告 §11 |
| 3 | 真正的瓶颈是**工程量而非工具**：约 900–1,500 个无符号函数；按模块重写或数据层修改才是高性价比路径。 | [推断] 报告 §5 |
| 4 | **Win11 不能运行的原因已定案**：`IDirectDraw::SetDisplayMode` 任意模式均 `DDERR_UNSUPPORTED`；原版请求 **16bpp** 独占全屏，失败后弹 `SetDisplayMode fail` → 退出码 0；窗口模式补丁不足，必须进程内 DirectDraw 中间层（P2 假 ddraw 已过图形初始化+片头 AVI 作为反证）。 | [观察] 报告 §12.9、[`doc/shim/P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md)、[`doc/shim/P2-中间层原型.md`](doc/shim/P2-中间层原型.md) |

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
| [`doc/shim/`](doc/shim/Win11运行现状与路线.md) | P1 兼容性实测（含证据）；P2 中间层原型（假 DirectDraw 已过片头）；Win11 不能运行原因定案（报告 §12.9） | ✅ P1 / 🔶 P2 |
| [`doc/editor/`](doc/editor/数据与存档修改器规划.md) | 数据 / 存档修改器的可行性排序与分阶段计划 | 📝 规划 |
| `shim/` `build/` | DirectDraw 探针（✅ P1）/ 假 DirectDraw 代理原型（✅ P2，`shim\proxy\ddraw-proxy.c`）；`build-probe.bat` ✅ / `build-proxy.bat` ✅ / 正式中间层构建 ⬜ | 部分实现 |
| `editor/` `bin/` | 编辑器工程、运行时产物（预留） | ⬜ 预留 |
| [`dist/`](dist/README.md) | 便携包与发布（预留） | ⬜ 预留 |
| `out/` | 本地运行目录：游戏副本、派生容器、P1 证据、临时文件（绝大部分不入库，见 [`out/README.md`](out/README.md)） | 本地 |

## 3. 仓库不含什么

- **游戏本体**：`Tgs.exe`、`data1.mfm`、`tgs.avi`、`TGS_Creater.avi`、`TgsUnit.ren`、`Mission/`、`Standard/`、`Save/`、`Sound/` 等全部由使用者自备（第三方版权），放 `out/game/`，被 `.gitignore` 忽略。
- **大体积派生物**：`data1.mod.mfm` / `data1.replace-test.mfm`（各 56,326,969 B，哈希相同）已随迁移放到 `out/mfm/`（不入库），可用 `mfm-tool.ps1` 从原版 `data1.mfm` 逐字节重建，哈希见 [`doc/reverse/README.md`](doc/reverse/README.md) §3。
- **构建产物 / 运行日志 / 发布 zip**：均由脚本重新生成，不入库。

## 4. 快速开始（当前唯一可用的功能：`data1.mfm` 工具）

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

### 4.1 P1 复现（不修改原版游戏）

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

## 5. 路线图

| 阶段 | 目标 | 验收标准 | 状态 |
|---|---|---|---|
| **P0** | 仓库骨架 + 逆向资料迁移 | 资料哈希与源目录一致、`mfm-tool` 往返可复现 | ✅ 2026-11-28 |
| **P1** | Win11 兼容性实测 | DirectDraw 能力探针输出；定位原版启动的第一处失败调用 | ✅ 2026-11-28：`SetDisplayMode` 全模式 `DDERR_UNSUPPORTED`；第一处失败 = 独占全屏 `SetDisplayMode(桌面宽高, 16bpp)`；见 [`P1-兼容性实测.md`](doc/shim/P1-兼容性实测.md) |
| **P2** | Win11 中间层（DirectDraw 替身，**16bpp**） | 原版启动 → 片头 → 主菜单 → 读档进关卡连续 5 分钟不崩；原游戏目录 SHA-256 零变化；注册表可回滚 | 🔶 原型进行中：假 `IDirectDraw4` 已过图形初始化 + 90 s 片头 AVI、进入渲染循环；203 s 自动退出待查（[`P2-中间层原型.md`](doc/shim/P2-中间层原型.md)） |
| **P3** | 数据格式与工具 | `.pa1`(PAKB) / `.ren` / `.mis` / `.Tgs` 各有字段表 + 解析脚本 + 无损往返 | ⬜ 未开始 |
| **P4** | 数据 / 存档修改器 | 读改写出原版可接受的文件（存档需先确认校验和结论）；写盘全流程可回滚 | ⬜ 未开始 |

**不做**：不重写游戏引擎、不逐函数还原源码、不做 Win9x 兼容、不打包 / 分发游戏本体。

## 6. 目录结构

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
│  ├─ shim\                     P1 兼容性实测（+ evidence\）、P2 中间层原型、中间层路线
│  └─ editor\                   数据 / 存档修改器规划
├─ tools\                       mfm-tool / observe-game / make-windowed-test
├─ shim\                        中间层（probe\probe.c ✅ P1；proxy\ddraw-proxy.c ✅ P2 原型）
├─ editor\                      编辑器工程（预留，P4）
├─ build\                       构建脚本（build-probe.bat ✅；其余预留）
├─ bin\                         运行时产物 / 配置（预留）
├─ dist\                        便携包与发布（预留）
└─ out\                         本地运行目录（游戏副本 / 派生容器 / P1 证据 / 临时文件）
```

与参考仓库 `..\..\ShuiHu\ShuiHu-Win11-Layer\` 的结构对应：

| 参考仓库 | 本仓库 | 状态 |
|---|---|---|
| `shim\`（中间层 C 源码） | `shim\` | 🔶 `probe\probe.c`（P1）+ `proxy\ddraw-proxy.c`（P2 原型）已实现；正式中间层待整合 |
| `editor\`（net48 + WPF 编辑器） | `editor\` | ⬜ 预留（P4） |
| `doc\shim\` / `doc\editor\` | 同 | ✅ P1/P2 实测与原型；编辑器规划 |
| `doc\reverse\{core,topics,evidence}\` | 同 | ✅ 报告 v1.5 + 专题 1 份 + 迁移证据 2 个 |
| `tools\` | `tools\` | ✅ `mfm-tool` / `observe-game` / `make-windowed-test` 可用 |
| `build\` `bin\` `dist\` `out\` | 同 | 🔶 `build-probe.bat` / `build-proxy.bat` 可用；其余预留 / 本地 |
| `README.md` `.gitignore` `.gitattributes` `LICENSE` | 同 | ✅ |

## 7. 参考文献（同机先例）

- `..\..\ShuiHu\ShuiHu-Win11-Layer\` —— 同机《水浒传之梁山好汉》的 Win11 中间层 + 数据 / 存档编辑器，已发布多个版本。**本仓库的目录结构、中间层实现路线、写盘安全流程均参考它**；其中的 `doc\shim\中间层说明.md`、`shim\shim.c`、`doc\editor\` 是后续 P1–P4 的直接参考实现。

## 8. 版权说明

- 本仓库的**文档与自写代码**：MIT，见 [LICENSE](LICENSE)。
- 《世纪战略》游戏本体（`Tgs.exe`、`data1.mfm`、视频、音乐、任务、存档等）版权归原权利方所有；本仓库**不包含**也不分发这些文件，使用者需自备合法副本。
