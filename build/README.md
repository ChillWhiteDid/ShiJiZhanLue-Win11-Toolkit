# build\ —— 构建脚本（预留）

**状态：未创建（对应代码尚未实现）。**

计划中的脚本：

| 脚本 | 产物 | 工具链 |
|---|---|---|
| `build-shim.bat` | `bin\TgsDDraw.dll`（32 位中间层） | MinGW-w64 **i686** gcc（`%SHU_GCC%` → PATH → 同级 `tools\mingw`，同一脚本可改名为 `TGS_GCC`） |
| `build-probe.bat` | `shim\probe\probe.exe` | 同上 |
| `build-editor.bat` | `editor\...\TgsEdit.exe`（net48 WPF） | .NET SDK 8（`dotnet build`，首次需联网还原 NuGet） |

约定：

- `.bat` 必须**纯 ASCII**（cmd 按 GBK 读行，GBK 尾字节可能是 `|` 或 `^`，`chcp` 救不了）；
- 构建时把 `TMP` / `TEMP` 指到仓库内 `out\tmp\`，不污染系统临时目录；
- 两个构建链（MinGW / .NET）互不依赖。
