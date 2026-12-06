# AGENTS.md —— 世纪战略 Win11 工具箱（本仓 Agent 约定）

本仓 = 《世纪战略》Win11 运行工具包（`shim\` 中间层 `ddraw.dll` + 逻辑层 `tgs-hook.dll`）与数据编辑器 TgsEdit（net48 / WPF，`editor\`）。
改代码 / 发版前先读本文件与 `dist\README.md`；仓库总览见 `README.md`，格式规格见 `doc\editor\`，逆向报告见 `doc\reverse\core\世纪战略-分析报告.md`。

## 硬性约定

1. 只提交源码 / 脚本 / 文档 / 配置；游戏本体、构建产物、`out\` 运行产物不入库（见 `.gitignore`）。
2. **版本号**：编辑器 `editor\Directory.Build.props` 的 `<Version>` = `App.xaml.cs` 的 `AppVersion` = `git tag vX.Y` = Release 标题。不得擅自改版本号，用户明确要求才改，改后列出旧/新号。
3. **tag / GitHub Release 只在用户明确要求时创建、修改或删除**；普通开发不 `git push`、不 `commit`（先列文件 + message 等用户确认）。
4. **Windows 脚本编码**：`.ps1` 必须 UTF-8 带 BOM + LF（编辑工具会抹 BOM，改完必须补并用 `Parser::ParseFile` 校验）；`.bat` 纯 ASCII；`.md` 保持 UTF-8 BOM。
5. **编辑器改动必须过回归**：`build\build-editor.bat` + `tools\editor-regress.ps1`（构建 → 单测 29/29 → app-smoke）PASS。
6. 数据编辑器只改写 `.mis` / `.Tgs` / `.ren`；写盘统一「备份 → 原子替换 → 重读校验」。

## 发版规则（固定，后续 agent 必须遵循）

1. **只发一个完整包**：`dist\ShiJiZhanLue-vX.Y.zip` = 数据编辑器 + Win11 运行工具包。Release 只挂这一个附件，**不再单独发编辑器包 / 工具包 / 校验和文件**；发布说明里写明完整包 SHA-256。
2. **版本一致**：Editor Version = git tag = Release 标题 `vX.Y`；工具包内部版本单独由 `TGS_PROXY_VERSION` / `TGS_HOOK_VERSION` 决定（当前 1.0）。
3. **打包步骤（按序执行，不得跳步）**：
   ```powershell
   build\build-editor.bat
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\editor-regress.ps1
   powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-editor-release.ps1 -Version X.Y
   powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-release.ps1 -Version 1.0
   powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-combined-release.ps1 -Version X.Y
   ```
   `make-combined-release.ps1` 会校验版本一致 + 包内容白名单，不通过直接失败。
4. **包内容白名单**（`make-release.ps1` 与 `make-combined-release.ps1` 已固化）：
   - `Editor\`：`TgsEdit.exe` / `TgsEdit.Core.dll` / `TgsEdit.exe.config` / `启动编辑器.cmd` / `使用说明.txt` / `LICENSE`；
   - `Win11-Toolkit\`：`bin\ddraw.dll`、`bin\tgs-hook.dll`、`tools\` 仅 `start-game.cmd` / `start-game.ps1` / `remove-install-junction.ps1`、`doc\` 的 Markdown 文档、空 `out\game\PUT-GAME-FILES-HERE.txt`、`LICENSE`、`使用说明.txt`；
   - 顶层 `使用说明.txt`。
   - **禁止进入发布包**：`build\` 全部构建脚本；`tools\` 的开发/研究脚本（`start-editor.bat`、`editor-regress.ps1`、`gen-icons.ps1`、`hook-smoke.ps1`、`make-windowed-test.ps1`、`mfm-tool.ps1`、`mis-parse.ps1`、`pa1-parse.ps1`、`ren-parse.ps1`、`tgs-parse.ps1`、`observe-game.ps1`、`res-probe.ps1`、`tools\README.md`）；`doc\**\evidence\**`；`doc\editor\design\**`；游戏本体。
5. **发布说明** `dist\RELEASE-vX.Y.md`：以功能描述为主（不写版本对比/迭代流水），下载区只列完整包并写明 SHA-256（由 `make-combined-release.ps1` 输出）。
6. **提交流程**：提交（先经用户确认）→ `git tag -a vX.Y -m "vX.Y"` → `git push origin main` + `git push origin vX.Y` → `gh release create vX.Y --title "vX.Y" --notes-file dist\RELEASE-vX.Y.md dist\ShiJiZhanLue-vX.Y.zip`。
7. **发布后必查**：`gh release view vX.Y --json assets` 只有 1 个附件且大小/hash 与本地一致；`gh release list` 与 `git tag -l` 符合预期；工作树干净（或只剩已知未跟踪文档）。
8. 历史 tag / Release 的删除或改写只在用户明确要求时执行（如 v2.x 清理过一次：只保留 v1.0 工具包与 v2.0 完整包）。

## 常用命令

```powershell
# 构建 + 单测 + 界面自检
cmd /c "build\build-editor.bat"
editor\tests\TgsEdit.Tests\bin\Release\net48\TgsEdit.Tests.exe
editor\src\TgsEdit.App\bin\Release\net48\TgsEdit.exe --smoke
powershell -NoProfile -ExecutionPolicy Bypass -File tools\editor-regress.ps1

# 单测辅助
editor\tests\TgsEdit.Tests\bin\Release\net48\TgsEdit.Tests.exe --transition-map <in.mis> <out.mis>
editor\src\TgsEdit.App\bin\Release\net48\TgsEdit.exe --render-map <in.mis> --game out\game --out <png>
```

## 指针

- 发版细节、历史：`dist\README.md`
- 仓库总览与路线：`README.md`
- 格式规格：`doc\editor\*`；逆向报告：`doc\reverse\core\世纪战略-分析报告.md`