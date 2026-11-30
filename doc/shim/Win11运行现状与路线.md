# Win11 运行现状与中间层路线

| 项 | 值 |
|---|---|
| 状态 | **P1 已完成（2026-11-28）；P2 已完成（2026-11-29：启动 → 跳片头 → 标题 → 进关卡）；P2.1 逻辑层 hook 已完成（M1–M3b，2026-11-30：M2 分辨率 + M3 选中框 + M3b 地图栅格）** |
| 更新 | 2026-11-30 |
| 依据 | [`P1-兼容性实测.md`](P1-兼容性实测.md)（实测证据）；[`../reverse/core/世纪战略-分析报告.md`](../reverse/core/世纪战略-分析报告.md) 附录 B；同机先例 `..\..\..\..\ShuiHu\ShuiHu-Win11-Layer\` |
| 对应路线 | P1 ✅ → P2 ✅ → P2.1 ✅ M1–M3b，见仓库 [`README.md`](../../README.md) §5 |

## 0. 一句话结论（P1 实测）

**Win11 本机 `IDirectDraw::SetDisplayMode` 对全部候选模式（8/16/24/32bpp）一律返回 `0x80004001 DDERR_UNSUPPORTED`。** 原版 `Tgs.exe` 在图形初始化时调用 `SetDisplayMode(GetSystemMetrics 宽高, 16bpp, 0, 0)`（独占全屏），收到失败后弹出 `SetDisplayMode fail` 并**干净退出（退出码 0）**，不是崩溃。因此中间层必须：

1. 接管 `IID_IDirectDraw4`；
2. 让 `SetCooperativeLevel` / `SetDisplayMode` **假成功**；
3. 按 **16bpp（RGB565）** 提供主表面/离屏表面，并在呈现时转 32bpp。

> 注意：旧假设「与《水浒传》一样是 8bpp + 调色板」**已被实测推翻**——本作请求 **16bpp**。

## 1. P1 实测结论（2026-11-28）

### 1.1 DirectDraw 能力探针 `[观察]`

`shim\probe\probe.exe` 在 Win11（VMware SVGA 3D，桌面 3838×1920 @32bpp）实测：

| 能力 | 结果 |
|---|---|
| `DirectDrawCreate(NULL)` | `DD_OK` |
| `QueryInterface(IDirectDraw2)` / `(IDirectDraw4)` | 均 `DD_OK` |
| `EnumDisplayModes` | `DD_OK`；87 模式（8bpp 29 / 16bpp 29 / 32bpp 29） |
| `SetCooperativeLevel(EXCLUSIVE｜FULLSCREEN)` | `DD_OK` |
| `SetDisplayMode` 任意模式（8/16/24/32bpp） | **全部 `DDERR_UNSUPPORTED`** |
| `SetCooperativeLevel(NORMAL)` + `CreateSurface(PRIMARY)` | `DD_OK`，`3838×1920 32bpp` |
| `CreateSurface(640×480×8 OFFSCREEN)` + `Lock` | `DD_OK`，`pitch=640` |
| `CreatePalette` / `SetEntries` | `DD_OK` |

### 1.2 原版运行 `[观察]`

`tools\observe-game.ps1 -Seconds 20 -AutoOk`（未修改 Tgs.exe）：

| 项 | 观察 |
|---|---|
| 窗口 | 顶层类 `Tgs`（`WS_POPUP`，`0,0,3838,1920`）+ 子窗类 `MapWindowClass` |
| 对话框 | `#32770`，标题 `Tgs`，正文 **`SetDisplayMode fail`**，按钮「确定」 |
| 退出 | 点确定后 **1.08 s 内退出，退出码 0**；无事件日志、无崩溃 |
| 文件 | 游戏目录 49 个文件前后 **0 变化**；`HKCU\Software\TGS` 前后都不存在 |

### 1.3 静态定位（图形初始化链）

完整专题见 [`../reverse/topics/世纪战略-图形初始化链.md`](../reverse/topics/世纪战略-图形初始化链.md)。摘要：

```
FUN_0043c9d0（WinMain）
  → 宽高 = GetSystemMetrics(SM_CXSCREEN/SM_CYSCREEN)
  → FUN_00418b60() 读 TgsUnit.ren
  → FUN_0043c230 图形初始化
       DirectDrawCreate(0,&dd,0)                 // VA 0x43C433
       dd->QueryInterface(IID_IDirectDraw4)      // GUID @0x44A920；VA 0x43C476
       if (DAT_00601418 == 0) {                  // 独占全屏（默认）
         SetCooperativeLevel(hwnd, 0x11)         // VA 0x43C4A1
         SetDisplayMode(宽, 高, 0x10, 0, 0)      // VA 0x43C4D4 ← 第一处失败
         → 失败：MessageBox("SetDisplayMode fail" @0x454B84) → DestroyWindow → return 0
       } else {                                  // 窗口分支
         SetCooperativeLevel(hwnd, 8)            // DDSCL_NORMAL，跳过 SetDisplayMode
       }
```

