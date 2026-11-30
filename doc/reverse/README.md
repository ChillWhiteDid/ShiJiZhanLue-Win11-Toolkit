# doc\reverse\ —— 逆向资料（迁自 `世纪战略-Re`）

本目录是《世纪战略》（`Tgs.exe`）的逆向分析资料。**迁移日期：2026-11-28**；源目录：`世纪战略\世纪战略-Re\`（已迁空，仅剩迁移注记，见文末）。

- **唯一权威报告**：[`core/世纪战略-分析报告.md`](core/世纪战略-分析报告.md)（**v3.3，73,336 B**；迁移时为 v1.3 / 35,326 B）。后续结论更新只改这一份（按报告 §10 变更记录升版），不新建第二份报告。
- **证据样本**：[`evidence/`](evidence/README.md)（`data1.mfm` 成员清单 CSV + `Cursor.bmp`），只读；改样本要新增文件并登记哈希。
- **专题**：放 [`topics/`](topics/README.md)（已有 1 份：图形初始化链）。

## 0. 已有分析结论（摘要）

> 本节原在仓库根 `README.md` §1，2026-11-30 移入本目录，使仓库文档自包含。

完整内容与证据等级见 [`core/世纪战略-分析报告.md`](core/世纪战略-分析报告.md)（v3.3）。五条对后续工作最关键的事实：

| # | 结论 | 证据等级 |
|---|---|---|
| 1 | `Tgs.exe` 是 **1999-05-08 构建**的 PE32 / i386 程序，MSVC + **静态 CRT**、**未加壳**（熵 6.24）、无 .NET / 无网络 / 纯 2D。SHA-256 `79A76037…B309F`，368,640 B。 | [观察] 报告 §2 |
| 2 | 资源高度外置：`data1.mfm` 是**未压缩的自定义容器**（658 个成员：580 个 `.pa1`、76 个 `.pak`、2 个 `.bmp`）；`.pak` = 24 字节头 + **RLE 压缩的 BMP**，解压 / 重压 / 回写往返已验证。 | [观察] 报告 §11 |
| 3 | 真正的瓶颈是**工程量而非工具**：约 900–1,500 个无符号函数；按模块重写或数据层修改才是高性价比路径。 | [推断] 报告 §5 |
| 4 | **Win11 不能运行的原因已定案**：`IDirectDraw::SetDisplayMode` 任意模式均 `DDERR_UNSUPPORTED`；原版请求 **16bpp** 独占全屏，失败后弹 `SetDisplayMode fail` → 退出码 0；窗口模式补丁不足，必须进程内 DirectDraw 中间层（P2 已完成，可启动并进关卡）。 | [观察] 报告 §12.9、[`../shim/P1-兼容性实测.md`](../shim/P1-兼容性实测.md)、[`../shim/P2-中间层原型.md`](../shim/P2-中间层原型.md) |
| 5 | **P3 数据格式（`TgsUnit.ren` 完成，2026-11-30）**：容器 / 组 / 单位 / 10 级×8 变体槽网格、加载器、槽查找、对象映射、显示名、战斗字段（机动/燃油/弹药/射程/攻 5 域/防 5 域/HP 系数/队伍/类别/空间域/目标大类/8 战术标志）、关卡单位记录（0x118B）均已解；HP 显示机制定名、R7 结案；解析工具 `tools\ren-parse.ps1` `verify` ALL PASS（18 单位/350 槽）；剩余未解字段逐项记录在规格 §6.17。 | [观察] 报告 §4.4、[`../editor/TgsUnit.ren-格式.md`](../editor/TgsUnit.ren-格式.md) |

`data1.mfm` 容器关键不变量（`tools/mfm-tool.ps1 -Action verify` 会校验）：

```
u32@0x00            == dataStart（15,621）
sum(所有成员长度)    == 文件大小 − dataStart（56,321,686 = 56,337,307 − 15,621）
末成员 offset + len == 文件大小
```
## 1. 目录

| 目录 | 内容 | 用途 |
|---|---|---|
| `core\`（1 份 / 73,336 B） | `世纪战略-分析报告.md`（v3.3，含 §0.1 引擎体检、附录 B Win11 实测、§12.9 不能运行原因定案、§4.4 `TgsUnit.ren` 格式与字段验证） | 数据格式、代码加载链、图形初始化链、Win11 根因、U 表（未解问题）的**唯一依据** |
| `topics\`（1 份） | `世纪战略-图形初始化链.md` | 单主题深挖；结论已回写报告附录 B |
| `evidence\`（2 份 / 244,179 B + README） | `data1.mfm-files.csv`（658 条成员路径/偏移/长度）、`Cursor.bmp`（`.pak` RLE 解出的 328×656 8bpp BMP） | 解析脚本与单元测试的**唯一样本存放处** |

## 2. 迁入清单与 SHA-256

| 文件（仓库内） | 大小 (B) | SHA-256 | 说明 |
|---|---|---|---|
| `doc\reverse\core\世纪战略-分析报告.md` | 73,336 | `082D9D68A6D922A7592892A0E942071E08DF3F0C660EBA55B1D30ED5621715DA` | **v3.3**：迁移时原样为 v1.3 / 35,326 B / `1B6021D2…`；2026-11-28 追加 §0.1、附录 B、§12.9；2026-11-30 升 v1.6 同步 P2.1；同日升 v1.7 记录 P3 容器/槽网格；再升 v1.8 记录加载器/对象映射与字段差分；再升 v1.9 消费端函数；再升 v2.0 关卡单位记录与 Frida 取证；再升 v2.1 地图坐标/链表与 HP 否定结论；再升 v2.2 沙漠之狐约定；再升 v2.3 选中/攻击实验；再升 v2.4 引用结构；再升 v2.5 攻击复现；再升 v2.6 攻防数组；再升 v2.7 战术/移动/统计；再升 v2.8 槽偏移/大类；再升 v2.9 维护费/造价；再升 v3.0 AI 字段组；再升 v3.1 HP 定名；再升 v3.2 分类表；再升 v3.3 解析收口 |
| `doc\reverse\evidence\data1.mfm-files.csv` | 27,931 | `8FE327E89B1FD33B5E484CC0BE592D0FA84B268CFBD736C64E63FDFCF687AB91` | 原样迁入 |
| `doc\reverse\evidence\Cursor.bmp` | 216,248 | `EECB8338E51549AFB8C62730C97CE8371CF4E635114C824863AE254F744CA8A2` | 原样迁入 |
| `tools\mfm-tool.ps1` | 6,257 | `C759196625DB379DE40432E08E0F5830F9E6A375623C84BE9A6F9B83582E793C` | **有改动**：仅把头部注释的引用路径改成新位置（原 6,208 B / `C20A735A…`）；BOM 保留、语法校验 0 错误，见 [`tools/README.md`](../../tools/README.md) |

## 3. 大体积派生物（不入库）

原 `世纪战略-Re\` 的两个改写容器已随迁移放到 `out\mfm\`（`.gitignore` 忽略），**不是分析原件、可随时重建**。

> 2026-11-30 仓库清理时已删除 `out\mfm\`；需要时按 §4 的命令重新生成，SHA-256 应与下表一致。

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
| 目标二进制 `out\game\Tgs.exe` | 368,640 B，SHA-256 `79A7603788438D8AABCF3E1922F319EA00A1D86E80F077DCCFB346A3822B309F`，与报告 §2.1 **一致**（游戏目录已由用户移入 `out\game\`；仓库外另有压缩包 `..\世纪战略.zip`） |
| REA 复核（`inspect_pe_imports`） | 6 个 DLL / 141 个函数 / imphash `c455e51fdcac848a94ae0f7ba714d082`，与报告 §2.4 **一致**（REA 6.8.0，2026-11-28；证据 ID `ev_074df9c63bfff1ae7dc30efe9255cb3e83bc46ceb1d49c52284136b12d21d3e4`，不跨 REA 重启） |
| 原版容器 `out\game\data1.mfm` | 56,337,307 B，SHA-256 `B12BF46CA0C07E8804C461289C7D720045429D02C4102C1D341D6D30F7E71AAD` |
| `mfm-tool.ps1 -Action verify` | `VERDICT: OK`（files 658，dataStart 15,621，sum(len) 56,321,686，末尾对齐 56,337,307） |
| `mfm-tool.ps1 -Action extract /SystemPak/Cursor.pak` | 53,591 B 成员 → 216,248 B BMP，SHA-256 `EECB8338…CA8A2` 与迁入证据样本**逐字节一致** |
| `mfm-tool.ps1 -Action replace` 复现 | 输出 56,326,969 B，SHA-256 `0B208B50…36AE` 与 `data1.mod.mfm` **逐字节一致** |

> 结论：分析报告、证据样本与容器工具三者互相闭合；迁移没有引入内容漂移。
>
> **v1.4 / v1.5 修正与定案记录**：报告 §1.1 / §2.2 的旧成员数（`3 Pak / 4 bmp`）与 §11 实测（`76 pak / 2 bmp`）冲突，已在 v1.4 按 §11 修正；§11.8.1 的「同目录 mfm-tool.ps1」已改为 `tools\mfm-tool.ps1`。报告正文中 `世纪战略-Re\` 路径保留为历史取证记录。v1.5 新增 §12.9：**原版在 Win11 不能运行的直接原因 = `IDirectDraw4::SetDisplayMode(桌面宽高,16bpp)` 返回 `DDERR_UNSUPPORTED`，游戏弹 `SetDisplayMode fail` 后退出码 0**；窗口化补丁不足，必须进程内 DirectDraw 中间层（P2 假 DirectDraw 原型已过片头作为反证）。

## 5. 规则

1. **唯一报告**：`core\世纪战略-分析报告.md` 是唯一权威。新结论写进该报告（升版本 + 变更记录），或先写 `topics\` 再回写报告 U 表；**不新建**「v2 版」「补充版」之类的第二份报告。
2. **证据只读**：`evidence\` 下的样本是历史取证记录，不修改；需要新样本时新增文件并在 `evidence\README.md` 登记哈希。
3. **路径基准**：文档内引用一律以**仓库根**为基准（`doc\reverse\...`、`out\game\...`），不再使用旧的 `世纪战略\世纪战略-Re\...`。
4. **大文件不入库**：游戏本体、`out\mfm\` 派生容器、解包产物全部由 `.gitignore` 忽略，需按本文 §3 重建。

## 6. 源目录去向

`世纪战略\世纪战略-Re\` 的内容已全部迁入本仓库，**源目录已由用户于 2026-11-28 删除**（本仓库是唯一副本）：

- 报告 / CSV / BMP / 工具 → 本目录 + `tools\`（哈希见 §2；报告已在 v1.4 续写附录 B 与修正旧数字）；
- 两个 56 MB 派生容器 → `out\mfm\`（§3）；
- 原版游戏目录（`Tgs.exe` 等 49 个文件，148,350,238 B）由用户移入 `out\game\`（不入库），仓库外另有压缩包 `..\世纪战略.zip`。
