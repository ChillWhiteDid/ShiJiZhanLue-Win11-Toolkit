# remove-install-junction.ps1 — 游戏结束后自动移除「安装路径联接」（junction）
#
# 用途：start-game.ps1 在启动游戏后，用隐藏进程调用本脚本；本脚本等待游戏进程退出，
#       然后仅当目标路径确实是【指向本游戏目录的 junction】时才删除它（只删链接，不删目标）。
#
# 参数：
#   -Path     联接路径（如 C:\TgsFinal）
#   -GameDir  本游戏目录（如 <仓库>\out\game），用于校验链接目标，防止误删别人的目录
#   -WaitPid  等待该 PID 退出（0 = 不等待，立即处理）
#   -LogFile  可选，追加写日志
#
param(
    [Parameter(Mandatory=$true)][string]$Path,
    [Parameter(Mandatory=$true)][string]$GameDir,
    [int]$WaitPid = 0,
    [string]$LogFile = ''
)
$ErrorActionPreference = 'Stop'

function JLog([string]$msg) {
    $line = ('[{0}] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg)
    if ($LogFile) { try { Add-Content -LiteralPath $LogFile -Value $line -Encoding UTF8 } catch { } }
}

try {
    if ($WaitPid -gt 0) {
        JLog ("等待游戏进程退出：pid=$WaitPid")
        $deadline = (Get-Date).AddHours(24)
        while ((Get-Date) -lt $deadline) {
            $p = Get-Process -Id $WaitPid -ErrorAction SilentlyContinue
            if (-not $p) { break }
            Start-Sleep -Milliseconds 800
        }
        JLog '游戏进程已退出'
    }

    if (-not (Test-Path -LiteralPath $Path)) { JLog ("联接不存在，无需处理：$Path"); exit 0 }

    $it = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if (-not ($it.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        JLog ("不是重解析点（可能是真实目录），跳过：$Path"); exit 0
    }
    if ($it.LinkType -ne 'Junction') {
        JLog ("不是 junction（LinkType=$($it.LinkType)），跳过：$Path"); exit 0
    }
    $target = @($it.Target)[0]
    $tgtFull = ([IO.Path]::GetFullPath($target)).TrimEnd('\')
    $gameFull = ([IO.Path]::GetFullPath($GameDir)).TrimEnd('\')
    if ($tgtFull -ine $gameFull) {
        JLog ("联接目标不是本游戏目录，跳过：$Path -> $tgtFull（期望 $gameFull）"); exit 0
    }

    cmd.exe /c "rmdir `"$Path`"" | Out-Null
    if (Test-Path -LiteralPath $Path) { JLog ("移除失败（仍存在）：$Path"); exit 1 }
    JLog ("已移除安装路径联接：$Path -> $gameFull")
    exit 0
} catch {
    JLog ('处理失败（忽略）：' + $_.Exception.Message)
    exit 1
}