#requires -Version 5.1
<#
  res-probe.ps1 — 分辨率探测/上限研究（16:9 等）

  用途：用 TGS_RES 强制游戏分辨率，自动跳片头 → 新游戏 → 确定 进入关卡，
        然后按实际客户区坐标持续按方向键滚动地图 5 秒（强制逐帧重绘），
        统计「渲染帧率 / CPU / 工作集 / 截图黑像素比例」，输出一行 JSON。

  为什么要按实际客户区映射点击：当请求分辨率超过 Windows 允许的窗口尺寸时，
        系统会把窗口裁小（本机客户区高度上限 1911），若仍按请求分辨率换算点击
        坐标就会点偏、误判为「黑屏」。本脚本用 GetClientRect 实际尺寸换算。

  用法：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\res-probe.ps1 -W 1920 -H 1080
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\res-probe.ps1 -W 3360 -H 1890 -SampleSec 8
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\res-probe.ps1 -W 3840 -H 2160 -OutDir out\p1\m2m3\res16x9

  输出字段：
    Client/WinRect 实际客户区/窗口尺寸；Alive 进程存活；FPS 每帧 Unlock 次数/秒；
    CPU 进程 CPU 占比；WS_MB/Priv_MB 工作集/私有内存；Shot 截图是否成功；
    BlackPct/BluePct 截图里黑色/蓝色像素占比；ErrLines 日志中 fail 行数。

  结论与完整矩阵见 doc\shim\evidence\res16x9-matrix.txt。
