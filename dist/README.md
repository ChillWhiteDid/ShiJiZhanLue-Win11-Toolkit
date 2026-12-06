# dist\ —— 便携包与发布

**当前发布：v2.0 完整包（数据编辑器 + Win11 运行工具包）；Win11 工具包 v1.0 亦包含在内**

## 1. 打包

### 1.1 完整包 v2.0（数据编辑器 + Win11 工具包）

Release 只发布一个**完整包**：`dist\ShiJiZhanLue-v2.0.zip` = 数据编辑器 2.0（`Editor\`）+ Win11 运行工具包 v1.0（`Win11-Toolkit\`）。

```powershell
# 前置：构建编辑器与两个 DLL
build\build-editor.bat
build\build-proxy.bat
build\build-hook.bat

# 1) 编辑器包（校验 Directory.Build.props 的 <Version> 与 AppVersion；内部中间产物，不单独发布）
powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-editor-release.ps1 -Version 2.0
# 2) Win11 工具包（校验 TGS_PROXY_VERSION / TGS_HOOK_VERSION）
powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-release.ps1 -Version 1.0
# 3) 完整包（Editor\ + Win11-Toolkit\ + 顶层使用说明；Release 只上传这个 zip）
powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-combined-release.ps1 -Version 2.0
```

完整包内含 `Editor\`（`TgsEdit.exe` / `TgsEdit.Core.dll` / `启动编辑器.cmd` / `使用说明.txt`）与 `Win11-Toolkit\`（`bin\ddraw.dll` / `bin\tgs-hook.dll` / `tools\`（start-game + 排障）/ `doc\`（格式与实现文档）/ 空 `out\game`），**不含游戏本体**；运行编辑器需要 .NET Framework 4.8（Win11 自带）。
### 1.2 Win11 工具包 v1.0（完整包内已包含）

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
├─ tools\                             start-game（.cmd + .ps1）/ remove-install-junction（排障用）
├─ doc\                               格式规格与实现文档（不含 evidence\ 证据图与 design\ 设计稿）
├─ out\game\PUT-GAME-FILES-HERE.txt   空目录占位：用户把原版游戏放这里
├─ LICENSE
└─ 使用说明.txt（玩家向）
```

> 包内**不放仓库 README**（README 面向开发/仓库访客，含构建与路线图；玩家只需要 `使用说明.txt`）；MIT 许可随附 `LICENSE` 即可。

**不打包**：游戏本体（`Tgs.exe` / `data1.mfm` / `*.avi` / `Save` 等）、音乐、`out\logs` / `out\tmp` 等运行产物（第三方版权 + 体积）。

## 3. 发版约定（固定规则，权威副本见仓库根 [`AGENTS.md`](../AGENTS.md)）

1. **唯一产物**：Release 只挂 `dist\ShiJiZhanLue-vX.Y.zip`（数据编辑器 + Win11 工具包）。**不再**单独发布编辑器包、工具包或校验和文件；完整包 SHA-256 写在发布说明里。
2. **版本一致**：`editor\Directory.Build.props` 的 `<Version>` = `App.xaml.cs` 的 `AppVersion` = `git tag vX.Y` = Release 标题；工具包内部版本单独由 `TGS_PROXY_VERSION` / `TGS_HOOK_VERSION` 决定（当前 1.0）。
3. **打包顺序**（不得跳步）：
   ```powershell
   build\build-editor.bat
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\editor-regress.ps1
   powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-editor-release.ps1 -Version X.Y
   powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-release.ps1 -Version 1.0
   powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-combined-release.ps1 -Version X.Y
   ```
   `make-combined-release.ps1` 会校验版本一致与包内容白名单，不通过直接失败。
4. **包内容白名单**：`Editor\`（6 个文件）+ `Win11-Toolkit\`（`bin\` 两个 DLL、`tools\` 三个玩家/排障脚本、`doc\` 的 Markdown、空 `out\game`、LICENSE、使用说明）+ 顶层使用说明。**禁止**：`build\`、tools 的开发/研究脚本、`doc\**\evidence\**`、`doc\editor\design\**`、游戏本体（明细见 `AGENTS.md` §发版规则 4）。
5. **发布说明** `dist\RELEASE-vX.Y.md`：以功能描述为主（不写版本对比流水），下载区只列完整包 + SHA-256。
6. **提交流程**：提交（先经用户确认）→ `git tag -a vX.Y -m "vX.Y"` → push main + tag → `gh release create vX.Y --title "vX.Y" --notes-file dist\RELEASE-vX.Y.md dist\ShiJiZhanLue-vX.Y.zip`。
7. **发布后检查**：Release 只有 1 个附件且大小/哈希与本地一致；`gh release list` 与 `git tag -l` 符合预期；工作树干净。
8. 历史 tag / Release 的删除或改写只在用户明确要求时执行。

## 4. 历史

- v2.0（2026-12-06）：完整包发布 = 数据编辑器 2.0 + Win11 运行工具包 v1.0；编辑器新增随机地图生成（独立任务 / 覆盖当前关卡，可预览与种子复现）、地形过渡（保留山体季节样式、山脚 2 格地表跟随、写盘前自动过渡、画山自动过渡），修复随机地图地形边界/河流/山体/道路连通性与阵营配色；保留 13 页与单位编辑等能力。
- v1.0（2026-11-30）：首个公开版。Win11 可启动并进关卡；P2.1 逻辑层 hook（M2 分辨率、M3 选中框、M3b 地图栅格）；游戏退出后自动清理 `C:\TgsFinal` 联接；仓库 Standalone（无外部依赖）。发布包不含游戏本体。
