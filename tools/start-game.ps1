#requires -Version 5.1
<#
  世纪战略 Win11 启动脚本（中间层 app-local ddraw.dll + PowerShell，无启动器 EXE）

  用法：
    最简（双击仓库根目录的 start-game.cmd，推荐）：
      start-game.cmd
    或命令行（本机默认 ExecutionPolicy=Restricted，必须带 Bypass）：
      powershell -ExecutionPolicy Bypass -File tools\start-game.ps1 -GameDir "D:\TGS"
      powershell -ExecutionPolicy Bypass -File tools\start-game.ps1 -Restore

  参数：
    -GameDir    游戏目录（含 Tgs.exe）。缺省按 TGS_GAME_DIR 环境变量 / 本仓库 out\game。
    -Dll        代理 DLL 路径，缺省本仓库 bin\ddraw.dll。
    -Screen     强制游戏使用的逻辑分辨率，格式 WxH。**默认 1920x1080**（16:9，1:1 像素、UI 清晰）。
                其它可用值：1280x720 / 1600x900 / 2560x1440；4:3 可用 1024x768 / 1280x960。
                上限受桌面窗口尺寸限制（本机实测完整可见最大 3360x1890，详见
                doc\shim\P2.1-hook模块.md §10.4 与 doc\shim\evidence\res16x9-matrix.txt）。
    -Scale      画面放大倍数（整数，默认 1=不放大；0=自动，按桌面取最大整数倍，最多 3）。
                游戏内部仍按 -Screen 的逻辑分辨率渲染，代理把窗口放大并把鼠标坐标反向换算。
    -Border     是否给游戏窗口加标题栏/边框（默认 true；-Border:$false 恢复无边框）。
    -Center     窗口是否居中显示（默认 true）。
    -Clip       是否把系统鼠标限制在游戏窗口内（默认 true；防止鼠标移出窗口点到其它程序）。
    -DebugBlit  [诊断] 把每次 Blt/BltFast 的目标矩形/源矩形/标志写入 ddraw-proxy.log，用于排查花屏。
    -DpiAware   [实验] 让游戏进程感知 DPI（窗口按物理像素 1:1 呈现，不再经系统的 125% 合成缩放）。
                可用于排查“滚动时花屏是否由 DWM 缩放/合成造成”。
    -AutoStart  [实验性] 自动点「新游戏 → 确定」尝试直接进关卡；自动点击在部分环境可能不触发，
                建议正常玩法保持关闭、手动点菜单（脚本默认关闭）。
    -SkipIntro  [调试] 发送 ESC 跳过片头 AVI。**默认关闭=正常游玩，片头照常播放**；
                自动化（-AutoStart）会自动跳过；手动调试/截图时也可显式加此参数。
    -Seconds    启动后保持脚本运行 N 秒（0=立即返回，游戏继续运行）。
    -Screenshot 启动后保存一张全屏截图到指定 png 路径（用于自检）。
    -Restore    移除游戏目录里的 ddraw.dll（如有 .bak 备份则恢复），并移除 tgs-hook.dll。
    -NoHook     不加载游戏逻辑层 hook 模块（tgs-hook.dll）；默认加载。
    -KeepJunction  [调试] 保留安装路径联接（C:\TgsFinal）。默认行为=游戏退出后自动移除：
                 启动时按 user.dat 记录的路径建联接，脚本用隐藏守护进程等待游戏退出后删除链接；
                 只删“指向本游戏目录的 junction”，绝不删真实目录。
    -DeployOnly 只部署 ddraw.dll / tgs-hook.dll 后退出，不启动游戏、不创建联接。
    -Force      若已有 Tgs.exe 在运行，先结束它。

  说明：
    * 不修改游戏本体（Tgs.exe 哈希不变）；只在游戏目录放 ddraw.dll（app-local 覆盖）
      与 tgs-hook.dll（逻辑层 hook 模块，M1 骨架；缺失时自动跳过）。
    * 游戏要求工作目录 = 游戏目录（Save/Mission 的扫描依赖 CWD）。
    * 鼠标点击使用 DPI 感知坐标，兼容 125%/150% 缩放。
