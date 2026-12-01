<#
  tgs-parse.ps1 —— 世纪战略 .Tgs 存档解析/校验/导出工具
  结论来源：doc\editor\Tgs-存档格式.md（v0.1）+ REA 反编译
    - 写档：FUN_00430520（AutoSave）/ FUN_004351E0（玩家存档）
    - 预览：FUN_00415870；记录构造：FUN_004355f0（城市 0x168）/ FUN_004356c0（单位 0x34C）/ FUN_004308b0（附加 0xFC）
  用法：
    tools\tgs-parse.ps1 -Action info   -Tgs out\game\Save\1.Tgs
    tools\tgs-parse.ps1 -Action dump   -Tgs out\game\Save\1.Tgs
    tools\tgs-parse.ps1 -Action verify -SaveDir out\game\Save
  说明：
    - 存档本身不含 W/H/城市数/单位数；靠 0x0000 处标题匹配同名 .mis（本工具按 out\game 下 *.mis 的标题建索引）。
    - 布局：0x1508 头 + W*H*5 格 + C×0x168（+可选 0x34C）+ U×0x34C（+可选 0x34C）+ 若干 0xFC 附加记录。
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory=$true)][ValidateSet('info','dump','verify')] [string]$Action,
  [string]$Tgs,
  [string]$SaveDir = '.\out\game\Save',
  [string]$GameDir = '.\out\game'
)
$ErrorActionPreference = 'Stop'

function U32([byte[]]$x,[int]$o){ if($o -lt 0 -or $o+4 -gt $x.Length){ return -1 }; return [BitConverter]::ToUInt32($x,$o) }
function GBK([byte[]]$x,[int]$o,[int]$max){ if($o -ge $x.Length){ return '' }; $e=$o; while($e -lt $x.Length -and $e -lt $o+$max -and $x[$e] -ne 0){ $e++ }; return [Text.Encoding]::GetEncoding(936).GetString($x,$o,$e-$o) }

function Get-MissionIndex([string]$dir){
  $map=@{}
  if(-not (Test-Path $dir)){ return $map }
  Get-ChildItem $dir -Recurse -Filter *.mis -ErrorAction SilentlyContinue | ForEach-Object {
    $b=[IO.File]::ReadAllBytes($_.FullName)
    if($b.Length -lt 0x10DC){ return }
    $t=GBK $b 0 64
    if(-not $map.ContainsKey($t)){ $map[$t]=[pscustomobject]@{ file=$_.FullName; W=(U32 $b 0x10D4); H=(U32 $b 0x10D8); C=(U32 $b 0x10CC); U=(U32 $b 0x10D0) } }
  }
  return $map
}

$script:Missions = Get-MissionIndex $GameDir

function Parse-Tgs([string]$path){
  $b=[IO.File]::ReadAllBytes((Resolve-Path $path).Path)
  $title = GBK $b 0 64
  $mis = $script:Missions[$title]
  $r = [pscustomobject]@{
    Path=$path; Bytes=$b.Length; Title=$title; Name=(GBK $b 0x10E0 0x104); Mission=$mis; Ok=$true; Errors=@()
    Cities=@(); Units=@(); Extras=0; GridOff=0; EndOffset=0
  }
  if(-not $mis){ $r.Ok=$false; $r.Errors += ('标题 [{0}] 未匹配到 .mis' -f $title); return $r }
  $off = 0x1508
  $gridBytes = $mis.W * $mis.H * 5
  $r.GridOff = $off
  $off += $gridBytes
  for($i=0;$i -lt $mis.C;$i++){
    if($off + 0x168 -gt $b.Length){ $r.Ok=$false; $r.Errors += ('城市 {0} 越界' -f $i); return $r }
    $rec=[pscustomobject]@{
      Index=$i; Offset=$off; Name=(GBK $b $off 64); Owner=(U32 $b ($off+0x20)); X=(U32 $b ($off+0x24)); Y=(U32 $b ($off+0x28)); Flag=$b[$off+0x164]
    }
    $r.Cities += $rec
    $off += 0x168
    if($rec.Flag -ne 0){ $off += 0x34C }
  }
  for($i=0;$i -lt $mis.U;$i++){
    if($off + 0x34C -gt $b.Length){ $r.Ok=$false; $r.Errors += ('单位 {0} 越界' -f $i); return $r }
    $rec=[pscustomobject]@{
      Index=$i; Offset=$off; Name=(GBK $b ($off+0x24) 40); Leader=(GBK $b ($off+0x44) 40); Extra=(U32 $b ($off+0x348))
    }
    $r.Units += $rec
    $off += 0x34C
    if($rec.Extra -ne 0){ $off += 0x34C }
  }
  $rest = $b.Length - $off
  if($rest -lt 0){ $r.Ok=$false; $r.Errors += '记录越出文件尾部'; return $r }
  if($rest % 0xFC -ne 0){ $r.Ok=$false; $r.Errors += ('尾部剩余 {0} B 不是 0xFC 的整数倍' -f $rest); return $r }
  $r.Extras = $rest / 0xFC
  $r.EndOffset = $off
  return $r
}

