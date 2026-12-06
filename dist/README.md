# dist\ —— 便携包与发布

**当前发布：数据编辑器 v3.0（2026-12-06，Release 同时附 Win11 工具包 v1.0 便携包）；Win11 工具包 v1.0（2026-11-30）**

## 1. 打包

### 1.1 数据编辑器 v3.0

```powershell
# 前置：构建编辑器
build\build-editor.bat

# 生成 dist\ShiJiZhanLue-Editor-v3.0.zip + SHA256SUMS-editor.txt
powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-editor-release.ps1 -Version 3.0
```

`make-editor-release.ps1` 会校验 `editor\Directory.Build.props` 的 `<Version>`、`App.xaml.cs` 的 `AppVersion` 与 `-Version` 一致。包内含 `TgsEdit.exe` / `TgsEdit.Core.dll` / `启动编辑器.cmd` / `使用说明.txt` / `LICENSE`，**不含游戏本体**，运行需要 .NET Framework 4.8。

### 1.2 Win11 工具包 v1.0（历史）

```powershell
# 前置：先构建两个 DLL（见仓库 README §4.1 / build\README.md）
build\build-proxy.bat
build\build-hook.bat

# 生成 dist\ShiJiZhanLue-Win11-Toolkit-v1.0.zip + SHA256SUMS.txt
powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-release.ps1 -Version 1.0
```

`make-release.ps1` 会先校验 **`TGS_PROXY_VERSION` / `TGS_HOOK_VERSION` 与 `-Version` 一致**，不一致直接报错退出。

## 2. 包内容

```
ShiJiZhanLue-Win11-Toolkit-vX.Y\
├─ bin\ddraw.dll / bin\tgs-hook.dll   中间层与逻辑层 hook（构建产物）
├─ tools\                             mfm-tool / start-game（.cmd+.ps1）/ hook-smoke / observe-game / res-probe …
├─ build\                             三个构建脚本（可选：自己重新编译时需要 i686 gcc）
├─ doc\                               逆向与中间层文档
├─ out\game\PUT-GAME-FILES-HERE.txt   空目录占位：用户把原版游戏放这里
├─ LICENSE
└─ 使用说明.txt（玩家向）
```

> 包内**不放仓库 README**（README 面向开发/仓库访客，含构建与路线图；玩家只需要 `使用说明.txt`）；MIT 许可随附 `LICENSE` 即可。

**不打包**：游戏本体（`Tgs.exe` / `data1.mfm` / `*.avi` / `Save` 等）、音乐、`out\logs` / `out\tmp` 等运行产物（第三方版权 + 体积）。

## 3. 发版约定

- **版本号三处一致**：源码内 `TGS_PROXY_VERSION`（`shim\proxy\ddraw-proxy.c`）与 `TGS_HOOK_VERSION`（`shim\hook\tgs-hook.h`）→ `git tag vX.Y` → GitHub Release 标题 `vX.Y`。
- 流程：改版本号 → 构建 → `hook-smoke` 正向断言通过（含版本横幅）→ `dist\make-release.ps1 -Version X.Y` → 提交 → 打 annotated tag → push main + tag → `gh release create`。
- tag / Release 只在用户确认后创建。

## 4. 历史

- v3.0（2026-12-06）：数据编辑器新增随机地图生成（独立任务 + 覆盖当前关卡）、地形过渡处理（保留山体季节样式、山脚 2 格地表跟随、写盘前自动过渡、画山自动过渡）；修复随机地图地形边界/河流/山体/道路连通性与阵营配色；单测 29/29；同 Release 附 Win11 工具包 v1.0 便携包（约 28 MB）。
- v2.4（2026-12-05）：关卡单位编辑增强（队伍下拉/我方标注、地图单位拖动、8 战术名称/tooltip/一键全选、7 属性名称化、悬停 20 项 .ren 数据）；单位操作接入撤销/重做；指挥官/军官字段 REA 解析与文档同步。
- v2.3（2026-12-03）：数据编辑器新增关卡地图内单位编辑（类型/等级/变体下拉、变体缩略图、新增/删除/单位刷）与全编辑器「备份恢复」；保留 2.2 的地图渲染与地形编辑增强。
- v2.2（2026-12-02）：数据编辑器新增游戏渲染道路/河流定位修复、玩家蓝/敌人红、地形页默认选择/地形刷/拖动/撤销重做/缩放平移，帧字段改名并支持滚轮调整；移除未实现的控制区开关。
- v2.1（2026-12-02）：数据编辑器新增单位能力/地形移动消耗雷达图、六角地图任务栏图标；其余同 v2.0。
- v2.0（2026-12-02）：数据编辑器 TgsEdit 2.0 发布（13 页；`.mis` / `.Tgs` / `.ren` 编辑 + 真实资源预览 + 游戏渲染视图；写盘备份/原子替换/重读校验）。Win11 中间层仍为 v1.0。
- v1.0（2026-11-30）：首个公开版。Win11 可启动并进关卡；P2.1 逻辑层 hook（M2 分辨率、M3 选中框、M3b 地图栅格）；游戏退出后自动清理 `C:\TgsFinal` 联接；仓库 Standalone（无外部依赖）。发布包不含游戏本体。