# ============================================================
#  observe-game.ps1 - 运行原版游戏并记录窗口/退出码/事件日志（P1/P2 观察用）
#
#  安全约束：
#   - 只用 PrintWindow 截图（本机 CopyFromScreen 会挂起，见 ShuiHu 经验）；
#     默认 -Screenshot 关闭，需要时显式开启。
#   - 默认运行满 -Seconds 秒后 Kill；-KeepAlive 则不 Kill（留给人工看）。
#   - 不改注册表、不改游戏文件；运行前后记录游戏目录文件清单，便于 diff。
#
#  用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\observe-game.ps1
#   powershell ... -Seconds 25 -Screenshot
# ============================================================
[CmdletBinding()]
param(
  [string]$GameDir = '',
  [string]$Exe = 'Tgs.exe',
  [string]$WorkDir = '',
  [int]$Seconds = 20,
  [string]$OutDir = '',
  [switch]$Screenshot,
  [switch]$AutoOk,
  [int]$ShotAt = 0,
  [switch]$KeepAlive
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $GameDir) { $GameDir = Join-Path $root 'out\game' }
if (-not $WorkDir) { $WorkDir = $GameDir }
if (-not $OutDir)  { $OutDir  = Join-Path $root 'out\p1' }
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
if (-not (Test-Path $WorkDir)) { throw "work dir not found: $WorkDir" }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$runDir = Join-Path $OutDir "run-$stamp"
if (-not (Test-Path $runDir)) { New-Item -ItemType Directory -Path $runDir -Force | Out-Null }
$logPath = Join-Path $runDir 'observe.log'
if ([IO.Path]::IsPathRooted($Exe)) { $exePath = $Exe } else { $exePath = Join-Path $GameDir $Exe }

function Log([string]$msg) {
  $line = ('[{0}] {1}' -f (Get-Date -Format 'HH:mm:ss.fff'), $msg)
  Write-Host $line
  Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
}

if (-not (Test-Path $exePath)) { throw "exe not found: $exePath" }

# ---------- Win32 helper（窗口枚举 / 文本 / PrintWindow） ----------
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Collections.Generic;

public class TgsWin {
    [DllImport("user32.dll")] public static extern bool SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    public struct RECT { public int Left, Top, Right, Bottom; }
    delegate bool EnumProc(IntPtr h, IntPtr lp);

