# editor\ —— 世纪战略数据编辑器（TgsEdit）

> **发布：v2.0（2026-12-06）** 完整包（数据编辑器 2.0 + Win11 运行工具包 v1.0）见 [GitHub Releases v2.0](https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit/releases/tag/v2.0)；运行需要 **.NET Framework 4.8**；包内不含游戏本体。本版新增随机地图生成（独立任务，可预览/种子复现）与「覆盖当前关卡」（保留标题、自动备份、原子写）、地形过渡（保留山体 `+4` 季节样式、山脚 2 格地表跟随、写盘前自动过渡、画山自动过渡），并修复随机地图地形边界/河流/山体/道路连通性与阵营配色。打包命令：`build\build-editor.bat` + `powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-combined-release.ps1 -Version 2.0`。

**.NET Framework 4.8 + WPF** 桌面编辑器：打开游戏目录，编辑 `.mis` 任务/关卡、`.Tgs` 存档、`.ren` 单位数值，并按规范安全写回（备份到 `<游戏根>\backup\`，原子替换 + 重读校验）。
设计依据：[`../doc/editor/编辑器UI开发说明.md`](../doc/editor/编辑器UI开发说明.md) + [`../doc/editor/design/shijizhanlue-editor/`](../doc/editor/design/shijizhanlue-editor/)。

## 当前状态（2026-12-03，阶段 1–8 完成）

| 项 | 状态 |
|---|---|
| 工程骨架（net48 / WPF / 三工程 + sln + build 脚本 + 回归脚本） | ✅ 可编译、可回归 |
| 共用外壳（标题栏 32 / 左导航 212 / 主区 / 状态栏 28，8 项导航 + 跳转表） | ✅ |
| 开始页（`empty.html`，v1 与「关于」共用） | ✅ |
| 游戏目录页（`game-folder.html`，真实扫描 + 检查器） | ✅ |
| 关卡 · 地形（`level-terrain.html`，六角地图 + 单元格 5 字节编辑 + 地图内单位编辑/新增/删除/单位刷 + 脏计数 + 写盘） | ✅ |
| 关卡 · 城市（`level-cities.html`，城市表 + 名称/阵营/坐标/8 建筑槽/定位小地图） | ✅ |
| 关卡 · 单位（`level-units.html`，搜索/阵营筛选/有改动 + 坐标编组/名称/7 属性/15 战术标志/分布） | ✅ 浏览与字段编辑 |
| 关卡 · 摘要与文本（`level-brief.html`，概览 + 7×7 关系矩阵 + 玩家阵营 + 四段文本） | ✅ |
| 存档 · 头部与资金（`save.html`，文件结构条 + 7 阵容资金 + 头部参数 + 四段文本 + 改动清单） | ✅ |
| 存档 · 城市（`save-cities.html`，城市表 + 归属 + 8 建筑槽 + 游戏内效果预览） | ✅ |
| 单位数值（`units.html`，18 单位目录 + 10 级 × 8 变体槽 + 基础属性/攻防/12 地形消耗 + 真实 .pa1 预览） | ✅ |
| 图像资源（`image-assets.html`，.pak/.pa1 列表 + 真实帧预览 + .ren 引用检测 + 只读） | ✅ |
| data1.mfm 容器浏览（`data1-mfm.html`，658 成员 + 图像预览 + 不变量校验 + 容器只读） | ✅ |
| 偏好设置（`settings.html`，游戏目录/写盘与备份/界面显示/关于 4 组，持久化 settings.json） | ✅ |
| 关于页（设计稿无独立页，按说明书 §11 拆出：版本/格式状态/写盘边界） | ✅ |
| 写入确认对话框（`write-dialog.html`，摘要 + 改动清单 + 写盘管线 + 预演结果，Enter/Esc） | ✅ 关卡/存档/单位三处写盘共用 |
| `.mis` 解析（Core） | ✅ 23/23 解析→重建逐字节一致；网格/城市/单位/文本/关系矩阵读写齐备 |
| `.Tgs` 解析（Core） | ✅ 4/4 样本精确铺满；资金/城市/单位/文本/网格读写齐备（无校验和） |
| `.ren` 解析（Core） | ✅ 18 单位 / 350 填充槽精确铺满；槽 s32 字段 / `_PIC` / 动画路径读写 |
| `.pa1`(PAKB) 解码（Core） | ✅ 8bpp/16bpp 行 RLE 解码为 ARGB；单位页用 data1.mfm 内真实帧预览 |
| `.pak` 解码（Core） | ✅ 24 B 头 + RLE→BMP，76/76 全量解压通过；图像资源页真实预览 |
| `data1.mfm` 容器（Core） | ✅ 658 成员、偏移累计闭合；容器页只读浏览 + 图像成员解码 |

## 目录结构

```
editor\
├─ TgsEdit.sln
├─ Directory.Build.props          net48 + CodePage 65001 + 参考程序集包
├─ src\TgsEdit.Core\              数据层（唯一权威解析实现；无 UI 依赖）
│  ├─ GameLocator.cs              游戏目录识别（Tgs.exe / data1.mfm / Standard / Mission / Save）
│  ├─ GameDirectoryInfo.cs
│  ├─ MfmFile.cs                  data1.mfm 容器解析（记录树 + 偏移累加 + 不变量）
│  ├─ TextCodec.cs                GBK(936) 编解码 / NUL 截断
│  ├─ FileIo.cs                   备份 → 临时文件 → 原子替换 → 重读校验
│  └─ FormatUtil.cs
├─ src\TgsEdit.App\               WPF 界面
│  ├─ Theme\Dark.xaml             设计 tokens 全量资源（颜色/字号/按钮/导航/表格/滚动条）
│  ├─ Theme\Icons.xaml            由 icons.svg 生成（勿手改，见 tools\gen-icons.ps1）
│  ├─ Controls\IconPresenter.cs   24×24 线性图标渲染
│  ├─ Infrastructure\             ObservableObject / RelayCommand / 转换器
│  ├─ Services\AppSettings.cs     %APPDATA%\TgsEdit\settings.json
│  ├─ ViewModels\                 ShellViewModel（导航/状态栏/游戏目录）、NavEntry
│  ├─ Views\                      ShellWindow / PageBase / StartPage / GameFolderPage / PlaceholderPage
│  └─ SmokeRunner.cs              --smoke：1440×900 逐页离屏渲染 + 贴底/对比度/点击区自检
└─ tests\TgsEdit.Tests\           数据层自检（自带极简运行器）
```

## 构建与运行

```powershell
# 构建（自动找 REA\tools\dotnet；net48 单进程 MSBuild）
build\build-editor.bat

