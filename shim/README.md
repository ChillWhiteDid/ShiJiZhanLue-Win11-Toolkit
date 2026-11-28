# shim\ —— Win11 中间层

| 文件 | 状态 | 说明 |
|---|---|---|
| `probe\probe.c` | ✅ 已实现（P1，2026-11-28） | DirectDraw 能力探针：`DirectDrawCreate` / QI / `EnumDisplayModes` / `SetDisplayMode` / `CreateSurface` / `Lock` / 调色板；产物 `shim\probe\probe.exe`（`build\build-probe.bat`） |
| `proxy\ddraw-proxy.c` | ✅ 原型（P2，2026-11-28） | app-local `ddraw.dll` 假 `IDirectDraw4`：`SetDisplayMode`/`SetCooperativeLevel` 假成功、16bpp（RGB565）内存面、`Unlock` 转 32bpp 呈现；产物 `bin\ddraw.dll`（`build\build-proxy.bat`）。已过图形初始化 + 90 s 片头 AVI，203 s 自动退出待查 |
| `shim.c`（暂定名） | ⬜ 待整合（在原型基础上做最终中间层） | 最终 DirectDraw 替身 DLL：输入转发、音频让位、配置/日志外置、安装/卸载；产物 `bin\TgsDDraw.dll` |

**P1 实测要点**（详见 [`doc/shim/P1-兼容性实测.md`](../doc/shim/P1-兼容性实测.md)）：

- 本机 Win11 上 `IDirectDraw::SetDisplayMode` 对 8/16/24/32bpp **全部**返回 `DDERR_UNSUPPORTED`；
- 原版请求 **16bpp 独占全屏**（宽高 = `GetSystemMetrics`），失败后弹 `SetDisplayMode fail` 并退出码 0；
- 因此中间层必须按 **16bpp** 设计（不是《水浒传》的 8bpp 调色板方案）。

构建与方案：

- `build\build-probe.bat`（已可用）；`build\build-shim.bat`（P2 预留）
- 方案 / 验收：[`doc/shim/Win11运行现状与路线.md`](../doc/shim/Win11运行现状与路线.md)
- 静态调用链：[`doc/reverse/topics/世纪战略-图形初始化链.md`](../doc/reverse/topics/世纪战略-图形初始化链.md)
- 参考实现（同机已验证）：`..\..\..\ShuiHu\ShuiHu-Win11-Layer\shim\`
