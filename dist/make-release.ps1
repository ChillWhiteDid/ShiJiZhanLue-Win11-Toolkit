#requires -Version 5.1
<#
  make-release.ps1 — 生成 v1.0 便携包（dist\ShiJiZhanLue-Win11-Toolkit-vX.Y.zip）与 SHA256SUMS.txt

  用法：
    powershell -NoProfile -ExecutionPolicy Bypass -File dist\make-release.ps1 -Version 1.0

  前置：
    - 已用 build\build-proxy.bat / build\build-hook.bat 构建出 bin\ddraw.dll、bin\tgs-hook.dll；
    - 版本号须与源码内 TGS_PROXY_VERSION / TGS_HOOK_VERSION、git tag、GitHub Release 标题一致。

  包内容（不含游戏本体；不放仓库 README，项目说明见 GitHub 页面）：
    bin\ddraw.dll、bin\tgs-hook.dll、tools\（仅 start-game 与排障脚本）、doc\（不含 evidence / design）、LICENSE、
    使用说明.txt、out\game\（空目录，仅占位文件）
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$OutDir = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot          # 仓库根（dist 的上一级）
if (-not $OutDir) { $OutDir = $PSScriptRoot }     # 缺省输出到 dist\

$name = 'ShiJiZhanLue-Win11-Toolkit-v' + $Version
$zipPath = Join-Path $OutDir ($name + '.zip')
$sumsPath = Join-Path $OutDir 'SHA256SUMS.txt'
$stageRoot = Join-Path $env:TEMP ('tgs-release-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$stage = Join-Path $stageRoot $name

function Check-File([string]$rel) {
    $p = Join-Path $root $rel
    if (-not (Test-Path -LiteralPath $p)) { throw ("缺少发布文件：" + $rel) }
    return $p
}

# 版本一致性检查：源码版本号 == -Version
$hookH = Get-Content -LiteralPath (Join-Path $root 'shim\hook\tgs-hook.h') -Raw -Encoding UTF8
$proxyC = Get-Content -LiteralPath (Join-Path $root 'shim\proxy\ddraw-proxy.c') -Raw -Encoding UTF8
$vHook = ([regex]::Match($hookH, 'TGS_HOOK_VERSION\s+"([^"]+)"')).Groups[1].Value
$vProxy = ([regex]::Match($proxyC, 'TGS_PROXY_VERSION\s+"([^"]+)"')).Groups[1].Value
if ($vHook -ne $Version -or $vProxy -ne $Version) {
    throw ("版本号不一致：-Version=" + $Version + " / TGS_HOOK_VERSION=" + $vHook + " / TGS_PROXY_VERSION=" + $vProxy)
}
Write-Host ("版本检查通过：TGS_HOOK_VERSION = TGS_PROXY_VERSION = " + $Version)

# 收集文件
$ddraw = Check-File 'bin\ddraw.dll'
$hook = Check-File 'bin\tgs-hook.dll'
New-Item -ItemType Directory -Path (Join-Path $stage 'bin') -Force | Out-Null
Copy-Item -LiteralPath $ddraw -Destination (Join-Path $stage 'bin\ddraw.dll') -Force
Copy-Item -LiteralPath $hook -Destination (Join-Path $stage 'bin\tgs-hook.dll') -Force

# tools\ 只打包玩家/排障用脚本；开发、自检、解析研究类脚本不进发布包（Editor 有自己的启动器，不需要 start-editor.bat）
$toolsExclude = @(
    'start-editor.bat',      # 旧入口：依赖仓库 editor\ 源码路径；完整包用 Editor\启动编辑器.cmd
    'editor-regress.ps1',    # 编辑器回归（需 dotnet SDK + 仓库源码）
    'gen-icons.ps1',         # 编辑器图标生成（需设计源）
    'hook-smoke.ps1',        # 逻辑层自检（开发验收用）
    'make-windowed-test.ps1',# P1 窗口模式补丁实验
    'mfm-tool.ps1',          # data1.mfm 容器研究工具
    'mis-parse.ps1',         # .mis 格式解析/校验（研究）
    'pa1-parse.ps1',         # .pa1 格式解析/导出（研究）
    'ren-parse.ps1',         # .TgsUnit.ren 解析（研究）
    'tgs-parse.ps1',         # .Tgs 存档解析/校验（研究）
    'observe-game.ps1',      # 运行观察/调试
    'res-probe.ps1',         # 分辨率探测实验
    'README.md'              # 开发向工具说明（发布包用根目录「使用说明.txt」）
)
$toolsSrc = Join-Path $root 'tools'
if (Test-Path -LiteralPath $toolsSrc) {
    $toolsDst = Join-Path $stage 'tools'
    New-Item -ItemType Directory -Path $toolsDst -Force | Out-Null
    foreach ($f in (Get-ChildItem -LiteralPath $toolsSrc -File)) {
        if ($toolsExclude -contains $f.Name) { continue }
        Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $toolsDst $f.Name) -Force
    }
}
# build\ 全是源码构建脚本（需要仓库源码 + MinGW gcc），不进发布包
# doc\ 只带格式规格与实现文档：证据截图（*evidence\*）与编辑器 UI 设计稿（design\）不进发布包
$docSrc = Join-Path $root 'doc'
if (Test-Path -LiteralPath $docSrc) {
    $docDst = Join-Path $stage 'doc'
    foreach ($f in (Get-ChildItem -LiteralPath $docSrc -Recurse -File)) {
        $rel = $f.FullName.Substring($docSrc.Length).TrimStart('\')
        $parts = $rel -split '\\'
        if ($parts -contains 'evidence' -or $parts -contains 'design') { continue }
        $target = Join-Path $docDst $rel
        $targetDir = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $targetDir)) { New-Item -ItemType Directory -Path $targetDir -Force | Out-Null }
        Copy-Item -LiteralPath $f.FullName -Destination $target -Force
    }
}
# 不打包：out\logs、out\tmp、out\p1、out\p2、out\mfm、游戏本体（out\game 只留空目录占位）
$gameDir = Join-Path $stage 'out\game'
New-Item -ItemType Directory -Path $gameDir -Force | Out-Null
Set-Content -LiteralPath (Join-Path $gameDir 'PUT-GAME-FILES-HERE.txt') -Encoding ASCII -Value @(
    '把《世纪战略》原版游戏文件放到本目录（与 Tgs.exe 同级）：',
    'Tgs.exe、data1.mfm、TgsUnit.ren、Mission\、Standard\、Save\、Sound\、*.avi 等。',
    '然后回到包根目录，双击 tools\start-game.cmd 启动。',
    '游戏本体版权归原权利方所有，本发布包不包含这些文件。'
)
Copy-Item -LiteralPath (Check-File 'LICENSE') -Destination (Join-Path $stage 'LICENSE') -Force