#>
[CmdletBinding()]
param(
    [string]$GameDir = '',
    [string]$Dll = '',
    [string]$Screen = '1920x1080',
    [int]$Scale = 1,
    [bool]$Border = $true,
    [bool]$Center = $true,
    [bool]$Clip = $true,
    [switch]$DebugBlit,
    [switch]$DpiAware,
    [switch]$AutoStart,
    [switch]$SkipIntro,
    [int]$Seconds = 0,
    [string]$Screenshot = '',
    [switch]$NoHook,
    [switch]$KeepJunction,
    [switch]$DeployOnly,
    [switch]$Restore,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = if ((Split-Path -Leaf $scriptDir) -ieq 'tools') { Split-Path -Parent $scriptDir } else { $scriptDir }

# 统一产物目录（.gitignore：/tmp/）：日志 / 画面 dump / DLL 备份都写这里，不污染游戏目录
$artifactDir = Join-Path $root 'tmp'
$logDir = Join-Path $artifactDir 'logs'
$bakDir = Join-Path $artifactDir 'game-backup'
foreach ($d in @($artifactDir, $logDir, $bakDir)) {
    if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }
}
$env:TGS_ARTIFACT_DIR = $artifactDir
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$logPath = Join-Path $logDir ("start-game-{0}.log" -f $stamp)
function Log([string]$msg) {
    $line = ('[{0}] {1}' -f (Get-Date -Format 'HH:mm:ss.fff'), $msg)
    Write-Host $line
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
}

# ---------- 安装路径联接（junction）：记录路径 + 清理函数 ----------
$script:junctionPath = $null
function Get-ExpectedInstallPath([string]$dir) {
    $ud = Join-Path $dir 'user.dat'
    if (-not (Test-Path $ud)) { return $null }
    try {
        $bytes = [IO.File]::ReadAllBytes($ud)
        $sb = New-Object System.Text.StringBuilder
        $strings = New-Object System.Collections.ArrayList
        foreach ($b in $bytes) {
            if ($b -ge 32 -and $b -lt 127) { [void]$sb.Append([char]$b) }
            else { if ($sb.Length -ge 8) { [void]$strings.Add($sb.ToString()) }; [void]$sb.Clear() }
        }
        if ($sb.Length -ge 8) { [void]$strings.Add($sb.ToString()) }
        foreach ($s in $strings) {
            if ($s -match '^([A-Za-z]:\\[^"\r\n]*?)\\Tgs\.exe$') { return $matches[1] }
        }
    } catch { }
    return $null
}

