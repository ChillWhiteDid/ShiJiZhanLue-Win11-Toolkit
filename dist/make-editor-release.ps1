#requires -Version 5.1
<#
  make-editor-release.ps1 — 生成「世纪战略数据编辑器」便携包
  dist\ShiJiZhanLue-Editor-vX.Y.zip + SHA256SUMS-editor.txt

  用法：
    powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-editor-release.ps1 -Version 2.0

  前置：
    - 已运行 build\build-editor.bat（editor\src\TgsEdit.App\bin\Release\net48 下产物存在）；
    - 版本号须与 editor\Directory.Build.props 的 <Version>、App.xaml.cs 的 AppVersion、
      git tag、GitHub Release 标题一致。
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$OutDir = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = $PSScriptRoot }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

$name = 'ShiJiZhanLue-Editor-v' + $Version
$zipPath = Join-Path $OutDir ($name + '.zip')
$sumsPath = Join-Path $OutDir 'SHA256SUMS-editor.txt'
$stageRoot = Join-Path $env:TEMP ('tgs-editor-release-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$stage = Join-Path $stageRoot $name

function Check-File([string]$rel) {
    $p = Join-Path $root $rel
    if (-not (Test-Path -LiteralPath $p)) { throw ('缺少发布文件：' + $rel) }
    return $p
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

$bin = Join-Path $root 'editor\src\TgsEdit.App\bin\Release\net48'
$exe = Join-Path $bin 'TgsEdit.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw ('缺少构建产物：' + $exe + '（先运行 build\build-editor.bat）') }

New-Item -ItemType Directory -Path $stage -Force | Out-Null
foreach ($f in @('TgsEdit.exe', 'TgsEdit.exe.config', 'TgsEdit.Core.dll')) {
    $src = Join-Path $bin $f
    if (-not (Test-Path -LiteralPath $src)) { throw ('缺少构建产物：' + $src) }
    Copy-Item -LiteralPath $src -Destination (Join-Path $stage $f) -Force
}
Copy-Item -LiteralPath (Check-File 'LICENSE') -Destination (Join-Path $stage 'LICENSE') -Force

# 玩家向说明
$readme = @"
《世纪战略》数据编辑器 v$Version —— 使用说明

1. 运行环境：Windows 10/11 + .NET Framework 4.8（Win11 自带）。
2. 双击「启动编辑器.cmd」，或直接运行 TgsEdit.exe。
3. 点「打开游戏目录…」，选择原版游戏根目录（含 Tgs.exe）。
4. 只改写 .mis / .Tgs / .ren；写盘前自动备份到 <游戏根>\backup\，失败不改原文件。
5. 本包不含游戏本体，游戏文件版权归原权利方所有。
6. 源码、文档与 Win11 运行工具包见 GitHub 仓库：
   https://github.com/ChillWhiteDid/ShiJiZhanLue-Win11-Toolkit
"@
Set-Content -LiteralPath (Join-Path $stage '使用说明.txt') -Encoding UTF8 -Value $readme

$launcher = "@echo off`r`nstart `"`" `"%~dp0TgsEdit.exe`" %*`r`n"
[IO.File]::WriteAllText((Join-Path $stage '启动编辑器.cmd'), $launcher, (New-Object System.Text.ASCIIEncoding))

if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -LiteralPath $stageRoot -Recurse -Force

$zipItem = Get-Item -LiteralPath $zipPath
$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath $sumsPath -Encoding ASCII -Value ($hash + '  ' + $zipItem.Name)
Write-Host ''
Write-Host ('发布包：' + $zipPath)
Write-Host ('大小  ：' + $zipItem.Length + ' B')
Write-Host ('SHA256：' + $hash)
Write-Host ('校验和：' + $sumsPath)
Write-Host 'MAKE_EDITOR_RELEASE_OK'