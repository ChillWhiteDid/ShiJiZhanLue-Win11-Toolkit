# out\ —— 本地运行目录（除本说明外不入库）

| 路径 | 内容 | 是否入库 |
|---|---|---|
| `README.md` | 本说明 | ✅ |
| `game\` | 原版游戏副本：`Tgs.exe`、`data1.mfm`、`TgsUnit.ren`、`Mission\`、`Standard\`、`Save\`、`Sound\`、`*.avi`（第三方版权，用户自备；测试/运行时由它启动） | ❌ `.gitignore` |
| `game\ddraw.dll` / `game\tgs-hook.dll` | `tools\start-game.ps1` 部署的中间层产物（与 `bin\` 同源，可重建） | ❌ `.gitignore` |

## 运行产物：已移到仓库根 `tmp\`

2026-11-30 起，中间层与工具的**一切可再生成产物都不再写进 `out\game\`**，统一写到仓库根 `tmp\`（`.gitignore` 忽略）：

| 路径 | 内容 | 生成者 |
|---|---|---|
| `tmp\logs\` | `ddraw-proxy.log`、`tgs-hook.log`、`start-game-*.log`、`hook-smoke-*.log`、`junction-cleanup-*.log` | `TGS_ARTIFACT_DIR` 机制（代理 / hook / 脚本） |
| `tmp\dumps\` | `TGS_DUMP_*` 诊断画面导出（`bigsurf-*` / `raw16-*` / `primary-*` / `conv-*` / `surf-*`） | `ddraw.dll` 代理（仅调试开关开启时） |
| `tmp\game-backup\` | 部署时旧 `ddraw.dll` 的备份 `ddraw.dll.bak.<时间戳>` | `tools\start-game.ps1` |
| `tmp\res16x9\` | `tools\res-probe.ps1` 分辨率探测的截图/结果 | `tools\res-probe.ps1` |

- 目录由脚本自动创建；`out\game\` 里只保留游戏本体与部署用的两个 DLL。
- 需要长期保留的证据已归档到 `doc\shim\evidence\`（入库）。
- `tmp\` 整个目录可随时删除，不影响游戏与构建。