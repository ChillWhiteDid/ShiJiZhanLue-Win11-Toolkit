# doc\shim\evidence\ —— 中间层/兼容性测试证据

本目录保存 P1/P2/P2.1 阶段的可复现证据（文本日志为主，另含 2 张 M3 关键截图作视觉对照）。原始运行目录在 `out\`（不入库）。

| 文件 | 大小 (B) | SHA-256 | 来源 |
|---|---|---|---|
| `P1-probe-stdout.txt` | 2,144 | `C54FD944A06EC665343F14C90FE1EE44022C7AF840D3256CCF85A498150BCD6A` | `shim\probe\probe.exe` 在 Win11 本机的完整输出（DirectDraw 能力探针） |
| `P1-run-original.log` | 1,447 | `F8FE0F95B8994B071694B4F0087CE655943FB1557085EF15EC4D0B6D2E71C414` | `tools\observe-game.ps1 -AutoOk` 对**未修改** `out\game\Tgs.exe` 的观察日志（弹窗 `SetDisplayMode fail`，点确定后退出码 0） |
| `P1-run-windowed-patched.log` | 4,092 | `AADD746D51576876894254A12BF507B650073793393DEA0EFF73811A4D37FE00` | 对「强制窗口模式」补丁副本的观察日志（弹窗 `DirectDraw Init FAILED`） |
| `P1-windowed-patch-info.txt` | 448 | `B960E0180399AFD1828E2EA839DAB7DC443FA05E0572CCBFEAC69BD6C1F79800` | 补丁字节/偏移/original-hash 说明 |
| `P2-run-summary.txt` | 7,394 | `7C8800061B873F15411F42E08C016822E1CEAC9BAED7BA0BADD537A546A871D4` | P2 原型长时运行摘要（源日志 `out\game\ddraw-proxy.log` 19,831 行 / 1,199,737 B / SHA-256 `C121604D…92FD`；运行 203.33 s、退出码 0） |
| `M1-hook-smoke.log` | 6,265 | `0C192D5775C7F8CC77EF7DB86858A61BC7F3A5ABBE0609623D99F7A62DC0BB10` | P2.1 M1 hook 模块验收（2026-11-29）：`tools\hook-smoke.ps1` 正/反向 ALL PASS 输出 + `out\game\tgs-hook.log` + `ddraw-proxy.log` 中 hook 模块相关行 |
| `M2-res-matrix.txt` | 2,647 | `EC88B1F35251EA6DA75ED3BEC9B8DE2ABCD35C64BE1B0D03B40E93295834FA8E` | P2.1 M2 分辨率验收（2026-11-29）：TGS_RES 路径下 640x480 / 1024x768 / 1280x720 / 1920x1080 四档进关截图与结果 |
| `M3-marker-evidence.txt` | 17,029 | `EB2913925F0C5796E1F73541B94271390F62AC670139D4C536089C553803E8AC` | P2.1 M3 选中框证据与验收（完成）：绘制链、精灵对象 0x5EE7A8、SystemPak PAKB 双变体根因（555 损坏/565=黄红六边形）、`pakdec-sheet.png` 解码对照、Frida A/B 加载状态验证、游戏内截图 `m3-final-hexagon.png` |
| `M3-hexagon-fixed.png`（图） | 194,777 | `247791B10F03DEDEFE2B9FE33BD1572506D3808AAA93341CE878AEC47BD05F09` | M3 修复后的游戏内截图：选中「第3步兵师」后单位周围为**黄外框 + 红内框六边形**（4× 最近邻放大裁切） |
| `M3-pakdec-sheet.png`（图） | 29,853 | `9D38788DF0CC1F3F5F99728CA8B9C8910D2E36D1D3A07CAD634E2C828B3AB387` | 从 `data1.mfm` 提取 PAKB 后按行 RLE 解码的 4 联对照：SelfFrame 565 半=黄/红六边形、555 半=横条（损坏）；CellFrame 565 半=黑色六边形 |
| `P2.1-engdebt-7-12.txt` | 4,795 | `AD1E09D535AB76EFD9BFBF0EF1B5D993F640E3CD1E57C1FB84C4D1BF34352BCA` | P2.1 工程债 7–12 清理与逐项实测证据（2026-11-30）：M3 断言、TGS_DEBUG 收敛（GFX 0 vs 165 行）、日志 UTF-8+BOM、加载时机反证与逃生门、stub 语义化、补丁表指纹化 |
| `M3b-grid-fix.txt` | 4,909 | `2AB721BE428289B15541C7AA47B116E0368A62E157740E8E2E7F1A2179C90690` | P2.1 M3b 地图栅格修复（2026-11-30，完成）：现象、排除项、硬件写断点命中 `FUN_00422094`/精灵对象 0x5EFFC8、`FUN_0043CD70` 站点→资源名对照、两站点补丁字节、验收与遗留 |
| `M3b-grid-before.png`（图） | 987,337 | `4B56D38EF3A5C4B6F3C9269564F391DD71BD8AF4D9F3D56C29D3C0AADC9EB37B` | M3b 修复**前**：开地图栅格后满屏红/黄条带（根因=CellFrame 损坏的 555 半） |
| `M3b-grid-after.png`（图） | 1,422,574 | `9B2BAEE5AC1513C3BC937066DEB2E410FD4944DA5122E4B7F76D92FD05401CC4` | M3b 修复**后**：细黑六角网格覆盖全图（1920×1080，第 1 关） |
| `M3b-grid-off.png`（图） | 1,431,432 | `4CD837DE60BEEE4BB583DCC09E1F13979D4A6FFC8683988046CD2811CD3DFD87` | M3b 验收：栅格再关后恢复干净地图（无残留） || `res16x9-matrix.txt` | 6,096 | `1308AC4A533803B82977D7E5340BC046D9927CF7F332384F43A7AD9FF398C6A7` | 16:9 分辨率上限实测（2026-11-30）：640×480→4096×2304 共 13 档的客户区/帧率/CPU/内存/截图结论；本机上限=Windows 窗口裁剪（客户区高 1911），完整可见上限 3360×1890，推荐 1920×1080 |

## 复现

```powershell
# 探针
build\build-probe.bat
shim\probe\probe.exe > out\p1\probe.stdout.txt 2>&1

