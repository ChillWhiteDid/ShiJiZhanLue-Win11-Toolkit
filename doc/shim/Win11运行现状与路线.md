# Win11 运行现状与中间层路线

| 项 | 值 |
|---|---|
| 状态 | **规划中，尚未实现、尚未在 Win11 实测运行原版** |
| 更新 | 2026-11-28 |
| 依据 | [`../reverse/core/世纪战略-分析报告.md`](../reverse/core/世纪战略-分析报告.md)（v1.3）§2 / §11；同机先例 `..\..\..\..\ShuiHu\ShuiHu-Win11-Layer\` |
| 对应路线 | P1（实测）→ P2（中间层），见仓库 [`README.md`](../../README.md) §5 |

> **先说明边界**：截至 2026-11-28，原版 `Tgs.exe` 只在**静态分析**层被检查过，**没有在 Windows 11 上运行过**（历史上未获运行授权）。所以下文凡是「Win11 上会怎样」的内容一律是 `[推断]`，必须由 P1 的探针实测确认，不能当成结论引用。

## 0. 一句话

原版是 1999 年 MSVC + 静态 CRT 的 32 位 Win32 程序，图形走 **DirectDraw（仅 1 个导入 `DirectDrawCreate`）+ GDI 软件绘制**，视频走 MCI（`mciSendCommandA`），音效走 DirectSound（ordinal 1）。它与同机《水浒传之梁山好汉》高度同型；后者的 Win11 故障根因已实测为 **DirectDraw 8bpp 显示模式设不了**（`SetDisplayMode(640,480,8)` → `DDERR_UNSUPPORTED`），本作是否同一根因**待探针确认**。

## 1. 已有证据 `[观察]`（报告 §2.4 / §11）

| 导入 DLL | 函数数 | 关键 API / 结论 |
|---|---|---|
| `KERNEL32.dll` | 76 | `CreateFileA` / `ReadFile` / `WriteFile`、`GlobalAlloc`、`GetACP` |
| `USER32.dll` | 31 | `CreateWindowExA`、`GetMessageA` / `DispatchMessageA`、`DrawTextA` → 经典消息循环 + 自绘窗口 |
| `GDI32.dll` | 18 | `SetDIBitsToDevice`、`GetPixel` / `SetPixel`、`TextOutA` → 软件绘制调色板位图 |
| `DDRAW.dll` | **1** | `DirectDrawCreate`（其余 DirectDraw 调用走 COM vtable，静态导入表不可见） |
| `WINMM.dll` | 14 | `mmio*`（RIFF）、`mciSendCommandA`（播 AVI）、`aux*`（音量） |
| `DSOUND.dll` | **1** | ordinal `1`（通常对应 `DirectSoundCreate`） |

否定证据：**无** `WS2_32` / `WININET`（不联网）、**无** `D3D8/9`（纯 2D）、**无** `MSVCRT`（静态 CRT）。
程序**未加壳、未加密**（熵 6.24），改数据 / patch 代码都没有壳与签名障碍（报告 §2.6）。

## 2. 风险假设 `[推断]`（待实测）

| # | 假设 | 依据 | 若不成立的影响 |
|---|---|---|---|
| H1 | 游戏请求 **8bpp 调色板显示模式**（分辨率未知，常见 640×480） | 1999 年、GDI `SetDIBitsToDevice` + 索引色位图 | 若请求 16/32bpp，则 Win11 可能直接可跑，中间层只需缩放窗口 |
| H2 | Win11 上 `SetDisplayMode(..., 8bpp)` 返回失败（`DDERR_UNSUPPORTED`） | 同机《水浒传》实测 `0x80004001`；Win11 已不支持 8bpp 全屏模式 | 若返回成功，故障点可能在别处（CreateSurface / 调色板 / AVI 切模式） |
| H3 | 设模式失败后游戏没有健壮回退，会在首帧绘制处崩溃或不出帧 | 同机《水浒传》表现为 3–4 秒后空指针崩溃 | 若游戏有回退分支，可能表现为黑屏 / 窗口异常而非崩溃 |
| H4 | AVI 播放走 MCI，不依赖 DirectDraw 表面 | 导入表仅 `mciSendCommandA`，无 VfW/DS 视频接口 | 若 AVI 内部切独占模式，需在中间层接管窗口尺寸 / 模式切换 |
| H5 | 音效 `DSOUND.dll` ordinal 1 失败会阻断启动 | 未知 | 需在探针中记录 `DirectSoundCreate` 返回值与游戏容错行为 |

## 3. P1：兼容性实测方案（需运行授权；未授权前不执行）

### 3.1 DirectDraw 能力探针（不运行游戏，风险最低）

新建 `shim\probe\probe.c`，仿同机 `ShuiHu-Win11-Layer\shim\probe\probe.c`：

1. `DirectDrawCreate` → 记录返回值；
2. `QueryInterface` 依次尝试 `IDirectDraw` / `IDirectDraw2` / `IDirectDraw4`（确定游戏该用哪版 vtable）；
3. `SetDisplayMode(640,480,8)` → 记录 HRESULT；再试 16 / 32bpp 作对照；
4. `CreateSurface(PRIMARY)` → 记录 `ddpfPixelFormat` 与 `Lock` 返回的 `lPitch`；
5. 输出一张能力表（JSON / 控制台），作为 H1/H2 的判定证据。

**验收**：探针输出中能明确回答「Win11 上 8bpp 是否可用、主表面真实 pitch、像素格式」。

### 3.2 原版启动跟踪（需用户确认可运行游戏）

- 在中间层 DLL 的 `DllMain` 里按 exe 白名单记录：`DirectDrawCreate` / `SetDisplayMode` / `CreateSurface` / `SetEntries` / `mciSendCommandA` 的参数与返回值；
- 目标是定位**第一个失败调用 + 返回码**，而不是先猜。
- **验收**：日志给出失败调用链；原游戏目录 SHA-256 零变化（只读运行）。

## 4. P2：中间层方案（参考同机已验证实现）

> 以下细节多数来自 `ShuiHu-Win11-Layer\shim\shim.c` 的**实测经验**；对《世纪战略》是否逐条适用属 `[推断]`，以 P1 探针结果为准。

### 4.1 注入方式

- `HKCU\Software\Classes\**Wow6432Node**\CLSID\{D7B70EE0-4340-11CF-B063-0020AFC2CD35}\InprocServer32` → `bin\TgsDDraw.dll`（`ThreadingModel=Both`）；
- **只写 32 位注册表视图**（32 位游戏读 `Wow6432Node`；写 64 位视图会让 64 位 DirectDraw 消费者加载 32 位 DLL 失败）；
- DLL 按 exe 白名单生效，其它进程转发 `system32\ddraw.dll`；
- 启动脚本临时注册、退出后清理（避免常驻注册表）。

### 4.2 实现要点（沿用同机验证过的做法）

- `SetDisplayMode` 一律返回 `DD_OK`；`CreateSurface(PRIMARY)` 返回自管的 8bpp 缓冲；
- `Lock` 返回 8bpp 缓冲；**`lPitch` 很可能必须等于宽度**（同机游戏内部用宽度当 stride —— 本作需实测确认）；
- `Unlock` 时用 256 项调色板 LUT 转 32bpp，`SetDIBitsToDevice` 上屏；
- 窗口子类化处理 `WM_PAINT` / `WM_PRINTCLIENT`，`WM_CLOSE` → `PostThreadMessage(WM_QUIT)`；
- 整数倍缩放（建议 2× = 1280×960 逻辑画布，与同机先例一致）+ DPI aware + `WM_WINDOWPOSCHANGING` 钉死窗口尺寸；
- 输入：先按消息 / 键盘状态把事件转成游戏自己的输入事件（本作输入链路 `[未知]`，需 P1 日志确认）；
- 音频：`DSOUND` 默认转系统实现，失败时不被本层拦截；MCI AVI 只做窗口尺寸让位。

### 4.3 交付物（P2）

| 文件 | 说明 |
|---|---|
| `shim\shim.c` | 中间层源码（暂定名；最终 DLL 名 `bin\TgsDDraw.dll`） |
| `shim\probe\probe.c` | P1 的 DirectDraw 能力探针 |
| `build\build-shim.bat` / `build\build-probe.bat` | MinGW-w64 **i686** gcc 构建（32 位 DLL） |
| `bin\tgs-shim.ini` | 白名单 / 缩放 / 音频 / 日志开关 |
| `tools\start-game.ps1` | 临时注册 → 启动游戏 → 退出清理 |

### 4.4 P2 验收标准

1. 原版可完成：启动 → 片头（FLC/AVI，若存在）→ 主菜单 → 读档 → 进入关卡；
2. 连续运行 5 分钟无崩溃、画面 8bpp 颜色正确、鼠标可用；
3. 原版游戏目录运行前后 SHA-256 **零变化**；
4. 注册表写入可被 `uninstall` 完整回滚（回读校验）；
5. 探针与游戏日志能解释「为什么需要中间层」（留下证据）。

## 5. 未知项清单（P1/P2 前必须回答）

| ID | 未知 | 回答方式 |
|---|---|---|
| S-U1 | 游戏实际请求的分辨率与位深 | 3.1 探针 / 3.2 日志 |
| S-U2 | 使用的 DirectDraw 接口版本（`IDirectDraw` / `2` / `4`） | `QueryInterface` 探针 |
| S-U3 | 输入链路（窗口消息 / `GetKeyboardState` 轮询 / 其它） | 静态交叉引用 + 运行日志 |
| S-U4 | AVI 播放是否切换独占显示模式 / 改写窗口 | MCI 调用日志 + 观察 |
| S-U5 | `DirectSoundCreate` 失败是否阻断启动 | 探针 + 日志 |
| S-U6 | 游戏对 `SetDisplayMode` 失败的处理路径（回退 / 崩溃） | 原版启动跟踪 |

## 6. 不做

- 不 patch / 修改 `Tgs.exe` 本体；
- 不重写游戏引擎，不做「源码级重实现」；
- 不做 Win9x 兼容链；
- 不在仓库内分发游戏本体、视频、音乐。