switch($Action){
  'info' {
    if(-not $Tgs){ throw 'info 需要 -Tgs' }
    $r = Parse-Tgs $Tgs
    Write-Host ('标题    : {0}' -f $r.Title)
    Write-Host ('说明    : [{0}]' -f $r.Name)
    if($r.Mission){ Write-Host ('任务    : {0} W={1} H={2} 城市={3} 单位={4}' -f (Split-Path $r.Mission.file -Leaf),$r.Mission.W,$r.Mission.H,$r.Mission.C,$r.Mission.U) }
    Write-Host ('城市 {0} 条 / 单位 {1} 条 / 附加 0xFC {2} 条 / 解析终点 0x{3:X} / 文件 0x{4:X}' -f $r.Cities.Count,$r.Units.Count,$r.Extras,$r.EndOffset,$r.Bytes)
    if($r.Ok){ Write-Host 'VERDICT : OK' } else { Write-Host 'VERDICT : FAIL'; foreach($e in $r.Errors){ Write-Host ('  ERR ' + $e) } ; exit 1 }
  }
  'dump' {
    if(-not $Tgs){ throw 'dump 需要 -Tgs' }
    $r = Parse-Tgs $Tgs
    if($r.Mission){ Write-Host ('== {0}（{1}）==' -f $r.Title,(Split-Path $r.Mission.file -Leaf)) }
    Write-Host ('城市 {0} 条:' -f $r.Cities.Count)
    $r.Cities | Format-Table Index,Name,Owner,X,Y,Flag -AutoSize
    Write-Host ('单位 {0} 条（显示前 200）:' -f $r.Units.Count)
    $r.Units | Select-Object -First 200 | Format-Table Index,Name,Leader,Extra -AutoSize
    Write-Host ('附加 0xFC 记录: {0} 条' -f $r.Extras)
    if($r.Ok){ Write-Host 'VERDICT : OK' } else { Write-Host 'VERDICT : FAIL'; exit 1 }
  }
  'verify' {
    if(-not (Test-Path $SaveDir)){ throw ('找不到 ' + $SaveDir) }
    $files = Get-ChildItem $SaveDir -Filter *.Tgs
    $ok=0; $fail=0
    foreach($f in $files){
      try{
        $r = Parse-Tgs $f.FullName
        if($r.Ok){ $ok++; Write-Host ('OK   {0,-14} title=[{1}] 城市={2} 单位={3} 附加={4}' -f $f.Name,$r.Title,$r.Cities.Count,$r.Units.Count,$r.Extras) }
        else { $fail++; Write-Host ('FAIL {0,-14} {1}' -f $f.Name,($r.Errors -join '; ')) }
      } catch { $fail++; Write-Host ('FAIL {0,-14} {1}' -f $f.Name,$_.Exception.Message) }
    }
    Write-Host ('verify: 共 {0} / OK {1} / FAIL {2}' -f $files.Count,$ok,$fail)
    if($fail -gt 0){ exit 1 }
  }
}