# 原版观察（AutoOk 自动点掉错误对话框）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\observe-game.ps1 -Seconds 20 -AutoOk

# 窗口模式补丁副本（只读副本，不改原版）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-windowed-test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\observe-game.ps1 -Seconds 15 -Exe (Join-Path $PWD 'out\p1\Tgs-windowed-test.exe')

# P2.1 逻辑层 hook（M1–M3）：正/反向验收
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -Force
powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -NoHook -Force

# P2.1 M2 分辨率矩阵（需先部署中间层与 hook 模块；进关截图落 out\p1\m2m3\）
powershell -NoProfile -ExecutionPolicy Bypass -File out\tmp\m2-res-test.ps1 -W 1280 -H 720 -Out out\p1\m2m3\m2b-1280x720.png
```

| `P2-junction-ab.txt` | 4886 | `3C8E311FCFBB6C7A0B6B23F6749631FC689FF84FF1375DED731296141D67B9E5` | P2 安装路径联接 A/B 实测（2026-11-30）：user.dat 安装记录结构、删除 C:\TgsFinal 后从 out\game 直接启动、读档 3 条与独立战场 7 个战役均正常；结论=联接非必需、用户决定保留
| `P2-junction-ab-load.png`（图） | 244,622 | `7E971E3DD06FD876E2044F5A826E26C89807F571849C94A0A6428DBBD2FAEF0E` | 无 C:\TgsFinal 联接、直接从 out\game 启动时，载入进度 仍列出 未命名/R2/AutoSave
| `P2-junction-ab-campaign.png`（图） | 236,427 | `BF8DC016FE46FD9E2DD8A3183D821BEA48C446DFAFD8121AA74F6BE5B03A97BF` | 同上条件下的 独立战场 仍列出全部 7 个战役
## M3b 地图栅格（2026-11-30）

开栅格的六角网格由 `SystemPak\CellFrame.pa1` 平铺；补丁让它按 565 半载入（与 M3 同源），
证据与验收见 `M3b-grid-fix.txt`，三张对照图 `M3b-grid-before/after/off.png`。

## 约定

- 证据日志只读，不改写；重新跑产生的新日志放 `out\p1\run-<时间戳>\`，需要入库时新增文件并登记哈希。
- 截图在本机走 `CopyFromScreen`/`PrintWindow` 都有挂起风险（实测），因此 P1 证据以**窗口文本 + 退出码 + 事件日志**为准。
