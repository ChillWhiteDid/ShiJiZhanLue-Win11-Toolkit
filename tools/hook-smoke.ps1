#requires -Version 5.1
<#
  hook-smoke.ps1 — P2.1 逻辑层 hook 模块（tgs-hook.dll）自检（M1 + M2 + M3）

  用途：启动原版 Tgs.exe（ddraw.dll 代理 + tgs-hook.dll），运行 N 秒后检查
        tgs-hook.log / ddraw-proxy.log 是否满足验收条件：
          1. hook 模块被代理加载并写入版本横幅；
          2. 目标校验 PASS（Tgs.exe 版本指纹一致）；
          3. inline patch / vtable hook 引擎自检 PASS；
          4. GetSystemMetrics 链式 hook 已叠在 ddraw 代理之上，且真实调用被接住
             （代理强制 1024x768 -> 返回 1024/768）；            ← M2
          5. M3/M3b 补丁：代理识别目标指纹并应用 SystemPak 565 变体补丁 2/2 处（SelfFrame 选中框 + CellFrame 地图栅格）  ← M3/M4
          6. 指定秒数内游戏进程存活（hook 不改变游戏行为）。
        加 -NoHook 时做反向验收：不加载 hook 模块、游戏仍存活、代理日志记录已禁用。

  用法：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -NoHook
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\hook-smoke.ps1 -GameDir "D:\TGS" -Seconds 20 -Force

  说明：只校验游戏目录里的 Tgs.exe（哈希不变）；运行后结束自己启动的游戏进程。
        会删除游戏目录里的 tgs-hook.log 以便判定本次结果（只删该日志文件，不动游戏数据）。
