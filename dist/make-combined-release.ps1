#requires -Version 5.1
<#
  make-combined-release.ps1 — 生成「世纪战略」完整包（数据编辑器 + Win11 运行工具包）
  dist\ShiJiZhanLue-vX.Y.zip

  用法：
    powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-combined-release.ps1 -Version 2.0

  前置：
    - 已运行 build\build-editor.bat / build\build-proxy.bat / build\build-hook.bat；
    - 已运行 dist\make-editor-release.ps1 -Version <同版本>（生成 ShiJiZhanLue-Editor-vX.Y.zip）；
    - 已运行 dist\make-release.ps1 -Version 1.0（生成 ShiJiZhanLue-Win11-Toolkit-v1.0.zip）。

  产物：
    - dist\ShiJiZhanLue-vX.Y.zip（Editor\ + Win11-Toolkit\ + 顶层「使用说明.txt」）；
    - dist\SHA256SUMS-vX.Y.txt。
    Release 只上传这个完整包；中间的编辑器包/工具包仅在本地或流水线内部使用。
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$ToolkitVersion = '1.0',
    [string]$OutDir = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = $PSScriptRoot }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

$editorZip = Join-Path $OutDir ('ShiJiZhanLue-Editor-v' + $Version + '.zip')
$toolkitZip = Join-Path $OutDir ('ShiJiZhanLue-Win11-Toolkit-v' + $ToolkitVersion + '.zip')
foreach ($p in @($editorZip, $toolkitZip)) {
    if (-not (Test-Path -LiteralPath $p)) {
        throw ('缺少中间包：' + $p + '（先运行 dist\make-editor-release.ps1 / dist\make-release.ps1）')
    }
}

# 版本一致性检查：Directory.Build.props / App.xaml.cs
$props = Get-Content -LiteralPath (Join-Path $root 'editor\Directory.Build.props') -Raw -Encoding UTF8
$app = Get-Content -LiteralPath (Join-Path $root 'editor\src\TgsEdit.App\App.xaml.cs') -Raw -Encoding UTF8
$vProps = ([regex]::Match($props, '<Version>([^<]+)</Version>')).Groups[1].Value
$vApp = ([regex]::Match($app, 'AppVersion\s*=\s*"([^"]+)"')).Groups[1].Value
if ($vProps -ne $Version -or $vApp -ne $Version) {
    throw ('版本号不一致：-Version=' + $Version + ' / Directory.Build.props=' + $vProps + ' / AppVersion=' + $vApp)
}
Write-Host ('版本检查通过：Directory.Build.props = AppVersion = ' + $Version)

$name = 'ShiJiZhanLue-v' + $Version
$zipPath = Join-Path $OutDir ($name + '.zip')
$stageRoot = Join-Path $env:TEMP ('tgs-combined-release-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$stage = Join-Path $stageRoot $name
New-Item -ItemType Directory -Path $stage -Force | Out-Null

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($editorZip, (Join-Path $stage 'Editor'))
[IO.Compression.ZipFile]::ExtractToDirectory($toolkitZip, (Join-Path $stage 'Win11-Toolkit'))

# ---- 发版包内容校验（固定规则，权威副本见仓库根 AGENTS.md 的「发版规则」）----
$required = @(
    'Editor\TgsEdit.exe', 'Editor\TgsEdit.Core.dll', 'Editor\TgsEdit.exe.config',
    'Editor\启动编辑器.cmd', 'Editor\使用说明.txt', 'Editor\LICENSE',
    'Win11-Toolkit\bin\ddraw.dll', 'Win11-Toolkit\bin\tgs-hook.dll',
    'Win11-Toolkit\tools\start-game.cmd', 'Win11-Toolkit\tools\start-game.ps1',
    'Win11-Toolkit\tools\remove-install-junction.ps1',
    'Win11-Toolkit\out\game\PUT-GAME-FILES-HERE.txt',
    'Win11-Toolkit\LICENSE', 'Win11-Toolkit\使用说明.txt'
)
foreach ($rel in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $stage $rel))) { throw ('完整包缺少必需文件：' + $rel) }
}
$allowedTools = @('start-game.cmd', 'start-game.ps1', 'remove-install-junction.ps1')
foreach ($f in (Get-ChildItem -LiteralPath (Join-Path $stage 'Win11-Toolkit\tools') -File)) {
    if ($allowedTools -notcontains $f.Name) { throw ('tools\ 含不允许进入发布包的文件：' + $f.Name + '（见 AGENTS.md 发版规则 4）') }
}
if (Test-Path -LiteralPath (Join-Path $stage 'Win11-Toolkit\build')) {
    throw '完整包不应包含 build\（见 AGENTS.md 发版规则 4）'
}
$badDoc = Get-ChildItem -LiteralPath (Join-Path $stage 'Win11-Toolkit\doc') -Recurse -File | Where-Object { $_.FullName -match '\\(evidence|design)\\' }
if ($badDoc) { throw ('doc\ 含禁止目录（evidence/design）：' + $badDoc[0].FullName) }
$allowedTop = @('使用说明.txt', 'Editor', 'Win11-Toolkit')
foreach ($item in (Get-ChildItem -LiteralPath $stage)) {
    if ($allowedTop -notcontains $item.Name) { throw ('完整包根目录含多余内容：' + $item.Name) }
}
Write-Host '包内容校验通过（AGENTS.md 发版规则）'

