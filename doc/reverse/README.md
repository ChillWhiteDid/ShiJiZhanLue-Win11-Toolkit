# doc\reverse\ —— 逆向资料（迁自 `世纪战略-Re`）

本目录是《世纪战略》（`Tgs.exe`）的逆向分析资料。**迁移日期：2026-11-28**；源目录：`世纪战略\世纪战略-Re\`（已迁空，仅剩迁移注记，见文末）。

- **唯一权威报告**：[`core/世纪战略-分析报告.md`](core/世纪战略-分析报告.md)（v1.3，35,326 B）。后续结论更新只改这一份（按报告 §10 变更记录升版），不新建第二份报告。
- **证据样本**：[`evidence/`](evidence/README.md)（`data1.mfm` 成员清单 CSV + `Cursor.bmp`），只读；改样本要新增文件并登记哈希。
- **后续专题**：放 [`topics/`](topics/README.md)（当前为空）。

## 1. 目录

| 目录 | 内容 | 用途 |
|---|---|---|
| `core\`（1 份 / 35,326 B） | `世纪战略-分析报告.md`（v1.3） | 数据格式、代码加载链、U 表（未解问题）的**唯一依据** |
| `topics\`（0 份） | 后续专题报告 | 单主题深挖（格式逆向、子系统分析），结论回写报告 U 表 |
| `evidence\`（2 份 / 244,179 B + README） | `data1.mfm-files.csv`（658 条成员路径/偏移/长度）、`Cursor.bmp`（`.pak` RLE 解出的 328×656 8bpp BMP） | 解析脚本与单元测试的**唯一样本存放处** |

## 2. 迁入清单与 SHA-256

| 文件（仓库内） | 大小 (B) | SHA-256 | 说明 |
|---|---|---|---|
| `doc\reverse\core\世纪战略-分析报告.md` | 35,326 | `1B6021D267B2FD15F888AAC505B83C4047803A11E1F10FFDCE59F7E91FB46625` | 原样迁入，未改一字 |
| `doc\reverse\evidence\data1.mfm-files.csv` | 27,931 | `8FE327E89B1FD33B5E484CC0BE592D0FA84B268CFBD736C64E63FDFCF687AB91` | 原样迁入 |
| `doc\reverse\evidence\Cursor.bmp` | 216,248 | `EECB8338E51549AFB8C62730C97CE8371CF4E635114C824863AE254F744CA8A2` | 原样迁入 |
| `tools\mfm-tool.ps1` | 6,257 | `C759196625DB379DE40432E08E0F5830F9E6A375623C84BE9A6F9B83582E793C` | **有改动**：仅把头部注释的引用路径改成新位置（原 6,208 B / `C20A735A…`）；BOM 保留、语法校验 0 错误，见 [`tools/README.md`](../../tools/README.md) |

## 3. 大体积派生物（不入库）

原 `世纪战略-Re\` 的两个改写容器已随迁移放到 `out\mfm\`（`.gitignore` 忽略），**不是分析原件、可随时重建**：

| 文件 | 大小 (B) | SHA-256 | 说明 |
|---|---|---|---|
| `out\mfm\data1.mod.mfm` | 56,326,969 | `0B208B50112565C45521CC641F38091E6343B8346962BB4A11EC509AC1FA36AE` | 用 `Cursor.bmp` 重新 RLE 压缩回写 `/SystemPak/Cursor.pak` 的容器 |
| `out\mfm\data1.replace-test.mfm` | 56,326,969 | 同上（**逐字节相同**） | 同一次 `replace` 的另一次输出 |

重建命令（对原版 `data1.mfm` 执行，不会覆盖原文件）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action replace `
  -Mfm out\game\data1.mfm -Path /SystemPak/Cursor.pak `
  -File doc\reverse\evidence\Cursor.bmp -Out data1.mod.mfm
# 输出 56,326,969 B，SHA-256 应为 0B208B50…36AE
```

## 4. 迁移时复核（2026-11-28）

| 检查项 | 结果 |
|---|---|
| 目标二进制 `世纪战略\世纪战略\Tgs.exe` | 368,640 B，SHA-256 `79A7603788438D8AABCF3E1922F319EA00A1D86E80F077DCCFB346A3822B309F`，与报告 §2.1 **一致** |
| REA 复核（`inspect_pe_imports`） | 6 个 DLL / 141 个函数 / imphash `c455e51fdcac848a94ae0f7ba714d082`，与报告 §2.4 **一致**（REA 6.8.0，2026-11-28；证据 ID `ev_074df9c63bfff1ae7dc30efe9255cb3e83bc46ceb1d49c52284136b12d21d3e4`，不跨 REA 重启） |
| 原版容器 `世纪战略\世纪战略\data1.mfm` | 56,337,307 B，SHA-256 `B12BF46CA0C07E8804C461289C7D720045429D02C4102C1D341D6D30F7E71AAD` |
| `mfm-tool.ps1 -Action verify` | `VERDICT: OK`（files 658，dataStart 15,621，sum(len) 56,321,686，末尾对齐 56,337,307） |
| `mfm-tool.ps1 -Action extract /SystemPak/Cursor.pak` | 53,591 B 成员 → 216,248 B BMP，SHA-256 `EECB8338…CA8A2` 与迁入证据样本**逐字节一致** |
| `mfm-tool.ps1 -Action replace` 复现 | 输出 56,326,969 B，SHA-256 `0B208B50…36AE` 与 `data1.mod.mfm` **逐字节一致** |

> 结论：分析报告、证据样本与容器工具三者互相闭合；迁移没有引入内容漂移。
>
> **报告原样迁入的已知内部不一致**（不改原文，记录在此）：报告 §1.1 / §2.2 写「3 个 Pak / 4 个 `.bmp`」，与同报告 §11 实测「`.pak` 76 / `.bmp` 2」冲突——以 §11 与 `data1.mfm-files.csv` 实测为准。§11.8.1 的「同目录 mfm-tool.ps1」在新仓库应为 `tools\mfm-tool.ps1`；第 395/492/514/640/732 行的 `世纪战略-Re\` 属历史路径。后续按报告 §10 升版时一并修正。

## 5. 规则

1. **唯一报告**：`core\世纪战略-分析报告.md` 是唯一权威。新结论写进该报告（升版本 + 变更记录），或先写 `topics\` 再回写报告 U 表；**不新建**「v2 版」「补充版」之类的第二份报告。
2. **证据只读**：`evidence\` 下的样本是历史取证记录，不修改；需要新样本时新增文件并在 `evidence\README.md` 登记哈希。
3. **路径基准**：文档内引用一律以**仓库根**为基准（`doc\reverse\...`、`out\game\...`），不再使用旧的 `世纪战略\世纪战略-Re\...`。
4. **大文件不入库**：游戏本体、`out\mfm\` 派生容器、解包产物全部由 `.gitignore` 忽略，需按本文 §3 重建。

## 6. 源目录去向

`世纪战略\世纪战略-Re\` 的内容已全部迁入本仓库：

- 报告 / CSV / BMP / 工具 → 本目录 + `tools\`（哈希见 §2）；
- 两个 56 MB 派生容器 → `out\mfm\`（§3）；
- 源目录现只剩一个 `README.md` 迁移注记（`世纪战略\世纪战略-Re\README.md`），**可安全删除**。
