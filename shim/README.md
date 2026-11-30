# shim\ —— Win11 中间层

| 路径 | 状态 | 说明 |
|---|---|---|
| `probe\probe.c` | ✅ P1 | DirectDraw 能力探针：`DirectDrawCreate` / QI / `EnumDisplayModes` / `SetDisplayMode` / `CreateSurface` / `Lock` / 调色板；产物 `shim\probe\probe.exe`（`build\build-probe.bat`） |
| `proxy\ddraw-proxy.c` | ✅ P2（可玩） | app-local `ddraw.dll`：假 `IDirectDraw4` / 表面 / clipper / palette；16bpp RGB555 内存面 + DIB 呈现；窗口 / 光标 / 消息子类；逻辑层 hook 模块加载器。已能启动 → 跳片头 → 标题 → 进关卡。产物 `bin\ddraw.dll`（`build\build-proxy.bat`） |
| `hook\tgs-hook.{h,c}` + `hook\tgs-hooks.c` | 🧩 P2.1 M1 | 游戏逻辑层 hook 模块：目标校验（Tgs.exe 指纹）、IAT / inline / vtable hook 引擎、引擎自检、`GetSystemMetrics` 链式示范 hook；由 `proxy` 在进程初始化时加载。产物 `bin\tgs-hook.dll`（`build\build-hook.bat`） |
| `shim.c`（暂定名） | ⬜ 待整合 | 若将来需要把呈现层 / 逻辑层合并为单一发布 DLL 再考虑；当前分层已可运行 |

**P1 实测要点**（详见 [`doc/shim/P1-兼容性实测.md`](../doc/shim/P1-兼容性实测.md)）：

- 本机 Win11 上 `IDirectDraw::SetDisplayMode` 对 8/16/24/32bpp **全部**返回 `DDERR_UNSUPPORTED`；
- 原版请求 **16bpp 独占全屏**（宽高 = `GetSystemMetrics`），失败后弹 `SetDisplayMode fail` 并退出码 0；
- 因此中间层必须按 **16bpp** 设计（不是《水浒传》的 8bpp 调色板方案）。

构建与方案：

- `build\build-probe.bat`（P1）/ `build\build-proxy.bat`（P2）/ `build\build-hook.bat`（P2.1）
- 现状与验收：[`doc/shim/P2-中间层原型.md`](../doc/shim/P2-中间层原型.md)（呈现层）、[`doc/shim/P2.1-hook模块.md`](../doc/shim/P2.1-hook模块.md)（逻辑层）
- 方案 / 路线：[`doc/shim/Win11运行现状与路线.md`](../doc/shim/Win11运行现状与路线.md)
- 静态调用链：[`doc/reverse/topics/世纪战略-图形初始化链.md`](../doc/reverse/topics/世纪战略-图形初始化链.md)
- 参考实现（同机已验证）：`..\..\..\ShuiHu\ShuiHu-Win11-Layer\shim\`
