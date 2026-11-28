# doc\shim\evidence\ —— 中间层/兼容性测试证据

本目录保存 P1/P2 阶段的可复现证据（文本日志，体积小）。原始运行目录在 `out\`（不入库）。

| 文件 | 大小 (B) | SHA-256 | 来源 |
|---|---|---|---|
| `P1-probe-stdout.txt` | 2,144 | `C54FD944A06EC665343F14C90FE1EE44022C7AF840D3256CCF85A498150BCD6A` | `shim\probe\probe.exe` 在 Win11 本机的完整输出（DirectDraw 能力探针） |
| `P1-run-original.log` | 1,447 | `F8FE0F95B8994B071694B4F0087CE655943FB1557085EF15EC4D0B6D2E71C414` | `tools\observe-game.ps1 -AutoOk` 对**未修改** `out\game\Tgs.exe` 的观察日志（弹窗 `SetDisplayMode fail`，点确定后退出码 0） |
| `P1-run-windowed-patched.log` | 4,092 | `AADD746D51576876894254A12BF507B650073793393DEA0EFF73811A4D37FE00` | 对「强制窗口模式」补丁副本的观察日志（弹窗 `DirectDraw Init FAILED`） |
| `P1-windowed-patch-info.txt` | 448 | `B960E0180399AFD1828E2EA839DAB7DC443FA05E0572CCBFEAC69BD6C1F79800` | 补丁字节/偏移/original-hash 说明 |
| `P2-run-summary.txt` | 7,394 | `7C8800061B873F15411F42E08C016822E1CEAC9BAED7BA0BADD537A546A871D4` | P2 原型长时运行摘要（源日志 `out\game\ddraw-proxy.log` 19,831 行 / 1,199,737 B / SHA-256 `C121604D…92FD`；运行 203.33 s、退出码 0） |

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
```

## 约定

- 证据日志只读，不改写；重新跑产生的新日志放 `out\p1\run-<时间戳>\`，需要入库时新增文件并登记哈希。
- 截图在本机走 `CopyFromScreen`/`PrintWindow` 都有挂起风险（实测），因此 P1 证据以**窗口文本 + 退出码 + 事件日志**为准。
