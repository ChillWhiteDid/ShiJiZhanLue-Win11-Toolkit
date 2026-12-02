#Requires -Version 5.1
<#
  editor-regress.ps1 — 世纪战略数据编辑器回归（构建 → 单测 → app-smoke）

  用法：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\editor-regress.ps1
    ... -SkipBuild / -SkipTests / -SkipSmoke
    ... -GameDir "C:\path\to\game"      # 默认 out\game
    ... -SmokeOut out\tmp\app-smoke

  与水浒编辑器 tools\editor-regress.ps1 同构；任一阶段失败即退出码 1。
#>
[CmdletBinding()]
param(
  [switch]$SkipBuild,
  [switch]$SkipTests,
  [switch]$SkipSmoke,
  [string]$GameDir,
  [string]$SmokeOut
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $repo 'editor\TgsEdit.sln'))) {
  throw "找不到 editor\TgsEdit.sln（repo=$repo）"
}
if (-not $GameDir) { $GameDir = Join-Path $repo 'out\game' }
if (-not $SmokeOut) { $SmokeOut = Join-Path $repo 'out\tmp\app-smoke' }

$exeApp = Join-Path $repo 'editor\src\TgsEdit.App\bin\Release\net48\TgsEdit.exe'
$exeTests = Join-Path $repo 'editor\tests\TgsEdit.Tests\bin\Release\net48\TgsEdit.Tests.exe'
$failures = New-Object System.Collections.Generic.List[string]

function Step($name) { Write-Host ""; Write-Host "=== $name ===" -ForegroundColor Cyan }

# WPF 程序是 GUI 子系统，PowerShell 的 & 不会等待；必须用 Process + WaitForExit。
function Invoke-GuiApp([string]$file, [string]$arguments, [int]$timeoutMs = 180000) {
  $psi = New-Object System.Diagnostics.ProcessStartInfo
  $psi.FileName = $file
  $psi.Arguments = $arguments
  $psi.UseShellExecute = $false
  $psi.WorkingDirectory = $repo
  $proc = [System.Diagnostics.Process]::Start($psi)
  if (-not $proc.WaitForExit($timeoutMs)) {
    try { $proc.Kill() } catch { }
    Write-Host "  [超时] $file 超过 $timeoutMs ms 未退出，已强制结束。" -ForegroundColor Red
    return 124
  }
  return $proc.ExitCode
}

# ---------------------------------------------------------------- 1) 构建
if (-not $SkipBuild) {
  Step '1/3 构建（build\build-editor.bat）'
  $bat = Join-Path $repo 'build\build-editor.bat'
  & cmd.exe /c "`"$bat`""
  if ($LASTEXITCODE -ne 0) {
    $failures.Add("构建失败（exit $LASTEXITCODE）")
    Write-Host "构建失败，后续步骤跳过。" -ForegroundColor Red
  }
} else {
  Write-Host "[1/3] 跳过构建（-SkipBuild）" -ForegroundColor DarkGray
}

# ---------------------------------------------------------------- 2) 单测
if (-not $SkipTests -and $failures.Count -eq 0) {
  Step '2/3 数据层单测（TgsEdit.Tests.exe）'
  if (-not (Test-Path $exeTests)) {
    $failures.Add("找不到单测程序：$exeTests")
  } else {
    & $exeTests
    if ($LASTEXITCODE -ne 0) { $failures.Add("单测失败（exit $LASTEXITCODE）") }
  }
} elseif (-not $SkipTests) {
  Write-Host "[2/3] 因前一步失败跳过单测" -ForegroundColor DarkGray
} else {
  Write-Host "[2/3] 跳过单测（-SkipTests）" -ForegroundColor DarkGray
}

# ---------------------------------------------------------------- 3) app-smoke
if (-not $SkipSmoke -and $failures.Count -eq 0) {
  Step '3/3 界面自检（TgsEdit.exe --smoke，1440×900 逐页离屏渲染）'
  if (-not (Test-Path $exeApp)) {
    $failures.Add("找不到 App：$exeApp")
  } else {
    if (-not (Test-Path $GameDir)) {
      Write-Host "提示：游戏目录不存在（$GameDir），自检仍会跑但页面数据为空。" -ForegroundColor Yellow
    }
    New-Item -ItemType Directory -Force -Path $SmokeOut | Out-Null
    $code = Invoke-GuiApp $exeApp ('--smoke --game "' + $GameDir + '" --out "' + $SmokeOut + '"') 240000
    if ($code -ne 0) { $failures.Add("app-smoke 失败（exit $code）") }
    $log = Join-Path $SmokeOut 'smoke.log'
    if (Test-Path $log) {
      Get-Content -LiteralPath $log -Encoding UTF8 | ForEach-Object { Write-Host "  $_" }
    }
    $pngCount = (Get-ChildItem -LiteralPath $SmokeOut -Filter 'smoke-*.png' -ErrorAction SilentlyContinue | Measure-Object).Count
    if ($pngCount -lt 12) { $failures.Add("逐页截图不足 12 张（实际 $pngCount）") }
  }
} elseif (-not $SkipSmoke) {
  Write-Host "[3/3] 因前一步失败跳过 app-smoke" -ForegroundColor DarkGray
} else {
  Write-Host "[3/3] 跳过 app-smoke（-SkipSmoke）" -ForegroundColor DarkGray
}

# ---------------------------------------------------------------- 汇总
Write-Host ""
if ($failures.Count -eq 0) {
  Write-Host "EDITOR-REGRESS: PASS" -ForegroundColor Green
  exit 0
} else {
  Write-Host "EDITOR-REGRESS: FAIL" -ForegroundColor Red
  foreach ($f in $failures) { Write-Host "  - $f" -ForegroundColor Red }
  exit 1
}