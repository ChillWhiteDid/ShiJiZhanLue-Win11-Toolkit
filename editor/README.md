# editor\ —— 数据 / 存档编辑器（预留）

**状态：未实现（对应路线 P4）。本目录目前只有说明。**

计划：

- 技术栈：**.NET Framework 4.8 + WPF**（待拍板；Win10 1903+ / Win11 自带 4.8，用户零安装）；
- 解决方案 `TgsEdit.sln`，四个工程（参考同机《水浒传》编辑器）：
  - `src\TgsEdit.Core` —— 数据层（`.mfm` / `.pak` / `.ren` / `.mis` / `.Tgs` 解析与写盘；无 UI 依赖）；
  - `src\TgsEdit.Cli` —— 命令行（可脚本化，兼回归 golden 生成器）；
  - `src\TgsEdit.App` —— WPF 界面；
  - `tests\TgsEdit.Tests` —— 数据层自检；
- 构建：`build\build-editor.bat`（.NET SDK 8，`net48` 目标）；
- 写盘流程固定：干跑预览 → 备份 → 临时文件 → 原子替换 → 重读校验。

规划与可行性排序：[`doc\editor\数据与存档修改器规划.md`](../doc/editor/数据与存档修改器规划.md)