    public static string Text(IntPtr h) {
        var sb = new StringBuilder(1024);
        GetWindowTextW(h, sb, sb.Capacity);
        return sb.ToString();
    }
    public static string Class(IntPtr h) {
        var sb = new StringBuilder(256);
        GetClassNameW(h, sb, sb.Capacity);
        return sb.ToString();
    }
    public static List<string> WindowsOf(uint pid) {
        var list = new List<string>();
        EnumWindows(delegate(IntPtr h, IntPtr lp) {
            uint wpid; GetWindowThreadProcessId(h, out wpid);
            if (wpid != pid) return true;
            RECT r; GetWindowRect(h, out r);
            list.Add(string.Format("hwnd=0x{0:X8} vis={1} enabled={2} class='{3}' rect={4},{5},{6},{7} title='{8}'",
                h.ToInt64(), IsWindowVisible(h), IsWindowEnabled(h), Class(h), r.Left, r.Top, r.Right, r.Bottom, Text(h)));
            var children = new List<string>();
            EnumChildWindows(h, delegate(IntPtr c, IntPtr lp2) {
                children.Add(string.Format("  child class='{0}' text='{1}'", Class(c), Text(c)));
                return true;
            }, IntPtr.Zero);
            list.AddRange(children);
            return true;
        }, IntPtr.Zero);
        return list;
    }
    public static IntPtr FindByClass(uint pid, string cls) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr lp) {
            uint wpid; GetWindowThreadProcessId(h, out wpid);
            if (wpid == pid && Class(h) == cls) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static IntPtr FindDialog(uint pid) {        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr lp) {
            uint wpid; GetWindowThreadProcessId(h, out wpid);
            if (wpid == pid && Class(h) == "#32770") { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static bool ClickDefaultButton(IntPtr dlg) {
        bool clicked = false;
        EnumChildWindows(dlg, delegate(IntPtr c, IntPtr lp) {
            if (Class(c) == "Button") {
                SendMessage(c, 0x00F5 /* BM_CLICK */, IntPtr.Zero, IntPtr.Zero);
                clicked = true;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return clicked;
    }
    public static bool SaveWindow(IntPtr h, string path) {        RECT r; GetWindowRect(h, out r);
        int w = r.Right - r.Left, hgt = r.Bottom - r.Top;
        if (w <= 0 || hgt <= 0) return false;
        try {
            using (var bmp = new Bitmap(w, hgt))
            using (var g = Graphics.FromImage(bmp)) {
                IntPtr hdc = g.GetHdc();
                bool ok = PrintWindow(h, hdc, 0);
                g.ReleaseHdc(hdc);
                if (ok) bmp.Save(path, ImageFormat.Png);
                return ok;
            }
        } catch { return false; }
    }
}
"@ -ReferencedAssemblies System.Drawing
[void][TgsWin]::SetThreadDpiAwarenessContext([IntPtr](-4))

# ---------- 运行前状态 ----------
$pre = @{}
Get-ChildItem -Recurse -File $WorkDir | ForEach-Object { $pre[$_.FullName] = @($_.Length, $_.LastWriteTimeUtc.Ticks) }
$pre | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $runDir 'files-before.json') -Encoding UTF8
$screenBefore = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
Log ("game dir : {0}" -f $GameDir)
Log ("work dir : {0}" -f $WorkDir)
Log ("exe      : {0}" -f $exePath)
Log ("screen   : {0}x{1}" -f $screenBefore.Width, $screenBefore.Height)

# ---------- 启动 ----------
# 用 ProcessStartInfo + UseShellExecute=false：ShellExecute 路径在本机启动 GUI 程序
# 会卡十几秒甚至无限等待（实测），直接 CreateProcess 能立刻返回。
$t0 = Get-Date
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exePath
$psi.WorkingDirectory = $WorkDir
$psi.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($psi)
Log ("started pid={0} at {1}" -f $p.Id, $t0.ToString('HH:mm:ss.fff'))

$seen = @{}
$lastWindows = @()
$clickedOk = $false
$shotDone = $false
$i = 0
$maxTicks = [int]($Seconds * 10)
while ($i -lt $maxTicks) {
    Start-Sleep -Milliseconds 100
    $i++
    try { $p.Refresh() } catch { }
    if ($p.HasExited) {
        Log ("process exited after {0:N2}s  exitcode={1} (0x{1:X8})" -f ((Get-Date)-$t0).TotalSeconds, $p.ExitCode)
        break
    }
    if ($i % 5 -eq 0) {
        $wins = @()
        if ($p.Id -gt 0) { try { $wins = @([TgsWin]::WindowsOf([uint32]$p.Id)) } catch { } }
        foreach ($w in $wins) {
            if (-not $seen.ContainsKey($w)) {
                $seen[$w] = 1
                Log ("window: " + $w)
                if ($Screenshot -and $w -match "hwnd=(0x[0-9A-F]+)") {
                    $h = [IntPtr][Convert]::ToInt64($matches[1], 16)
                    $png = Join-Path $runDir ("win-" + $matches[1] + ".png")
                    if ([TgsWin]::SaveWindow($h, $png)) { Log ("screenshot -> " + $png) }
                }
            }
        }
        $lastWindows = $wins
        if ($ShotAt -gt 0 -and -not $shotDone -and ((Get-Date) - $t0).TotalSeconds -ge $ShotAt) {
            $shotDone = $true
            $gh = [TgsWin]::FindByClass([uint32]$p.Id, 'Tgs')
            if ($gh -ne [IntPtr]::Zero) {
                $png = Join-Path $runDir ("shot-{0}s.png" -f $ShotAt)
                if ([TgsWin]::SaveWindow($gh, $png)) { Log ("shot: " + $png) } else { Log 'shot: PrintWindow failed' }
            } else { Log 'shot: game window (class Tgs) not found' }
        }
        if ($AutoOk -and -not $clickedOk) {
            $dlg = [TgsWin]::FindDialog([uint32]$p.Id)
            if ($dlg -ne [IntPtr]::Zero) {
                $ok = [TgsWin]::ClickDefaultButton($dlg)
                Log ("auto-ok: dialog=0x{0:X8} clicked={1}" -f $dlg.ToInt64(), $ok)
                $clickedOk = $true
            }
        }
        Log ("tick {0:N1}s alive pid={1} cpu={2:N2}s ws={3:N0}MB windows={4}" -f ((Get-Date)-$t0).TotalSeconds, $p.Id, $p.CPU, ($p.WorkingSet64/1MB), $wins.Count)
    }
}

# ---------- 收尾 ----------
$alive = $false
try { $p.Refresh(); $alive = -not $p.HasExited } catch { }
if ($alive) {
    if ($KeepAlive) { Log 'process left running (-KeepAlive)' }
    else { Log 'killing process'; try { $p.Kill() } catch { Log ('kill failed: ' + $_.Exception.Message) }; Start-Sleep -Milliseconds 500 }
}
$screenAfter = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
Log ("screen after : {0}x{1}" -f $screenAfter.Width, $screenAfter.Height)

# ---------- 事件日志 ----------
try {
    $evts = Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$t0} -ErrorAction Stop |
            Where-Object { $_.Id -in 1000,1001,1002,1026,1005 }
} catch { $evts = @() }
foreach ($e in $evts) {
    Log ("event: [{0}] Id={1} {2}" -f $e.TimeCreated.ToString('HH:mm:ss'), $e.Id, $e.ProviderName)
    Log ($e.Message.Substring(0, [Math]::Min(3000, $e.Message.Length)))
}
if (-not $evts -or $evts.Count -eq 0) { Log 'event: (no Application Error/1000/1001/1026 events)' }

# ---------- 运行后文件 diff ----------
$post = @{}
Get-ChildItem -Recurse -File $GameDir | ForEach-Object { $post[$_.FullName] = @($_.Length, $_.LastWriteTimeUtc.Ticks) }
$changed = @()
foreach ($k in $post.Keys) { if (-not $pre.ContainsKey($k) -or ($pre[$k][0] -ne $post[$k][0]) -or ($pre[$k][1] -ne $post[$k][1])) { $changed += $k } }
foreach ($k in $pre.Keys) { if (-not $post.ContainsKey($k)) { $changed += "DELETED: $k" } }
if ($changed.Count -gt 0) { Log 'game files changed:'; foreach ($c in $changed) { Log ("  " + $c) } } else { Log 'game files unchanged' }

Log ("evidence dir: {0}" -f $runDir)
Write-Output "OBSERVE_RESULT_DIR=$runDir"
