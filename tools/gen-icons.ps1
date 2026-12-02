#Requires -Version 5.1
<#
  gen-icons.ps1 — 由设计稿 icons.svg 生成 WPF 的 Theme\Icons.xaml（Geometry 资源）。

  SVG 是 31 个 <symbol id="i-xxx" viewBox="0 0 24 24">，每个 symbol 内是 path/rect/circle。
  生成规则：
    - path 的 d 直接作为 Geometry 的 Data（WPF 支持 SVG path 语法）；
    - rect → 带圆角的四条边 + 四段圆弧（rx > 0）；
    - circle → 两段半圆弧闭合；
    - 资源键 = "Icon." + symbol id（例如 Icon.i-folder），与 XAML / 转换器约定一致。

  设计稿更新图标后重跑本脚本，然后重新 build：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\gen-icons.ps1
#>
[CmdletBinding()]
param(
  [string]$Svg,
  [string]$Out
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Svg) { $Svg = Join-Path $repo 'doc\editor\design\shijizhanlue-editor\icons.svg' }
if (-not $Out) { $Out = Join-Path $repo 'editor\src\TgsEdit.App\Theme\Icons.xaml' }
if (-not (Test-Path $Svg)) { throw "找不到 icons.svg：$Svg" }

$raw = [IO.File]::ReadAllText($Svg)
$symbols = [regex]::Matches($raw, '<symbol id="(i-[^"]+)"[\s\S]*?</symbol>')
$inv = [Globalization.CultureInfo]::InvariantCulture
function F([double]$v) { $v.ToString('0.###', $inv) }
function D([string]$s) { [double]::Parse($s, $inv) }
function Attrs([string]$s) {
  $a = @{}
  foreach ($m in [regex]::Matches($s, '([a-zA-Z-]+)="([^"]+)"')) { $a[$m.Groups[1].Value] = $m.Groups[2].Value }
  return $a
}

$items = @()
foreach ($sm in $symbols) {
  $name = $sm.Groups[1].Value
  $body = $sm.Value
  $parts = @()

  foreach ($m in [regex]::Matches($body, '<path\s+d="([^"]+)"')) { $parts += $m.Groups[1].Value }

  foreach ($m in [regex]::Matches($body, '<rect\s+([^/>]+)/?>')) {
    $a = Attrs $m.Groups[1].Value
    [double]$x = D $a['x']; [double]$y = D $a['y']
    [double]$w = D $a['width']; [double]$h = D $a['height']
    [double]$r = if ($a.ContainsKey('rx')) { D $a['rx'] } else { 0 }
    [double]$x2 = $x + $w; [double]$y2 = $y + $h
    if ($r -gt 0) {
      $parts += "M$(F ($x+$r)),$(F $y) H$(F ($x2-$r)) A$(F $r),$(F $r) 0 0 1 $(F $x2),$(F ($y+$r)) V$(F ($y2-$r)) A$(F $r),$(F $r) 0 0 1 $(F ($x2-$r)),$(F $y2) H$(F ($x+$r)) A$(F $r),$(F $r) 0 0 1 $(F $x),$(F ($y2-$r)) V$(F ($y+$r)) A$(F $r),$(F $r) 0 0 1 $(F ($x+$r)),$(F $y) Z"
    } else {
      $parts += "M$(F $x),$(F $y) H$(F $x2) V$(F $y2) H$(F $x) Z"
    }
  }

  foreach ($m in [regex]::Matches($body, '<circle\s+([^/>]+)/?>')) {
    $a = Attrs $m.Groups[1].Value
    [double]$cx = D $a['cx']; [double]$cy = D $a['cy']; [double]$r = D $a['r']
    $parts += "M$(F ($cx-$r)),$(F $cy) A$(F $r),$(F $r) 0 1 0 $(F ($cx+$r)),$(F $cy) A$(F $r),$(F $r) 0 1 0 $(F ($cx-$r)),$(F $cy) Z"
  }

  $items += [pscustomobject]@{ Name = $name; Data = ($parts -join ' ') }
}

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"')
[void]$sb.AppendLine('                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">')
[void]$sb.AppendLine('  <!-- 由 tools\gen-icons.ps1 从 doc\editor\design\shijizhanlue-editor\icons.svg 生成。-->')
[void]$sb.AppendLine('  <!-- 24×24 网格，线性描边 1.75；资源键 = Icon + SVG symbol id（如 Icon.i-folder）。不要手改。-->')
foreach ($it in $items) {
  [void]$sb.AppendLine(('  <Geometry x:Key="Icon.{0}">{1}</Geometry>' -f $it.Name, [Security.SecurityElement]::Escape($it.Data)))
}
[void]$sb.AppendLine('</ResourceDictionary>')
[IO.File]::WriteAllText($Out, $sb.ToString(), (New-Object System.Text.UTF8Encoding $false))
Write-Host ("generated {0} icons -> {1}" -f $items.Count, $Out)