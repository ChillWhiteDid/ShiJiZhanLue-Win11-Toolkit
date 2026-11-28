# shim\ —— Win11 中间层（预留）

**状态：未实现（对应路线 P2）。本目录目前只有说明，没有代码。**

计划中的文件：

| 文件 | 说明 | 产物 |
|---|---|---|
| `shim.c`（暂定名） | DirectDraw 替身 DLL：COM 层接管 `CLSID_DirectDraw`，8bpp→32bpp 上屏 + 窗口子类化 + 输入 + MCI 让位 | `bin\TgsDDraw.dll` |
| `probe\probe.c` | P1 的 DirectDraw 能力探针（不运行游戏） | `shim\probe\probe.exe` |

构建脚本：`build\build-shim.bat`（MinGW-w64 **i686** gcc）、`build\build-probe.bat`。

- 方案、风险假设与验收标准：[`doc\shim\Win11运行现状与路线.md`](../doc/shim/Win11运行现状与路线.md)
- 参考实现（同机已验证）：`..\..\..\ShuiHu\ShuiHu-Win11-Layer\shim\`