# 只删“指向本游戏目录的 junction”（只删链接，不动目标目录）
function Remove-OurInstallJunction {
    if (-not $script:junctionPath) { return }
    if ($KeepJunction) { Log '按 -KeepJunction 保留安装路径联接'; return }
    $jp = $script:junctionPath
    try {
        if (-not (Test-Path -LiteralPath $jp)) { return }
        $it = Get-Item -LiteralPath $jp -Force -ErrorAction Stop
        if (-not ($it.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Log ('安装路径是真实目录，跳过移除：' + $jp); return
        }
        if ($it.LinkType -ne 'Junction') {
            Log ('安装路径不是 junction（LinkType=' + $it.LinkType + '），跳过移除：' + $jp); return
        }
        $tgt = @($it.Target)[0]
        if (-not $tgt) { Log ('无法读取联接目标，跳过移除：' + $jp); return }
        $tgtFull = ([IO.Path]::GetFullPath($tgt)).TrimEnd('\')
        $gameFull = ([IO.Path]::GetFullPath($GameDir)).TrimEnd('\')
        if ($tgtFull -ine $gameFull) {
            Log ('联接目标不是本游戏目录，跳过移除：' + $jp + ' -> ' + $tgtFull); return
        }
        cmd.exe /c "rmdir "$jp"" | Out-Null
        if (Test-Path -LiteralPath $jp) { Log ('警告：移除安装路径联接失败：' + $jp) }
        else { Log ('已自动移除安装路径联接：' + $jp) }
    } catch {
        Log ('移除安装路径联接时出错（忽略）：' + $_.Exception.Message)
    }
}

# 统一错误出口：写日志 + 红字提示 + 返回非 0（批处理包装器会 pause 保留窗口）
trap {
    $msg = '错误: ' + $_.Exception.Message
    Write-Host $msg -ForegroundColor Red
    try { Add-Content -LiteralPath $logPath -Value ('[' + (Get-Date -Format 'HH:mm:ss.fff') + '] ' + $msg) -Encoding UTF8 } catch { }
    try { Remove-OurInstallJunction } catch { }
    Write-Host ('日志: ' + $logPath) -ForegroundColor Yellow
    exit 1
}

Log 'start-game.ps1 开始'
Log ('脚本目录: ' + $root)
if ($PSVersionTable) { Log ('PowerShell ' + $PSVersionTable.PSVersion.ToString()) }

# ---------- 解析游戏目录 ----------
if (-not $GameDir) {
    if ($env:TGS_GAME_DIR) { $GameDir = $env:TGS_GAME_DIR }
    else { $GameDir = Join-Path $root 'out\game' }
}
$GameDir = [IO.Path]::GetFullPath($GameDir)
if (-not (Test-Path (Join-Path $GameDir 'Tgs.exe'))) {
    throw ("游戏目录无效（未找到 Tgs.exe）：$GameDir。`n请用 -GameDir 指定《世纪战略》安装目录，例如：`n  powershell -ExecutionPolicy Bypass -File tools\start-game.ps1 -GameDir `"D:\TGS`"`n或设置环境变量 TGS_GAME_DIR。")
}
$exePath = Join-Path $GameDir 'Tgs.exe'
Log ("游戏目录 : $GameDir")

# ---------- Restore 模式 ----------
$proxyDst = Join-Path $GameDir 'ddraw.dll'
if ($Restore) {
    $bakCandidates = @(Get-ChildItem -LiteralPath $bakDir -Filter 'ddraw.dll.bak.*' -File -ErrorAction SilentlyContinue) + @(Get-ChildItem -LiteralPath $GameDir -Filter 'ddraw.dll.bak.*' -File -ErrorAction SilentlyContinue)
    $bak = $bakCandidates | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (Test-Path $proxyDst) { Remove-Item -LiteralPath $proxyDst -Force; Log '已移除 ddraw.dll' }
    if ($bak) { Copy-Item -LiteralPath $bak.FullName -Destination $proxyDst -Force; Log ("已恢复备份：" + $bak.Name) }
    $hookRestoreDst = Join-Path $GameDir 'tgs-hook.dll'
    if (Test-Path $hookRestoreDst) { Remove-Item -LiteralPath $hookRestoreDst -Force; Log '已移除 tgs-hook.dll' }
    $expR = Get-ExpectedInstallPath $GameDir
    if ($expR) {
        $expRFull = ([IO.Path]::GetFullPath($expR)).TrimEnd('\')
        if ($expRFull -ine $GameDir.TrimEnd('\')) { $script:junctionPath = $expRFull; Remove-OurInstallJunction }
    }
    Log 'RESTORE_OK'
    return
}

if (-not $Dll) { $Dll = Join-Path $root 'bin\ddraw.dll' }
if (-not (Test-Path $Dll)) { throw "代理 DLL 不存在：$Dll（先运行 build\build-proxy.bat）" }
$Dll = [IO.Path]::GetFullPath($Dll)

# ---------- 结束已有实例 ----------
$running = Get-Process -Name Tgs -ErrorAction SilentlyContinue
if ($running) {
    if ($Force) {
        $running | ForEach-Object { try { $_.Kill() } catch { } }
        Start-Sleep -Milliseconds 600
        Log ("已结束旧实例：" + (($running | ForEach-Object { $_.Id }) -join ','))
    } else {
        throw "已有 Tgs.exe 在运行（pid=" + (($running | ForEach-Object { $_.Id }) -join ',') + "）；先关闭它，或加 -Force。"
    }
}

# ---------- 安装 app-local ddraw.dll ----------
if (Test-Path $proxyDst) {
    $old = Get-FileHash $proxyDst -Algorithm SHA256
    $new = Get-FileHash $Dll -Algorithm SHA256
    if ($old.Hash -eq $new.Hash) {
        Log 'ddraw.dll 已是最新代理'
    } else {
        $bakPath = Join-Path $bakDir ('ddraw.dll.bak.' + $stamp)
        Move-Item -LiteralPath $proxyDst -Destination $bakPath -Force
        Log ("已备份旧 ddraw.dll -> " + $bakPath)
        Copy-Item -LiteralPath $Dll -Destination $proxyDst -Force
        Log ("已安装代理：" + $Dll)
    }
} else {
    Copy-Item -LiteralPath $Dll -Destination $proxyDst -Force
    Log ("已安装代理：" + $Dll)
}
Log ("ddraw.dll SHA256 = " + (Get-FileHash $proxyDst -Algorithm SHA256).Hash)

# ---------- 安装逻辑层 hook 模块 tgs-hook.dll（M1 骨架，可选） ----------
$hookDst = Join-Path $GameDir 'tgs-hook.dll'
$hookSrc = Join-Path $root 'bin\tgs-hook.dll'
if ($NoHook) {
    if (Test-Path $hookDst) { Remove-Item -LiteralPath $hookDst -Force; Log '已按 -NoHook 移除 tgs-hook.dll' }
    Log '逻辑层 hook 模块：本次不加载（-NoHook）'
} elseif (Test-Path $hookSrc) {
    $hookOldHash = if (Test-Path $hookDst) { (Get-FileHash $hookDst -Algorithm SHA256).Hash } else { '' }
    $hookNewHash = (Get-FileHash $hookSrc -Algorithm SHA256).Hash
    if ($hookOldHash -eq $hookNewHash) {
        Log 'tgs-hook.dll 已是最新'
    } else {
        Copy-Item -LiteralPath $hookSrc -Destination $hookDst -Force
        Log ("已安装逻辑层 hook 模块：" + $hookSrc)
    }
    Log ("tgs-hook.dll SHA256 = " + (Get-FileHash $hookDst -Algorithm SHA256).Hash)
} else {
    Log '未找到 bin\tgs-hook.dll（跳过逻辑层 hook 模块；先运行 build\build-hook.bat）'
}

# ---------- 仅部署模式：不启动游戏、不创建安装路径联接 ----------
if ($DeployOnly) {
    Log '仅部署完成（-DeployOnly，未启动游戏、未创建联接）'
    Log 'DEPLOY_OK'
    return
}

# 游戏本体哈希（只记录，不修改）
Log ("Tgs.exe SHA256 = " + (Get-FileHash $exePath -Algorithm SHA256).Hash)

# ---------- 安装路径修正 ----------
# 读取 user.dat（原版安装器写的安装记录）里的安装路径（本测试副本是 C:\TgsFinal），
# 若与当前目录不一致且该路径不存在，则创建目录联接（junction）并从该路径启动。
# 注意：2026-11-30 A/B 实测表明，该联接【不是】读档/战役列表正常工作的必要条件——
# 早期“列表为空”的真正根因是 CreateFileA 的 SECURITY_ATTRIBUTES 栈垃圾（已由 ddraw 代理
# IAT hook 修复）。本逻辑保留为兼容 user.dat 记录路径/减少环境差异；如需删除联接见
# doc\shim\evidence\P2-junction-ab.txt。
$launchDir = $GameDir

$expected = Get-ExpectedInstallPath $GameDir
if ($expected) {
    $expFull = ([IO.Path]::GetFullPath($expected)).TrimEnd('\')
    if ($expFull -ine $GameDir.TrimEnd('\')) {
        if (-not (Test-Path $expFull)) {
            $mk = & cmd.exe /c "mklink /J `"$expFull`" `"$GameDir`"" 2>&1
            Log ('创建安装路径联接: ' + $expFull + ' -> ' + $GameDir + ' | ' + (($mk | Out-String).Trim()))
        }
        if (Test-Path (Join-Path $expFull 'Tgs.exe')) {
            $launchDir = $expFull
            $script:junctionPath = $expFull
            Log ('按 user.dat 记录的安装路径启动: ' + $expFull)
        } else {
            Log ('警告：无法使用 user.dat 记录的安装路径 ' + $expFull + '，改从当前目录启动；存档/战役列表可能为空。建议用 -GameDir 指向原始安装目录。')
        }
    } else {
        Log '安装路径与 user.dat 记录一致'
    }
} else {
    Log 'user.dat 中未找到安装路径，直接从当前目录启动'
}
$exePath = Join-Path $launchDir 'Tgs.exe'

# ---------- Win32 辅助 ----------
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Collections.Generic;

public class TgsStart {
    [DllImport("user32.dll")] public static extern bool SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string title);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, uint e);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint f, uint e);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool f);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    public struct RECT { public int Left, Top, Right, Bottom; }
    public struct POINT { public int X, Y; }
    delegate bool EnumProc(IntPtr h, IntPtr lp);

    public static IntPtr FindTgs() {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr lp) {
            var sb = new StringBuilder(256); GetClassNameW(h, sb, 256);
            if (sb.ToString() == "Tgs" && IsWindowVisible(h)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static void Key(byte vk) { keybd_event(vk, 0, 0, 0); keybd_event(vk, 0, 2, 0); }
    public static void ClickScreen(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(200);
        mouse_event(1, 0, 0, 0, 0); System.Threading.Thread.Sleep(140);
        mouse_event(2, 0, 0, 0, 0); System.Threading.Thread.Sleep(100);
        mouse_event(4, 0, 0, 0, 0);
    }
    // 强制把游戏窗口置前（AttachThreadInput 绕过前台锁定）
    public static bool ForceForeground(IntPtr h) {
        try {
            uint fg = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
            uint cur = GetCurrentThreadId();
            AttachThreadInput(cur, fg, true);
            BringWindowToTop(h);
            SetForegroundWindow(h);
            AttachThreadInput(cur, fg, false);
            return true;
        } catch { return false; }
    }
    // 调试：输出坐标换算细节
    public static string Info(IntPtr h, int lx, int ly) {
        RECT cr; GetClientRect(h, out cr);
        int physW = cr.Right - cr.Left, physH = cr.Bottom - cr.Top;
        double scale = GetDpiForSystem() / 96.0;
        if (scale <= 0) scale = 1.25;
        int virtW = (int)Math.Round(physW / scale);
        int virtH = (int)Math.Round(physH / scale);
        int vx = (virtW - 640) / 2 + lx, vy = (virtH - 480) / 2 + ly;
        POINT origin; origin.X = 0; origin.Y = 0; ClientToScreen(h, ref origin);
        int px = origin.X + (int)Math.Round(vx * scale);
        int py = origin.Y + (int)Math.Round(vy * scale);
        return "phys=" + physW + "x" + physH + " sysdpi=" + GetDpiForSystem() + " windpi=" + GetDpiForWindow(h) + " scale=" + scale + " virt=" + virtW + "x" + virtH + " origin=" + origin.X + "," + origin.Y + " local=" + lx + "," + ly + " -> screen=" + px + "," + py;
    }
    // 直接向游戏窗口投递鼠标消息（走游戏自己的 WndProc，不依赖窗口激活/真实输入）
    public static bool ClickClientPointPost(IntPtr h, int lx, int ly) {
        RECT cr; if (!GetClientRect(h, out cr)) return false;
        int physW = cr.Right - cr.Left, physH = cr.Bottom - cr.Top;
        double scale = GetDpiForSystem() / 96.0;
        if (scale <= 0) scale = 1.25;
        int virtW = (int)Math.Round(physW / scale);
        int virtH = (int)Math.Round(physH / scale);
        int vx = (virtW - 640) / 2 + lx;
        int vy = (virtH - 480) / 2 + ly;
        int lp = ((vy & 0xFFFF) << 16) | (vx & 0xFFFF);
        PostMessage(h, 0x001C, (IntPtr)1, IntPtr.Zero);              // WM_ACTIVATEAPP
        PostMessage(h, 0x0200, IntPtr.Zero, (IntPtr)lp);             // WM_MOUSEMOVE
        System.Threading.Thread.Sleep(120);
        PostMessage(h, 0x0201, (IntPtr)1, (IntPtr)lp);               // WM_LBUTTONDOWN
        System.Threading.Thread.Sleep(150);
        PostMessage(h, 0x0202, IntPtr.Zero, (IntPtr)lp);             // WM_LBUTTONUP
        return true;
    }
    // 直接向游戏窗口投递 ESC（用于关闭对话框）
    public static bool PostEsc(IntPtr h) {
        PostMessage(h, 0x001C, (IntPtr)1, IntPtr.Zero);                 // WM_ACTIVATEAPP
        PostMessage(h, 0x0100, (IntPtr)0x1B, (IntPtr)0x00010001);       // WM_KEYDOWN VK_ESCAPE
        PostMessage(h, 0x0101, (IntPtr)0x1B, (IntPtr)0xC0010001);       // WM_KEYUP
        return true;
    }
    // 按“游戏逻辑分辨率 gw x gh”里的坐标点击；窗口被放大后按实际客户区换算
    public static bool ClickGamePoint(IntPtr h, int gx, int gy, int gw, int gh) {
        RECT cr; if (!GetClientRect(h, out cr)) return false;
        int pw = cr.Right - cr.Left, ph = cr.Bottom - cr.Top;
        if (gw <= 0 || gh <= 0 || pw <= 0 || ph <= 0) return false;
        POINT o; o.X = 0; o.Y = 0;
        if (!ClientToScreen(h, ref o)) return false;
        int px = o.X + (int)Math.Round((double)gx * pw / gw);
        int py = o.Y + (int)Math.Round((double)gy * ph / gh);
        SetCursorPos(px, py);
        System.Threading.Thread.Sleep(200);
        mouse_event(1, 0, 0, 0, 0); System.Threading.Thread.Sleep(140);
        mouse_event(2, 0, 0, 0, 0); System.Threading.Thread.Sleep(100);
        mouse_event(4, 0, 0, 0, 0);
        return true;
    }
    // 把游戏画布（640x480，居中显示在虚拟客户区内）的本地坐标换算成屏幕物理坐标并点击
    public static bool ClickClientPoint(IntPtr h, int lx, int ly) {
        RECT cr; if (!GetClientRect(h, out cr)) return false;
        int physW = cr.Right - cr.Left, physH = cr.Bottom - cr.Top;
        double scale = GetDpiForSystem() / 96.0;
        if (scale <= 0) scale = 1.25;
        int virtW = (int)Math.Round(physW / scale);
        int virtH = (int)Math.Round(physH / scale);
        int vx = (virtW - 640) / 2 + lx;
        int vy = (virtH - 480) / 2 + ly;
        POINT origin; origin.X = 0; origin.Y = 0;
        if (!ClientToScreen(h, ref origin)) return false;
        int px = origin.X + (int)Math.Round(vx * scale);
        int py = origin.Y + (int)Math.Round(vy * scale);
        SetCursorPos(px, py);
        System.Threading.Thread.Sleep(200);
        mouse_event(1, 0, 0, 0, 0); System.Threading.Thread.Sleep(140);
        mouse_event(2, 0, 0, 0, 0); System.Threading.Thread.Sleep(100);
        mouse_event(4, 0, 0, 0, 0);
        return true;
    }
    public static bool Screenshot(string path, int w, int h) {
        try {
            using (var bmp = new Bitmap(w, h))
            using (var g = Graphics.FromImage(bmp)) {
                IntPtr hdc = g.GetHdc();
                IntPtr sdc = GetDC(IntPtr.Zero);
                bool ok = BitBlt(hdc, 0, 0, w, h, sdc, 0, 0, 0x00CC0020);
                ReleaseDC(IntPtr.Zero, sdc);
                g.ReleaseHdc(hdc);
                if (ok) bmp.Save(path, ImageFormat.Png);
                return ok;
            }
        } catch { return false; }
    }
}
"@ -ReferencedAssemblies System.Drawing
[void][TgsStart]::SetThreadDpiAwarenessContext([IntPtr](-4))

# ---------- 启动游戏 ----------
$gameW = 0; $gameH = 0
if ($Screen) {
    if ($Screen -notmatch '^(\d{3,4})x(\d{3,4})$') { throw "-Screen 格式应为 WxH（例如 640x480）：$Screen" }
    $gameW = [int]$Matches[1]; $gameH = [int]$Matches[2]
    $env:TGS_SCREEN = $Screen
    $env:TGS_RES = $Screen
    if ($Scale -le 0) {
        $scr = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        $dpiScale = [TgsStart]::GetDpiForSystem() / 96.0
        if ($dpiScale -le 0) { $dpiScale = 1.0 }
        $maxS = [math]::Min([math]::Min([math]::Floor($scr.Width / ($gameW * $dpiScale)),
                                       [math]::Floor($scr.Height / ($gameH * $dpiScale))), 3)
        $Scale = [int][math]::Max(1, $maxS)
    }
    if ($Scale -lt 1 -or $Scale -gt 8) { throw "-Scale 应为 1..8（0=自动）：$Scale" }
    $env:TGS_SCALE = [string]$Scale
    $env:TGS_BORDER = if ($Border) { '1' } else { '0' }
    $env:TGS_CENTER = if ($Center) { '1' } else { '0' }
    $env:TGS_CLIP = if ($Clip) { '1' } else { '0' }
    if ($DpiAware) { $env:TGS_DPI_AWARE = '1' } else { Remove-Item Env:TGS_DPI_AWARE -ErrorAction SilentlyContinue }
    Log ("强制游戏分辨率: " + $Screen + "，画面放大: " + $Scale + " 倍（窗口 " + ($gameW * $Scale) + "x" + ($gameH * $Scale) + " 逻辑像素），边框=" + $Border + "，居中=" + $Center + "，鼠标限制=" + $Clip)
} else {
    Remove-Item Env:TGS_SCREEN -ErrorAction SilentlyContinue
    Remove-Item Env:TGS_RES -ErrorAction SilentlyContinue
    Remove-Item Env:TGS_SCALE -ErrorAction SilentlyContinue
    Remove-Item Env:TGS_BORDER -ErrorAction SilentlyContinue
    Remove-Item Env:TGS_CENTER -ErrorAction SilentlyContinue
    Remove-Item Env:TGS_CLIP -ErrorAction SilentlyContinue
    Log '未强制游戏分辨率（使用桌面虚拟分辨率）'
}
# 工程债 #8：诊断开关统一受 TGS_DEBUG=1 总开关约束（-DebugBlit 自动打开总开关）
if ($DebugBlit) {
    $env:TGS_DEBUG = '1'
    $env:TGS_DEBUG_BLIT = '1'
} else {
    Remove-Item Env:TGS_DEBUG -ErrorAction SilentlyContinue
    Remove-Item Env:TGS_DEBUG_BLIT -ErrorAction SilentlyContinue
}
# 逻辑层 hook 模块开关（tgs-hook.dll）：-NoHook 时用环境变量禁用（双保险：也已移除 DLL）
if ($NoHook) {
    $env:TGS_HOOK = '0'
    Log '逻辑层 hook 模块：已通过 TGS_HOOK=0 禁用'
} else {
    Remove-Item Env:TGS_HOOK -ErrorAction SilentlyContinue
}
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exePath
$psi.WorkingDirectory = $launchDir
$psi.UseShellExecute = $false
$proc = [System.Diagnostics.Process]::Start($psi)
Log ("已启动 Tgs.exe pid=" + $proc.Id)

# 等待窗口出现
$hwnd = [IntPtr]::Zero
for ($i = 0; $i -lt 100; $i++) {
    Start-Sleep -Milliseconds 200
    try { $proc.Refresh(); if ($proc.HasExited) { Log ("进程提前退出 exitcode=" + $proc.ExitCode); break } } catch { }
    $hwnd = [TgsStart]::FindTgs()
    if ($hwnd -ne [IntPtr]::Zero) { break }
}
if ($hwnd -eq [IntPtr]::Zero) { throw '未找到游戏窗口（class=Tgs）' }
Log ("游戏窗口 hwnd=0x" + $hwnd.ToString('X8'))
[void][TgsStart]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 500

# ---------- 注册“游戏退出后自动移除安装路径联接”守护 ----------
if ($script:junctionPath -and -not $KeepJunction) {
    try {
        $cleanupScript = Join-Path $scriptDir 'remove-install-junction.ps1'
        if (Test-Path $cleanupScript) {
            $cleanLog = Join-Path $logDir ('junction-cleanup-{0}.log' -f $stamp)
            $argStr = '-NoProfile -ExecutionPolicy Bypass -File "' + $cleanupScript + '" -Path "' + $script:junctionPath + '" -GameDir "' + $GameDir + '" -WaitPid ' + $proc.Id + ' -LogFile "' + $cleanLog + '"'
            Start-Process -FilePath 'powershell.exe' -ArgumentList $argStr -WindowStyle Hidden | Out-Null
            Log ('已注册“游戏退出后移除联接”守护：' + $script:junctionPath + '（pid=' + $proc.Id + '）')
        } else {
            Log '未找到 tools\remove-install-junction.ps1，跳过自动移除联接'
        }
    } catch {
        Log ('注册自动移除联接守护失败（忽略）：' + $_.Exception.Message)
    }
}

# ---------- 跳过片头 AVI（默认关闭：正常游玩让片头播完） ----------
# 片头 tgs.avi 约 90s；ESC 可在播放中跳过（实测 ~6-9s 后发送有效）。
# 只有显式 -SkipIntro 或自动化 -AutoStart 时才发送 ESC。
if ($SkipIntro -or $AutoStart) {
    Start-Sleep -Seconds 6
    [TgsStart]::Key(0x1B)
    Start-Sleep -Milliseconds 500
    [TgsStart]::Key(0x1B)
    if ($SkipIntro) { Log '已发送 ESC 跳过片头（-SkipIntro）' } else { Log '已发送 ESC 跳过片头（-AutoStart 自动）' }
    Start-Sleep -Seconds 4
} else {
    Log '片头正常播放（未发送 ESC；需要跳过请加 -SkipIntro）'
}

# ---------- 自动进入关卡 ----------
if ($AutoStart) {
    # 640x480 画布内的本地坐标（由游戏 UI 实测得到）
    # 默认值即可开局（阵营 0、普通级）：新游戏 → 确定；确定点两次防止首次被转场吞掉。
    # 关卡加载需要数秒，脚本后续等待 10s 再截图/继续。
    Log ("游戏分辨率: " + $gameW + "x" + $gameH + "，放大 " + $Scale + " 倍")
    $cardX = [int](($gameW - 640) / 2)
    $cardY = [int](($gameH - 480) / 2)
    [void][TgsStart]::ForceForeground($hwnd)
    Start-Sleep -Milliseconds 300
    [void][TgsStart]::ClickGamePoint($hwnd, $cardX + 109, $cardY + 173, $gameW, $gameH)   # 新游戏
    Start-Sleep -Seconds 5
    [void][TgsStart]::ForceForeground($hwnd)
    Start-Sleep -Milliseconds 300
    [void][TgsStart]::ClickGamePoint($hwnd, $cardX + 377, $cardY + 408, $gameW, $gameH)   # 确定
    Start-Sleep -Seconds 12
    Log '已自动执行：新游戏 → 确定（默认阵营/普通级）'
}

if ($Screenshot) {
    Start-Sleep -Seconds 2
    $shot = [IO.Path]::GetFullPath($Screenshot)
    $shotDir = Split-Path -Parent $shot
    if ($shotDir -and -not (Test-Path $shotDir)) { New-Item -ItemType Directory -Path $shotDir -Force | Out-Null }
    $scr = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    if ([TgsStart]::Screenshot($shot, $scr.Width, $scr.Height)) { Log ("截图已保存：" + $shot) } else { Log '截图失败' }
}

if ($Seconds -gt 0) {
    Log ("保持运行 " + $Seconds + " 秒 ...")
    Start-Sleep -Seconds $Seconds
    try { $proc.Refresh(); if (-not $proc.HasExited) { $proc.Kill(); Log '已结束游戏进程' } } catch { }
    Remove-OurInstallJunction
} else {
    Log '游戏已启动（脚本退出，游戏保持运行；游戏退出后将自动移除安装路径联接）'
}
Log 'START_GAME_OK'
