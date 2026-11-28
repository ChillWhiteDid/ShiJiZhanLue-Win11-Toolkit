# out\ —— 本地运行目录（大部分不入库）

| 路径 | 内容 | 是否入库 |
|---|---|---|
| `game\` | 原版游戏副本：`Tgs.exe`、`data1.mfm`、`TgsUnit.ren`、`Mission\`、`Standard\`、`Save\`、`Sound\`、`*.avi`（自备，第三方版权） | ❌ `.gitignore` |
| `mfm\` | 56 MB 派生容器：`data1.mod.mfm` / `data1.replace-test.mfm`（哈希见 `doc\reverse\README.md` §3；可重建） | ❌ `.gitignore` |
| `tmp\` | 构建 / 解包 / 工具输出的临时目录 | ❌ `.gitignore` |
| `shots\` | 关键截图、验收证据（小图片） | ✅ 可入库 |
| `backup\` | 注册表 / 存档备份（本机路径，只在本机有意义） | ❌ `.gitignore` |

> 当前 `game\` 为空：需要把原版游戏目录复制进来后，`tools\mfm-tool.ps1` 才有可校验的 `data1.mfm`。