- 请求的位深是 **`0x10` = 16bpp**；宽高来自 `GetSystemMetrics`（本机 DPI 虚拟化下 3070×1536）。
- 其它两处 `DirectDrawCreate`：`0x43D432`（`FUN_0043d3a0`）、`0x43DA09`（`FUN_0043d980`），疑似 AVI 路径，未分析 `[未知]`。
- 窗口模式开关 `DAT_00601418`（`0x601418`）写点未找到（U15）。

### 1.4 窗口模式补丁实验 `[观察]`

在只读副本上把 VA `0x43C48A` 的 `JZ`→`JNZ`（文件偏移 `0x3C48A`），强制走 `DDSCL_NORMAL` 分支：

- 跳过 `SetDisplayMode`，但随后弹出 **`DirectDraw Init FAILED`**，仍未进入主菜单；干净退出；文件 0 变化。
- **结论：窗口模式补丁不是完整解法**，中间层仍必需（具体失败调用 U16，需 P2 日志 shim）。

## 2. 已有静态证据（导入表，报告 §2.4）`[观察]`

| 导入 DLL | 函数数 | 关键 API / 结论 |
|---|---|---|
| `KERNEL32.dll` | 76 | 文件/内存管理、代码页 |
| `USER32.dll` | 31 | 经典消息循环 + 自绘窗口 |
| `GDI32.dll` | 18 | `SetDIBitsToDevice`、`GetPixel/SetPixel`、`TextOutA` → 软件绘制 |
| `DDRAW.dll` | **1** | `DirectDrawCreate`（其余调用走 COM vtable，静态导入不可见） |
| `WINMM.dll` | 14 | `mmio*`、`mciSendCommandA`（AVI）、`aux*`（音量） |
| `DSOUND.dll` | **1** | ordinal 1（DirectSoundCreate） |

否定证据：无 `WS2_32`/`WININET`（不联网）、无 `D3D8/9`（纯 2D）、无 `MSVCRT`（静态 CRT）；未加壳（熵 6.24）。

## 3. P1 验收（已完成）

| 验收项 | 状态 | 证据 |
|---|---|---|
| DirectDraw 探针输出 8bpp / `SetDisplayMode` 结果 | ✅ | [`P1-兼容性实测.md`](P1-兼容性实测.md) §1、`doc\shim\evidence\P1-probe-stdout.txt` |
| 定位原版启动第一处失败调用 | ✅ | **`IDirectDraw4::SetDisplayMode(宽,高,16bpp)` @ VA `0x43C4D4`**；运行时 `SetDisplayMode fail` 对话框互证 |
| 记录失败后的行为（崩溃？回退？） | ✅ | 弹窗等待确认 → 1.08s 内退出码 0；无崩溃、无文件变化、无注册表写入 |
| 记录对 P2 的硬要求 | ✅ | 本文件 §4（16bpp，不是 8bpp） |

## 4. P2：中间层方案（已实现，2026-11-29）

> **现行状态（2026-11-29）**：实际实现走 **app-local `ddraw.dll` 直接接管导入**（COM CLSID 劫持对本作无效，下面 §4.1 的注册表计划已被取代，仅作 P1 时期历史参考）；原版已可启动并进入关卡，现状见 [`P2-中间层原型.md`](P2-中间层原型.md)。2026-11-29 新增游戏逻辑层 hook 模块（注入/hook 架构，M1 骨架），见 [`P2.1-hook模块.md`](P2.1-hook模块.md)。

> 参考同机已发布的 `..\..\..\..\ShuiHu\ShuiHu-Win11-Layer\shim\shim.c` 的 **COM 层注入/窗口子类化/输入转发**框架；但**表面格式与位深必须按本作改写为 16bpp**。

### 4.1 注入方式

- `HKCU\Software\Classes\**Wow6432Node**\CLSID\{D7B70EE0-4340-11CF-B063-0020AFC2CD35}\InprocServer32` → `bin\TgsDDraw.dll`（`ThreadingModel=Both`）；
- **只写 32 位注册表视图**；DLL 按 exe 白名单（`Tgs.exe`）生效，其它进程转发 `system32\ddraw.dll`；
- 启动脚本临时注册、退出后清理（`tools\start-game.ps1`）。

### 4.2 必须实现的行为（依据 P1）

