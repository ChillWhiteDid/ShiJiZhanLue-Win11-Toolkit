# out\ —— 本地运行目录（除本说明外不入库）

| 路径 | 内容 | 是否入库 |
|---|---|---|
| `README.md` | 本说明 | ✅ |
| `game\` | 原版游戏副本：`Tgs.exe`、`data1.mfm`、`TgsUnit.ren`、`Mission\`、`Standard\`、`Save\`、`Sound\`、`*.avi`（第三方版权，用户自备；测试/运行时由它启动） | ❌ `.gitignore` |

## 可再生成的运行产物（本地用完即可删）

下列目录都可由工具重新生成，**2026-11-30 已清理一次**，`.gitignore` 已显式忽略：

| 路径 | 内容 | 重建方式 |
|---|---|---|
| `tmp\` | 构建 / 解包 / 一次性诊断脚本与截图 | 按需重跑 |
| `p1\` | P1 期的探针输出、`observe.log`、窗口补丁副本、分辨率矩阵截图 | 重跑 `tools\observe-game.ps1` / `out\tmp\m2-res-test.ps1` 等 |
| `p2\` | P2 原型测试目录（改名 exe 副本 + 代理 ddraw.dll） | 重跑测试脚本 |
| `mfm\` | 约 56 MB 派生容器（`data1.mod.mfm` / `data1.replace-test.mfm`） | `tools\mfm-tool.ps1` 重新导出/替换 |
| `logs\` | `tools\hook-smoke.ps1` 等生成的日志 | 重跑对应脚本 |
| `shots\` | 图片输出（若使用） | 重跑截图 |
| `backup\` | 注册表 / 存档备份（本机路径，仅本机有意义） | `tools\start-game.ps1 -Restore` 相关流程 |

> `game\` 已就绪（P1 起即用它运行）。需要长期保留的证据已归档到 `doc\shim\evidence\`（入库）。