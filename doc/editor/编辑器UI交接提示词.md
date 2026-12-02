# 交接提示词 — 世纪战略数据编辑器 UI → WPF 实现

> 用途：把本段**整段**复制给负责代码开发的 agent。它在新的会话里执行，不共享本会话上下文，所以路径与约束都写全了。
> 配套文档：同目录 [`编辑器UI开发说明.md`](编辑器UI开发说明.md)（设计基线，配合阅读）。

---

## 目标

把**已定稿的设计稿**实现为可运行的真实程序：

`ShiJiZhanLue-Win11-Toolkit\editor\` 下新建 **.NET Framework 4.8 + WPF** 应用，产出「世纪战略」数据编辑器 —— 能打开游戏目录、编辑 `.mis` 任务关卡 / `.Tgs` 存档 / `.ren` 单位数值，并按规范安全写回。

目标是**按设计稿写代码**，不是重新设计。

---

## 完成标准（达成即视为任务完成）

1. 应用能在 net48 下编译运行，启动即进入「开始」页，可打开游戏目录。
2. 13 个页面**全部实现**且与设计稿一致：

   | # | 页面 | 文件 |
   |---|---|---|
   | 1 | 开始 | `empty.html` |
   | 2 | 游戏目录 | `game-folder.html` |
   | 3 | 单位数值 | `units.html` |
   | 4 | 图像资源 | `image-assets.html` |
   | 5 | 关卡 · 地形 | `level-terrain.html` |
   | 6 | 关卡 · 城市 | `level-cities.html` |
   | 7 | 关卡 · 单位 | `level-units.html` |
   | 8 | 摘要与文本 | `level-brief.html` |
   | 9 | 存档 · 头部与资金 | `save.html` |
   | 10 | 存档 · 城市 | `save-cities.html` |
   | 11 | data1.mfm | `data1-mfm.html` |
   | 12 | 偏好设置 | `settings.html` |
   | 13 | 写入确认（对话框） | `write-dialog.html` |

3. 写盘链路可用：**干跑预览 → 备份到 `<游戏根>\backup\<原名>.<时间戳>.bak` → 写临时文件 → 原子替换 → 重读校验 → 失败回滚**，不静默覆盖。
4. 每屏自检通过：1440×900 下整窗高 = 900、状态栏贴底；文字对比度 ≥ 4.5:1；点击区 ≥ 24×24。
5. `tools\editor-regress.ps1` 全绿（构建 → 单测 → app-smoke 逐页截图）。

---

## 输入（设计的权威来源）

| 材料 | 路径（相对 `WorkingDir\世纪战略\ShiJiZhanLue-Win11-Toolkit\`） | 作用 |
|---|---|---|
| 开发说明 | `doc\editor\编辑器UI开发说明.md` | **全文必读**：§3 视觉规范、§4 外壳骨架、§6 逐屏规格、§9 验收清单、§10 踩坑 |
| 设计稿 | `doc\editor\design\shijizhanlue-editor\` | 13 屏 HTML + `tokens.css`（83 变量）+ `app.css` + `icons.svg` + `components\` |
| 格式规格 | `doc\editor\mis-任务关卡格式.md` 等 4 份 | 字段与偏移的唯一依据 |
| 参考资料 | `WorkingDir\ShuiHu\ShuiHu-Win11-Layer\editor\` | 水浒编辑器（同为 net48 + WPF），照搬工程结构与写盘流程，**但配色换成本设计的** |

---

## 约束

- **目录**：`editor\src\TgsEdit.{Core,App}` + `tests\TgsEdit.Tests` + `TgsEdit.sln` + `build\build-editor.bat`；产物落 `editor\**\bin`，不要放进 `bin\`。
- **数据层唯一**：`.mis / .Tgs / .ren / .pak / .pa1` 的解析只在 `TgsEdit.Core`，UI 不重复实现。
- **编码**：GBK 936，按原始字节读写，显示层再解码。
- **只读边界**：只写 `.mis / .Tgs / .ren` 与 `backup\`；不动 `Tgs.exe`、`ddraw.dll`、启动脚本。
- **配色**：只用资源字典键，不写死色值；主色 `#3668cc`，`--text-3` 不得浅于 `#9a9ca2`（这两处为对比度调过）。
- **导航**：8 项目标以说明书 §2 表格为准，逐项核对，不要按图标推断。

---

## 禁止

- 移植设计稿 HTML 里的 `<script>`（那只是静态演示）。
- 自行改动 `doc\editor\design\` 下的设计稿；发现设计问题**先报告**再动手。
- 自动 `git commit` / `git push`；提交前先列文件清单与拟用 message 等确认。
- 重装 REA / Ghidra / IDA。

---

## 执行顺序（每完成一步停下来自检）

1. 搭外壳：标题栏 32 + 左导航 212 + 主区 + 检查器 440 + 状态栏 28；`tokens.css` 转资源字典。
2. 游戏目录页（只读，练手）。
3. 关卡 · 地形（六角地图渲染 + 单元格 5 字节编辑）。
4. 关卡 · 城市 / 单位 / 摘要与文本。
5. 存档 · 头部与资金 / 城市。
6. 单位数值（含真实 `.pa1` 帧预览，替换设计稿的演示像素画）。
7. 图像资源、data1.mfm、偏好设置、开始页。
8. 写入确认对话框 + 真实写盘链路。

---

## 交付物

- 可运行的 `editor\` 工程与构建脚本。
- 每阶段简报：改了哪些文件、跑了什么验证、结果如何、还有什么没做。
- 遇到设计稿未覆盖的事项（说明书 §11），先列出等确认，不要自己拍板。