# dist\ —— 便携包与发布

**当前发布：v1.0（2026-11-30）**

## 1. 打包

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

- v1.0（2026-11-30）：首个公开版。Win11 可启动并进关卡；P2.1 逻辑层 hook（M2 分辨率、M3 选中框、M3b 地图栅格）；游戏退出后自动清理 `C:\TgsFinal` 联接；仓库 Standalone（无外部依赖）。发布包不含游戏本体。