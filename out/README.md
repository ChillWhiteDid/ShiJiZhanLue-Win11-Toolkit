# out\ —— 本地运行目录（大部分不入库）

| 路径 | 内容 | 是否入库 |
|---|---|---|
| `game\` | 原版游戏副本：`Tgs.exe`、`data1.mfm`、`TgsUnit.ren`、`Mission\`、`Standard\`、`Save\`、`Sound\`、`*.avi`（49 个文件 / 148,350,238 B，2026-11-28 由用户移入；第三方版权） | ❌ `.gitignore` |
| `mfm\` | 56 MB 派生容器：`data1.mod.mfm` / `data1.replace-test.mfm`（哈希见 `doc\reverse\README.md` §3；可重建） | ❌ `.gitignore` |
| `p1\` | P1 原始运行目录：探针输出、多次运行的 `observe.log`/`files-before.json`、窗口模式补丁副本 | ❌ `.gitignore` |
| `p2\` | P2 原型测试目录：改名 exe 副本 + 代理 ddraw.dll（用于绕开按路径生效的兼容层测试） | ❌ `.gitignore` |
| `tmp\` | 构建 / 解包 / 工具输出的临时目录 | ❌ `.gitignore` |
| `shots\` | 关键截图、验收证据（小图片） | ✅ 可入库 |
| `backup\` | 注册表 / 存档备份（本机路径，只在本机有意义） | ❌ `.gitignore` |

> `game\` 当前已就绪（P1 实测即用它运行）。P1 的证据副本已归档到 `doc\shim\evidence\`（入库），`out\p1\` 保留原始运行目录。