#>
param(
  [int]$W = 1920,
  [int]$H = 1080,
  [string]$OutDir = '',
  [int]$SampleSec = 5
)
$ErrorActionPreference = 'Stop'
trap { try { Get-Process -Name Tgs -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() } } catch {}; exit 9 }
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System; using System.Text; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public class R16 {
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lp);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool f);
  [DllImport("user32.dll")] public static extern bool SetThreadDpiAwarenessContext(IntPtr ctx);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,uint d,uint e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk,byte scan,uint f,uint e);
  [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
  [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
  [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
  [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,uint rop);
  [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
  [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
  public struct RECT { public int Left,Top,Right,Bottom; }
  public struct POINT { public int X,Y; }
  delegate bool EnumProc(IntPtr h, IntPtr lp);
  public static IntPtr Find(){ IntPtr f=IntPtr.Zero; EnumWindows(delegate(IntPtr h, IntPtr lp){ var sb=new StringBuilder(256); GetClassNameW(h,sb,256); if(sb.ToString()=="Tgs" && IsWindowVisible(h)){ f=h; return false;} return true;}, IntPtr.Zero); return f; }
  public static void Focus(IntPtr h){ SetWindowPos(h,(IntPtr)(-1),0,0,0,0,0x0043); keybd_event(0x12,0,0,0); System.Threading.Thread.Sleep(60); uint fg=GetWindowThreadProcessId(GetForegroundWindow(),IntPtr.Zero); uint cur=GetCurrentThreadId(); AttachThreadInput(cur,fg,true); SetForegroundWindow(h); AttachThreadInput(cur,fg,false); keybd_event(0x12,0,2,0); }
  public static void Esc(){ keybd_event(0x1B,0,0,0); keybd_event(0x1B,0,2,0); }
  public static void Key(byte vk){ keybd_event(vk,0,0,0); System.Threading.Thread.Sleep(25); keybd_event(vk,0,2,0); }
  public static string ClickGame(IntPtr h,int gx,int gy,int gw,int gh){ RECT cr; GetClientRect(h,out cr); POINT o; o.X=0;o.Y=0; ClientToScreen(h,ref o); int px=o.X+(int)Math.Round((double)gx*cr.Right/gw), py=o.Y+(int)Math.Round((double)gy*cr.Bottom/gh); SetCursorPos(px,py); System.Threading.Thread.Sleep(200); mouse_event(1,0,0,0,0); System.Threading.Thread.Sleep(120); mouse_event(2,0,0,0,0); System.Threading.Thread.Sleep(100); mouse_event(4,0,0,0,0); return px+","+py; }
  public static string MoveGame(IntPtr h,int gx,int gy,int gw,int gh){ RECT cr; GetClientRect(h,out cr); POINT o; o.X=0;o.Y=0; ClientToScreen(h,ref o); int px=o.X+(int)Math.Round((double)gx*cr.Right/gw), py=o.Y+(int)Math.Round((double)gy*cr.Bottom/gh); SetCursorPos(px,py); return px+","+py; }
  public static bool Shot(IntPtr h,string path){ RECT cr; GetClientRect(h,out cr); int w=cr.Right,hh=cr.Bottom; IntPtr sdc=GetDC(h),mdc=CreateCompatibleDC(sdc),bmp=CreateCompatibleBitmap(sdc,w,hh); IntPtr old=SelectObject(mdc,bmp); bool ok=BitBlt(mdc,0,0,w,hh,sdc,0,0,0x00CC0020); SelectObject(mdc,old); if(ok){ using(var b=Image.FromHbitmap(bmp)){ b.Save(path,ImageFormat.Png);} } DeleteObject(bmp); DeleteDC(mdc); ReleaseDC(h,sdc); return ok; }
  public static string Client(IntPtr h){ RECT cr; GetClientRect(h,out cr); return cr.Right+"x"+cr.Bottom; }
  public static string WinRect(IntPtr h){ RECT r; GetWindowRect(h,out r); return (r.Right-r.Left)+"x"+(r.Bottom-r.Top); }
}
"@ -ReferencedAssemblies System.Drawing
[void][R16]::SetThreadDpiAwarenessContext([IntPtr](-4))

$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactDir = Join-Path $repoRoot 'tmp'
$logDir = Join-Path $artifactDir 'logs'
foreach ($d in @($artifactDir, $logDir)) {
    if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }
}
if (-not $OutDir) { $OutDir = Join-Path $artifactDir 'res16x9' }
$game = if ($env:TGS_GAME_DIR) { $env:TGS_GAME_DIR } else { Join-Path $repoRoot 'out\game' }
if (-not (Test-Path (Join-Path $game 'Tgs.exe'))) { $game = 'C:\TgsFinal' }  # 后备：游戏 user.dat 记录的安装路径
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$tag = "${W}x${H}"
Get-Process -Name Tgs -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 500
$proxyLog = Join-Path $logDir 'ddraw-proxy.log'

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = Join-Path $game 'Tgs.exe'
$psi.WorkingDirectory = $game
$psi.UseShellExecute = $false
$psi.EnvironmentVariables['TGS_RES'] = $tag
$psi.EnvironmentVariables['TGS_SCALE'] = '1'
$psi.EnvironmentVariables['TGS_BORDER'] = '1'
$psi.EnvironmentVariables['TGS_CENTER'] = '1'
$psi.EnvironmentVariables['TGS_CLIP'] = '1'
$psi.EnvironmentVariables['TGS_ARTIFACT_DIR'] = $artifactDir
$proc = [System.Diagnostics.Process]::Start($psi)
$hwnd = [IntPtr]::Zero
for ($i=0; $i -lt 100; $i++) { Start-Sleep -Milliseconds 200; $hwnd=[R16]::Find(); if($hwnd -ne [IntPtr]::Zero){break} }
if ($hwnd -eq [IntPtr]::Zero) { throw "no window ($tag)" }
$client = [R16]::Client($hwnd)
$cw2 = [int]($client.Split("x")[0]); $ch2 = [int]($client.Split("x")[1])
$winRect = [R16]::WinRect($hwnd)
[R16]::Focus($hwnd); Start-Sleep -Milliseconds 300
Start-Sleep -Seconds 6
[R16]::Esc(); Start-Sleep -Milliseconds 700; [R16]::Esc(); Start-Sleep -Seconds 4
$cardX = [int](($W - 640) / 2); $cardY = [int](($H - 480) / 2)
[void][R16]::ClickGame($hwnd, $cardX + 109, $cardY + 173, $cw2, $ch2)
Start-Sleep -Seconds 5
[void][R16]::ClickGame($hwnd, $cardX + 377, $cardY + 408, $cw2, $ch2)
Start-Sleep -Seconds 14
[void][R16]::ClickGame($hwnd, [int]($W/2), [int]($H/2), $cw2, $ch2)
Start-Sleep -Seconds 2
[void][R16]::MoveGame($hwnd, $W - 30, $H - 30, $cw2, $ch2)

# ---- 采样：帧数（proxy Unlock 次数）、CPU、内存 ----
$proc.Refresh()
$cpu0 = $proc.TotalProcessorTime.TotalMilliseconds
$log0 = 0
if (Test-Path $proxyLog) { $log0 = (Get-Item $proxyLog).Length }
# 采样窗口内持续滚动地图（方向键），强制每帧重绘，用 [present] 行数算帧率
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$keyCount = 0
while ($sw.ElapsedMilliseconds -lt ($SampleSec * 1000)) {
    [R16]::Key(0x27)          # VK_RIGHT
    Start-Sleep -Milliseconds 120
    $keyCount++
}
$sw.Stop()
$elapsedSec = $sw.Elapsed.TotalSeconds
$proc.Refresh()
$cpu1 = $proc.TotalProcessorTime.TotalMilliseconds
$wsMB = [math]::Round($proc.WorkingSet64 / 1MB, 1)
$privMB = [math]::Round($proc.PrivateMemorySize64 / 1MB, 1)
$unlocks = 0
$newText = ''
if (Test-Path $proxyLog) {
    $fs = [IO.File]::Open($proxyLog,'Open','Read','ReadWrite')
    try {
        if ($log0 -le $fs.Length) { [void]$fs.Seek($log0,'Begin') }
        $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
        $newText = $sr.ReadToEnd()
    } finally { $fs.Close() }
    $unlocks = [regex]::Matches($newText, 'Surface::Unlock\(').Count
    $presentN = [regex]::Matches($newText, '\[present\]').Count
    $frameNums = [regex]::Matches($newText, '\[present\] frame=(\d+)') | ForEach-Object { [int]$_.Groups[1].Value }
    $maxFrame = if ($frameNums) { ($frameNums | Measure-Object -Maximum).Maximum } else { 0 }
}
$cpuPct = [math]::Round((($cpu1 - $cpu0) / ($elapsedSec * 1000)) / [Environment]::ProcessorCount * 100, 1)

# ---- 截图 + 画面检查 ----
$shot = Join-Path $OutDir ("res16x9-{0}.png" -f $tag)
$ok = $false
if (-not $proc.HasExited) { $ok = [R16]::Shot($hwnd, $shot) }
$stats = $null
if ($ok -and (Test-Path $shot)) {
    $bmp = [System.Drawing.Bitmap]::FromFile($shot)
    $black = 0; $total = 0; $blueish = 0
    $stepX = [math]::Max(1, [int]($bmp.Width / 120)); $stepY = [math]::Max(1, [int]($bmp.Height / 80))
    for ($y=0; $y -lt $bmp.Height; $y += $stepY) {
        for ($x=0; $x -lt $bmp.Width; $x += $stepX) {
            $c = $bmp.GetPixel($x,$y); $total++
            if ($c.R -lt 12 -and $c.G -lt 12 -and $c.B -lt 12) { $black++ }
            if ($c.B -gt $c.R + 25 -and $c.B -gt 90) { $blueish++ }
        }
    }
    $stats = [pscustomobject]@{
        Pixels = $total
        BlackPct = [math]::Round(100.0 * $black / [math]::Max(1,$total), 1)
        BluePct = [math]::Round(100.0 * $blueish / [math]::Max(1,$total), 1)
        Width = $bmp.Width
        Height = $bmp.Height
    }
    $bmp.Dispose()
}
$alive = -not $proc.HasExited
try { $proc.Kill() } catch {}
Start-Sleep -Milliseconds 400

$result = [pscustomobject]@{
    Res = $tag
    Client = $client
    WinRect = $winRect
    Alive = $alive
    FPS = [math]::Round($unlocks / [math]::Max(0.1,$elapsedSec), 1)
    MaxFrame = $maxFrame
    Presents = $presentN
    Keys = $keyCount
    Elapsed = [math]::Round($elapsedSec, 1)
    CPU = $cpuPct
    WS_MB = $wsMB
    Priv_MB = $privMB
    Shot = $ok
    BlackPct = if ($stats) { $stats.BlackPct } else { $null }
    BluePct = if ($stats) { $stats.BluePct } else { $null }
    ErrLines = [regex]::Matches($newText, '(?i)fail').Count
}
$result | ConvertTo-Json -Compress | Write-Output