# 启动
editor\src\TgsEdit.App\bin\Release\net48\TgsEdit.exe
# 直接指定游戏目录启动
editor\src\TgsEdit.App\bin\Release\net48\TgsEdit.exe --game <游戏目录>

# 一键回归（构建 → 单测 → app-smoke 12 页截图）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\editor-regress.ps1

# 单独跑界面自检（输出 out\tmp\app-smoke\smoke-*.png + smoke.log）
editor\src\TgsEdit.App\bin\Release\net48\TgsEdit.exe --smoke --game out\game --out out\tmp\app-smoke
```

> 注意：WPF 是 GUI 子系统程序，PowerShell 里 `& exe` 不会等待；脚本里用 `System.Diagnostics.Process.WaitForExit()`（见 `tools\editor-regress.ps1`）。

## 设计资源约定

- 颜色/字号/尺寸只在 `Theme\Dark.xaml` 定义，页面用资源键，不写死色值；主色 `#3668cc`，`--text-3` 不低于 `#9a9ca2`（对比度已实测）。
- 图标：`tools\gen-icons.ps1` 从设计稿 `icons.svg` 生成 `Theme\Icons.xaml`（键名 `Icon.i-xxx`），改了设计稿图标才重跑。
- 设计稿 1440×900；本工程外壳 `Width=1440 Height=900`、`WindowStyle=None` + 自定义标题栏，`--smoke` 会断言整窗 900 且状态栏贴底。
- 已知设计文档与 tokens.css 的差异：开发说明 §3.5/§4 写检查器 440px，但 `tokens.css --w-inspector: 420px`（设计稿 HTML 实际按 420 渲染）。本工程按 **420** 实现，待设计方确认后再统一。

## 下一步（按开发说明执行顺序）

3. ✅ 关卡 · 地形（六角地图 41×41、单元格 5 字节编辑、恢复/重载、备份+原子写盘确认）
4. ✅ 关卡 城市 / 单位 / 摘要与文本（城市 100B + 8 建筑槽、单位 0x118 记录、四段文本 + 7×7 矩阵）
5. ✅ 存档 头部与资金 / 城市（`.Tgs` 解析进 Core，4/4 铺满校验）
6. ✅ 单位数值（`.ren` 解析 + `Pa1File` 真实 `.pa1` 帧预览 + 写盘链路）
7. ✅ 图像资源 / data1.mfm / 偏好设置 / 关于页（`.pak` RLE 解码进 Core，资源页只读）
8. ✅ 写入确认对话框（设计稿模态框，关卡/存档/单位三处共用；写盘管线不变）

## 实现时发现的设计缺口（已按合理方式补，待设计确认）

