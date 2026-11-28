# build\ —— 构建脚本

| 脚本 | 产物 | 工具链 | 状态 |
|---|---|---|---|
| `build-probe.bat` | `shim\probe\probe.exe`（DirectDraw 能力探针） | MinGW-w64 **i686** gcc（`%TGS_GCC%` → PATH → `..\..\tools\mingw\mingw32\bin\gcc.exe`） | ✅ 可用（P1，2026-11-28） |
| `build-proxy.bat` | `bin\ddraw.dll`（P2 假 DirectDraw 代理原型） | 同上 | ✅ 可用（P2 原型，2026-11-28） |
| `build-shim.bat` | `bin\TgsDDraw.dll`（32 位中间层） | 同上 | ⬜ 预留（P2） |
| `build-editor.bat` | `editor\...\TgsEdit.exe`（net48 WPF） | .NET SDK 8（`dotnet build`，首次需联网还原 NuGet） | ⬜ 预留（P4） |

约定：

- `.bat` 必须**纯 ASCII**（cmd 按 GBK 读行，GBK 尾字节可能是 `|` 或 `^`，`chcp` 救不了）；
- 构建时把 `TMP` / `TEMP` 指到仓库内 `out\tmp\`，不污染系统临时目录；
- 两个构建链（MinGW / .NET）互不依赖。

用法：

```powershell
build\build-probe.bat
# 产物：shim\probe\probe.exe（已 .gitignore）
```