#>
[CmdletBinding()]
param(
    [string]$GameDir = '',
    [int]$Seconds = 12,
    [switch]$Force,
    [switch]$NoHook
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = if ((Split-Path -Leaf $scriptDir) -ieq 'tools') { Split-Path -Parent $scriptDir } else { $scriptDir }
$game = if ($GameDir) { [IO.Path]::GetFullPath($GameDir) } else { Join-Path $root 'out\game' }
if (-not (Test-Path (Join-Path $game 'Tgs.exe'))) { throw "游戏目录无效（未找到 Tgs.exe）：$game" }
$exe = Join-Path $game 'Tgs.exe'
$ddraw = Join-Path $game 'ddraw.dll'
$hookDll = Join-Path $game 'tgs-hook.dll'
$artifactDir = Join-Path $root 'tmp'
$logDir = Join-Path $artifactDir 'logs'
if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
$hookLog = Join-Path $logDir 'tgs-hook.log'
$proxyLog = Join-Path $logDir 'ddraw-proxy.log'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$logPath = Join-Path $logDir ("hook-smoke-{0}.log" -f $stamp)
$env:TGS_ARTIFACT_DIR = $artifactDir
$fail = New-Object System.Collections.ArrayList

function Log([string]$msg) {
    $line = ('[{0}] {1}' -f (Get-Date -Format 'HH:mm:ss.fff'), $msg)
    Write-Host $line
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
}
function Assert([bool]$cond, [string]$name, [string]$detail = '') {
    if ($cond) {
        Log ('PASS ' + $name + $(if ($detail) { "  ($detail)" } else { '' }))
    } else {
        Log ('FAIL ' + $name + $(if ($detail) { "  ($detail)" } else { '' }))
        [void]$fail.Add($name)
    }
}

Log 'hook-smoke.ps1 开始'
Log ('游戏目录: ' + $game)
if (-not (Test-Path $ddraw)) { throw "缺少 ddraw.dll 代理：$ddraw（先运行 tools\start-game.ps1 或 build\build-proxy.bat）" }
if ($NoHook -and (Test-Path $hookDll)) { Log '提示：游戏目录存在 tgs-hook.dll，但 -NoHook 会用 TGS_HOOK=0 禁用它' }

$exeHash = (Get-FileHash $exe -Algorithm SHA256).Hash
Log ('Tgs.exe SHA256 = ' + $exeHash)
Assert ($exeHash -eq '79A7603788438D8AABCF3E1922F319EA00A1D86E80F077DCCFB346A3822B309F') 'Tgs.exe 哈希与原版一致（未被修改）' $exeHash
Log ('ddraw.dll SHA256 = ' + (Get-FileHash $ddraw -Algorithm SHA256).Hash)
if (Test-Path $hookDll) {
    Log ('tgs-hook.dll SHA256 = ' + (Get-FileHash $hookDll -Algorithm SHA256).Hash)
} else {
    Log 'tgs-hook.dll 不在游戏目录（M1 模块未部署）'
}

# 结束旧实例（不误杀别的 Tgs.exe：这里是测试游戏目录场景，按进程名处理并需 -Force）
$running = Get-Process -Name Tgs -ErrorAction SilentlyContinue
if ($running) {
    if (-not $Force) {
        throw ('已有 Tgs.exe 在运行（pid=' + (($running | ForEach-Object { $_.Id }) -join ',') + '）；先关闭，或加 -Force。')
    }
    $running | ForEach-Object { try { $_.Kill() } catch { } }
    Start-Sleep -Milliseconds 600
    Log '已结束旧游戏进程'
}

# 清理上次 hook 日志（只删该日志文件）
if (Test-Path $hookLog) {
    Log ('清理旧日志: ' + $hookLog)
    Remove-Item -LiteralPath $hookLog -Force
}
# 记录代理日志当前长度，只分析本次运行新增的尾部（避免旧日志误判）
$proxyLenBefore = if (Test-Path $proxyLog) { (Get-Item -LiteralPath $proxyLog).Length } else { 0 }
function Read-ProxyNewLog() {
    if (-not (Test-Path $proxyLog)) { return '' }
    $fs = [IO.File]::Open($proxyLog, 'Open', 'Read', 'ReadWrite')
    try {
        if ($proxyLenBefore -gt 0 -and $proxyLenBefore -le $fs.Length) { [void]$fs.Seek($proxyLenBefore, 'Begin') }
        $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
        return $sr.ReadToEnd()
    } finally { $fs.Close() }
}

$proc = $null
try {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.WorkingDirectory = $game
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['TGS_SCREEN'] = '1024x768'
    $psi.EnvironmentVariables['TGS_SCALE'] = '1'
    $psi.EnvironmentVariables['TGS_BORDER'] = '1'
    $psi.EnvironmentVariables['TGS_CENTER'] = '1'
    $psi.EnvironmentVariables['TGS_CLIP'] = '1'
    $psi.EnvironmentVariables['TGS_ARTIFACT_DIR'] = $artifactDir
    if ($NoHook) { $psi.EnvironmentVariables['TGS_HOOK'] = '0' }
    $proc = [System.Diagnostics.Process]::Start($psi)
    Log ('已启动 Tgs.exe pid=' + $proc.Id + '，运行 ' + $Seconds + ' 秒 ...')
    Start-Sleep -Seconds $Seconds
    $proc.Refresh()
    $alive = -not $proc.HasExited
    $detail = if ($alive) { 'alive=True' } else { 'exitcode=' + $proc.ExitCode }
    Assert $alive ('游戏进程存活 ' + $Seconds + ' 秒（M1 不改变行为）') $detail
} finally {
    if ($proc -and -not $proc.HasExited) {
        try { $proc.Kill(); Log '已结束游戏进程' } catch { }
    }
}

# 分析 hook 日志 / 代理日志
if (-not $NoHook) {
    $text = if (Test-Path $hookLog) { Get-Content -LiteralPath $hookLog -Raw -Encoding UTF8 } else { '' }
    $proxyNew = Read-ProxyNewLog
    Assert ($proxyNew -match 'hook module: loaded') '代理记录了加载 hook 模块'
    Assert ($proxyNew -match 'TgsHook_Init -> 0') '代理调用 TgsHook_Init 返回 0（初始化成功）'
    Assert ($text -match 'tgs-hook 1\.0') 'hook 模块被加载并写入版本横幅（v1.0）'
    Assert ($proxyNew -match 'ShiJiZhanLue Win11 Toolkit v1\.0') '代理版本横幅 v1.0（ddraw proxy）'
    Assert ($text -match '目标校验 PASS') '目标校验 PASS（Tgs.exe 指纹一致）'
    Assert ($text -match '自检 inline patch: .* -> PASS') 'inline patch 引擎自检 PASS'
    Assert ($text -match '自检 vtable hook: .* -> PASS') 'vtable hook 引擎自检 PASS'
    Assert ($text -match '链式=是') 'GetSystemMetrics 链式 hook 已叠在 ddraw 代理之上'
    Assert ($text -match '分辨率策略: 采用 1024x768') '逻辑层分辨率策略生效（M2）'
    Assert ($text -match '分辨率策略生效: GetSystemMetrics') '分辨率覆盖已作用于屏幕类索引'
    $gsm = [regex]::Matches($text, '示范 hook GetSystemMetrics\(idx=').Count
    Assert ($gsm -ge 1) 'GetSystemMetrics 真实调用被接住' ('拦截 ' + $gsm + ' 次')
    Assert ($text -match 'GetSystemMetrics\(idx=0\) -> 1024') '链式生效：idx=0 经代理返回 1024'
    Assert ($text -match 'GetSystemMetrics\(idx=1\) -> 768') '链式生效：idx=1 经代理返回 768'
    # 工程债 #7：M3 选中框补丁的自动化断言（此前只靠人工截图验收）
    Assert ($proxyNew -match 'M3: 目标识别') 'M3 补丁目标指纹识别完成（TimeDateStamp/SizeOfImage）'
    Assert ($proxyNew -match 'M3: SystemPak 565 变体补丁已应用 2/2') 'M3/M3b 补丁已应用（SelfFrame/CellFrame → PAKB 565 半）'
} else {
    Assert (-not (Test-Path $hookLog)) 'NoHook：未生成 tgs-hook.log'
    $proxyNew = Read-ProxyNewLog
    Assert ($proxyNew -match 'disabled by TGS_HOOK=0') 'NoHook：代理日志记录已禁用 hook 模块'
}

$result = if ($fail.Count -eq 0) { 'ALL PASS' } else { 'FAILED (' + $fail.Count + ') ' + ($fail -join '; ') }
Log ('结果: ' + $result)
Log ('日志: ' + $logPath)
if ($fail.Count -gt 0) { exit 1 }
exit 0