- **任务切换入口**：`level-terrain.html` 页面头没有切换 `.mis` 的控件。实现为页面头「任务名 + ▾」下拉（视觉上贴近原稿），列出 Standard/Mission 的 23 个任务。
- **检查器宽度**：开发说明 440px vs `tokens.css` 420px，本工程按 420。
- **写盘确认**：设计稿是独立页面 `write-dialog.html`；已实现为 `Dialogs\WriteConfirmDialog` 模态框（摘要/改动清单/写盘管线/预演结果，Enter 确认、Esc 取消），关卡、存档、单位数值三处写盘共用。
- **移动消耗**：需要 `TgsUnit.ren` 的 12 项地形移动表；第 6 步接入，地形页当前显示「—」。
- **单位表列**：`.mis` 单位记录**不含**「兵力/机动/燃油/弹药」（那是运行时/`.ren` 槽数据），表格改为真实字段：归属/部队名/指挥官/组/编号/等级/变体/坐标/战术标志/记录偏移；检查器可编辑 7 属性与 15 战术标志。
- **新增/删除记录**：城市/单位/地图格的数量写死在文件头与偏移恒等式里，暂不开放增删（按钮置灰 + tooltip 说明），只做等长字段编辑。
- **城市排序**：设计稿说「改坐标后写盘会自动重排」；实测游戏加载时按 (Y,X) 自行插入有序链表，文件内顺序不影响运行，因此不重排（界面已按真实行为写提示）。
- **存档单位/网格视图**：设计稿这两个页签没有页面（链接到单位数值页/无），实现为置灰页签 + tooltip 说明。
- **存档城市建筑槽顺序**：存档城市记录的 8 个建筑 dword 按「对象顺序」存放——槽 i 对应建筑类型 (i+2)%8（用 6 个城市逐城验证）；界面按类型顺序显示并在读写时映射回槽位。
- **建筑等级范围**：设计稿写 0–8，但 4 个存档与 23 个 .mis 实测存在 10 级；编辑范围按 0–10 实现（提示里注明）。
- **存档页「与关卡对照」**：显示同名 .mis 的尺寸/城市/单位/玩家阵营对比（标题唯一匹配）；「复制到关卡」跨文件写入暂未开放。
- **存档文本**：设计稿只读展示；实现也保持只读（编辑入口在对应的 `.mis` 关卡页，避免两份文本漂移）。
- **单位页「战术标志 +0xB4 · 15 位」**：设计稿这一卡写的是 `.mis` 单位记录的战术标志；`.ren` 槽的 +0xB4 落在 12 地形消耗块（+0xA8..+0xD7）内，不是标志位。实现改为「子类型与范围值」（+0x2C / +0x6C / +0x70 / +0x74），战术标志仍在关卡单位页编辑。
- **单位页动作/朝向**：待机/移动/攻击、↑→↓← 与帧号的映射需要 MAN.LIB 动画表（分析报告 §5）；本阶段置灰，帧用资源包原始序号（48 帧可逐帧翻看）。
- **单位页「写入前检查」**：设计稿写死「关卡的 90 条单位记录引用了该单位」，无法在 .ren 内确定引用数；改为通用检查（自动备份、重进关卡生效、槽偏移/填充状态）。
- **单位目录计数**：设计稿显示 50/30 等（总槽位）；实现显示真实已填充槽数（如常规步兵 30/50），tooltip 补总数。
- **图像资源页「导出所选为 PNG」**：只读边界要求「只写 .mis / .Tgs / .ren 与 backup\」，导出会在游戏目录外生成新文件，按钮保持置灰 + tooltip；替换成员也未开放（设计为只读，且 §11 要求先补 `.pak` 正式规格）。
- **图像资源页表格**：设计稿的「位置/位深/压缩后/帧数/引用」按真实 `data1.mfm` 成员计算；`.pak` 的位深在检查器里解压 BMP 后给出（列表只读头信息），引用检测只覆盖 `TgsUnit.ren` 槽路径（界面图集由代码加载，无静态路径表）。
- **data1.mfm 页**：真实容器是记录树 + 数据区（无设计稿所说的偏移表/RLE 成员压缩），界面按真实结构展示 `dataStart`、成员偏移累计与不变量；不提供成员替换。
- **偏好设置**：设计稿后三个分组未给内容，按 §11 建议补齐并真实持久化到 `%APPDATA%\TgsEdit\settings.json`（旧文件缺字段按默认值迁移）；「检测游戏进程」目前只在设置页显示检测结果，状态栏提醒待接入。
- **关于页**：设计稿与开始页共用 `empty.html`，按 §11 拆出独立页（版本、格式状态、写盘边界、设计稿来源）。
- **写入确认对话框**：设计稿里的「同时覆盖同名存档」与「写盘前校验字段范围」两个选项，前者跨文件写入未开放（置灰），后者在编辑时已做范围限制（勾选但禁用说明）。