| # | 需求 | 说明 |
|---|---|---|
| 1 | `DirectDrawCreate` + `IID_IDirectDraw4` | 游戏直接 `QueryInterface(IDirectDraw4)`（GUID @0x44A920） |
| 2 | `SetCooperativeLevel` 假成功 | `EXCLUSIVE｜FULLSCREEN(0x11)` 与 `NORMAL(8)` 都返回 `DD_OK`；记录游戏窗口句柄 |
| 3 | `SetDisplayMode` 假成功 | 返回 `DD_OK` 并记录请求的 `宽×高×16bpp`（不要真切换桌面模式） |
| 4 | 主表面 = **16bpp RGB565** | `CreateSurface(PRIMARY)` 返回自管 16bpp 内存面；`Lock` 给出正确 pitch；`Unlock` 时 565→32bpp 呈现 |
| 5 | 离屏表面 | 支持 `DDSCAPS_OFFSCREENPLAIN｜DDSCAPS_SYSTEMMEMORY`（16bpp）的 `Lock/Unlock` |
| 6 | 次要调用 | `CreateClipper`/`SetHWnd`/`SetClipper`/`GetCaps`/`RestoreDisplayMode` 等返回成功或合理默认 |
| 7 | 呈现 | 游戏窗口子类化（`WM_PAINT`/`WM_PRINTCLIENT`），整数倍缩放 + DPI 处理（具体缩放策略待 P2 实测） |
| 8 | AVI/音频 | 先不拦截；`mciSendCommandA` / `DirectSoundCreate` 行为待观察（U4/U5） |

### 4.3 P2 第一步：日志 shim（先观测，后实现）

在实现假表面之前，先做一个**只记录不改变行为**的 ddraw 代理（白名单注入），记录：

- `DirectDrawCreate` / `QueryInterface` 的 IID；
- `SetCooperativeLevel` / `SetDisplayMode` 参数与返回值；
- `CreateSurface` 的 `DDSURFACEDESC`（caps/宽高/像素格式）、`Lock` 的 `lPitch`/像素格式、`Unlock` 时机；
- 窗口分支下 `DirectDraw Init FAILED` 的**具体失败调用**（U16）。

**验收**：日志能完整解释原版初始化链每一个 DirectDraw 调用的参数与结果，作为实现假表面的规格。

### 4.4 P2 验收标准

1. 原版启动 → 片头（若存在）→ 主菜单 → 读档进关卡，连续 5 分钟不崩；
2. 画面 16bpp 颜色正确（565 解码正确），鼠标可用；
3. 原版游戏目录运行前后 SHA-256 **零变化**；
4. 注册表写入可被 `uninstall` 完整回滚（回读校验）；
5. 探针与日志能解释「为什么需要中间层」（保留证据）。

### 4.5 交付物

| 文件 | 说明 |
|---|---|
| `shim\shim.c` | 中间层源码（暂定名；输出 `bin\TgsDDraw.dll`） |
| `shim\probe\probe.c` | ✅ 已完成（P1） |
| `build\build-shim.bat` / `build\build-probe.bat` | 构建脚本（probe 已可用） |
| `bin\tgs-shim.ini` | 白名单 / 缩放 / 音频 / 日志开关 |
| `tools\start-game.ps1` | 临时注册 → 启动游戏 → 退出清理 |

## 5. 未知项清单

| ID | 未知 | 状态 |
|---|---|---|
| S-U1 | 游戏实际请求的分辨率与位深 | ✅ **已答**：`GetSystemMetrics` 宽高 × **16bpp**，独占全屏（VA 0x43C4D4） |
| S-U2 | 使用的 DirectDraw 接口版本 | ✅ **已答**：`IID_IDirectDraw4`（GUID @0x44A920） |
| S-U3 | 输入链路（窗口消息 / 键盘状态轮询） | ⬜ 未到；导入表无 DirectInput，`[推断]`为消息+键盘状态轮询 |
| S-U4 | AVI 播放是否切独占模式 | ⬜ 未到；另两处 `DirectDrawCreate`（0x43D432/0x43DA09）疑似相关 |
| S-U5 | `DirectSoundCreate` 失败是否阻断启动 | ⬜ 未到 |
| S-U6 | 游戏对 `SetDisplayMode` 失败的处理 | ✅ **已答**：弹 `SetDisplayMode fail`，点确定后退出码 0，无崩溃/无落盘 |
| S-U7 | 窗口分支下 `DirectDraw Init FAILED` 的具体调用 | ⬜ 未解（U16，P2 日志 shim 第一目标） |
| S-U8 | 窗口模式开关 `DAT_00601418` 的来源 | ⬜ 未解（U15） |
| S-U9 | 物理机（非 VMware）上 `SetDisplayMode` 行为 | ⬜ 未验证；本机全部失败是实测事实 |

## 6. 不做

- 不 patch / 修改原版 `Tgs.exe`（P1 的窗口补丁只在 `out\p1\` 的只读副本上做实验）；
- 不重写游戏引擎、不做源码级重实现；
- 不做 Win9x 兼容链；
- 不在仓库内分发游戏本体、视频、音乐。