$readme = @"
《世纪战略》v$Version 完整包
========================

本包同时包含两个组件（均为便携版，不含游戏本体）：

1. Editor\ —— 数据编辑器 TgsEdit $Version（App Version $Version）
   - 需要 Windows 10/11 + .NET Framework 4.8（Win11 自带）；
   - 双击 Editor\启动编辑器.cmd 或 Editor\TgsEdit.exe；
   - 点「打开游戏目录…」选择原版游戏根目录（含 Tgs.exe）；
   - 详细说明见 Editor\使用说明.txt。
   - 本版功能：随机地图生成（独立任务 + 覆盖当前关卡）、地形过渡（山脚 2 格地表跟随山体样式、写盘前自动过渡）、随机地图地形/河流/山体/道路修复与阵营配色修正。

2. Win11-Toolkit\ —— Win11 运行工具包 v$ToolkitVersion
   - 把 bin\ddraw.dll 与 bin\tgs-hook.dll 放到原版游戏目录（Tgs.exe 同级）；
   - tools\ 提供 start-game.cmd / start-game.ps1 与排障脚本；doc\ 为格式与实现文档（证据截图、设计稿、构建脚本不在发布包内，需要时从 GitHub 仓库获取）；
   - 更完整的用法见 Win11-Toolkit\使用说明.txt，或 GitHub 仓库 README / doc\shim\。

来源与许可：MIT，见各目录 LICENSE。游戏本体版权归原权利方所有，本包不包含、不再分发。
"@
[IO.File]::WriteAllText((Join-Path $stage '使用说明.txt'), $readme, (New-Object System.Text.UTF8Encoding $true))

# 固定文件时间戳，保证相同内容重复打包得到相同 SHA-256（便于发布校验与复查）
$fixedTime = Get-Date '2020-01-01 00:00:00'
foreach ($f in (Get-ChildItem -LiteralPath $stage -Recurse -File)) { $f.LastWriteTime = $fixedTime; $f.CreationTime = $fixedTime }
foreach ($d in (Get-ChildItem -LiteralPath $stage -Recurse -Directory)) { $d.LastWriteTime = $fixedTime; $d.CreationTime = $fixedTime }

if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -LiteralPath $stageRoot -Recurse -Force

$zipItem = Get-Item -LiteralPath $zipPath
$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sumsPath = Join-Path $OutDir ('SHA256SUMS-v' + $Version + '.txt')
Set-Content -LiteralPath $sumsPath -Encoding ASCII -Value ($hash + '  ' + $zipItem.Name)

Write-Host ''
Write-Host ('完整包：' + $zipPath)
Write-Host ('大小  ：' + $zipItem.Length + ' B')
Write-Host ('SHA256：' + $hash)
Write-Host ('校验和：' + $sumsPath)
Write-Host 'MAKE_COMBINED_RELEASE_OK'