$readme = @"
《世纪战略》Win11 工具包 v$Version —— 便携包使用说明

1. 把原版游戏文件放进 out\game\（与 Tgs.exe 同级；本包不含游戏本体）。
2. 双击 tools\start-game.cmd 启动（默认 1920x1080；首次会把 bin\ddraw.dll 部署到游戏目录并备份旧文件）。
3. 其它用法：
   tools\start-game.cmd -Screen 2560x1440     指定逻辑分辨率
   tools\start-game.cmd -DeployOnly           只部署、不启动
   tools\start-game.cmd -Restore              还原游戏目录（移除中间层 DLL）
4. 需要自己重新编译中间层时：从 GitHub 仓库获取源码与 build\ 脚本，安装 MinGW-w64 i686 gcc（设 TGS_GCC 或加入 PATH），运行 build\build-proxy.bat / build\build-hook.bat。
5. 文档：doc\shim\（中间层实现与验收）、doc\reverse\（逆向分析报告）；项目说明与源码见 GitHub 仓库页面。
6. 游戏本体版权归原权利方所有，本包不包含、不再分发。
"@
Set-Content -LiteralPath (Join-Path $stage '使用说明.txt') -Encoding UTF8 -Value $readme

# 打包
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -LiteralPath $stageRoot -Recurse -Force

$zipItem = Get-Item -LiteralPath $zipPath
$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sumLine = $hash + '  ' + $zipItem.Name
Set-Content -LiteralPath $sumsPath -Encoding ASCII -Value $sumLine

Write-Host ''
Write-Host ("发布包：" + $zipPath)
Write-Host ("大小  ：" + $zipItem.Length + " B")
Write-Host ("SHA256：" + $hash)
Write-Host ("校验和：" + $sumsPath)
Write-Host 'MAKE_RELEASE_OK'