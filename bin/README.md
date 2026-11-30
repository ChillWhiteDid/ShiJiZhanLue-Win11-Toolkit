# bin\ —— 运行时产物（构建生成，不入库）

bin 目录只放**构建产物**（`.gitignore` 已忽略 `*.dll` / `*.exe` / `*.log`），源文件在 `shim\`、`build\`。

| 文件 | 说明 | 是否入库 |
|---|---|---|
| `ddraw.dll` | DDraw 呈现层代理 + 逻辑层 hook 加载器，`build\build-proxy.bat` 生成 | ❌ |
| `tgs-hook.dll` | 逻辑层 hook 模块，`build\build-hook.bat` 生成 | ❌ |
| `README.md` | 本说明 | ✅ |

重新构建：

```powershell
build\build-proxy.bat   # -> bin\ddraw.dll
build\build-hook.bat    # -> bin\tgs-hook.dll
```

部署到游戏目录：`tools\start-game.ps1`（默认命令即可，自动复制两个 DLL 并备份旧文件）。