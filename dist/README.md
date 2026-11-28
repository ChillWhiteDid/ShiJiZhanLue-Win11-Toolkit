# dist\ —— 便携包与发布（预留）

**状态：未创建（P2 之后）。**

计划：

- `make-release.ps1 -Version X.Y` → `dist\ShiJiZhanLue-Win11-Toolkit-vX.Y.zip` + `SHA256SUMS.txt`；
- 便携包内容：`bin\TgsDDraw.dll`、`start-game.bat`、使用说明、**空 `game\` 目录**；
- **不打包**：游戏本体（`Tgs.exe` / `data1.mfm` / `*.avi` / `Save` 等）、音乐、构建产物以外的临时文件（第三方版权 + 体积）；
- 发版约定（沿用同机《水浒传》项目经验）：版本号三处一致 —— 源码内 `SHIM_VERSION`、`git tag`、GitHub Release 标题；tag / Release 只在用户确认后创建。
