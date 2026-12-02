<#
  pa1-parse.ps1 —— 世纪战略 .pa1（PAKB）图像库解析/导出/校验工具
  结论来源：doc\editor\PAKB-pa1格式.md（v0.2）+ REA 反编译（FUN_00421000 加载器、FUN_00422094 16bpp 解码、FUN_00421EA4 8bpp 解码）
  用法：
    # 1) 先用 mfm-tool 生成成员索引
    tools\mfm-tool.ps1 -Action list -Mfm out\game\data1.mfm -Csv tmp\pa1-index.csv
    # 2) 校验全部 .pa1（头部 + 帧0 解码健全性）
    tools\pa1-parse.ps1 -Action verify -Mfm out\game\data1.mfm -IndexCsv tmp\pa1-index.csv
    # 3) 导出单个成员为 PNG
    tools\pa1-parse.ps1 -Action export -Mfm out\game\data1.mfm -Member '/TerrainPak/Terrain_Tree.pa1' -Frame 0 -Mode 1 -Out tmp\tree.png
    # 4) 列出头部
    tools\pa1-parse.ps1 -Action list -Mfm out\game\data1.mfm -IndexCsv tmp\pa1-index.csv
  说明：
    - PAKB = 0x24 头 + N×h 行偏移表 + 像素；16bpp 有 565/555 两份半区，8bpp 单份+两套调色板。
    - 行 RLE：u16 skip、u16 count；16bpp 像素 = count×u16（RGB565/555），8bpp 像素 = count×u8（调色板索引）。
    - 8bpp 调色板：0x24（Mode 0）/ 0x224（Mode 1），各 256×u16（RGB555）。
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory=$true)][ValidateSet('list','verify','export')] [string]$Action,
  [string]$Mfm = '.\out\game\data1.mfm',
  [string]$IndexCsv,
  [string]$Member,
  [int]$Frame = 0,
  [ValidateSet(0,1)] [int]$Mode = 1,
  [string]$Out
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function U32([byte[]]$x,[int]$o){ if($o -lt 0 -or $o+4 -gt $x.Length){ return -1 }; return [BitConverter]::ToUInt32($x,$o) }
function U16([byte[]]$x,[int]$o){ if($o -lt 0 -or $o+2 -gt $x.Length){ return -1 }; return [BitConverter]::ToUInt16($x,$o) }

function Read-PakInfo([byte[]]$p){
  if($p.Length -lt 0x424){ throw 'too small' }
  $magic=[Text.Encoding]::ASCII.GetString($p,0,4)
  if($magic -ne 'PAKB'){ throw ('bad magic ' + $magic) }
  $ver=U32 $p 4
  if($ver -ne 1){ throw ('bad version ' + $ver) }
  $bFlag=U32 $p 8; $cField=U32 $p 0x0C
  $w=U32 $p 0x10; $h=U32 $p 0x14; $N=U32 $p 0x18; $bpp=U32 $p 0x1C
  $key0=U16 $p 0x20; $key1=U16 $p 0x22
  $is8 = ($bpp -eq 8)
  if($is8){ $table=0x424; $pal0=0x24; $pal1=0x224 }
  else { $table=0x24; $pal0=-1; $pal1=-1 }
  $pix = $table + $N*4*$h
  if($pix -gt $p.Length){ throw ('layout overflow pix=0x{0:X} len={1}' -f $pix,$p.Length) }
  $half = 0
  if(-not $is8){ $half=[int][Math]::Floor(($p.Length-$pix)/2) }
  return [pscustomobject]@{ W=$w; H=$h; N=$N; Bpp=$bpp; Is8=$is8; B=$bFlag; C=$cField; Key0=$key0; Key1=$key1
    Table=$table; Pix=$pix; Half=$half; Pal0=$pal0; Pal1=$pal1; Len=$p.Length }
}

function Get-Palette([byte[]]$p,[pscustomobject]$info,[int]$mode){
  $pal=New-Object 'int[]' 256
  $off = if($mode -eq 0){$info.Pal0}else{$info.Pal1}
  for($i=0;$i -lt 256;$i++){ $pal[$i]=[int](U16 $p ($off+$i*2)) }
  return ,$pal
}

function Decode-Row8([byte[]]$p,[int]$pix,[int]$off,[int]$w,[int[]]$pal){
  $px=New-Object 'int[]' $w; for($i=0;$i -lt $w;$i++){ $px[$i]=-1 }
  $q=$pix+$off; $x=0
  while($x -lt $w){
    if($q+2 -gt $p.Length){ break }
    $skip=[int](U16 $p $q); $q+=2; $x+=$skip
    if($x -ge $w){ break }
    if($q+2 -gt $p.Length){ break }
    $cnt=[int](U16 $p $q); $q+=2
    for($k=0;$k -lt $cnt -and $x -lt $w;$k++){
      if($q -ge $p.Length){ break }
      $px[$x]=$pal[[int]$p[$q]]; $q++; $x++
    }
  }
  return ,$px
}

function Decode-Row16([byte[]]$p,[int]$pix,[int]$off,[int]$w){
  $px=New-Object 'int[]' $w; for($i=0;$i -lt $w;$i++){ $px[$i]=-1 }
  $q=$pix+$off; $x=0
  while($x -lt $w){
    if($q+2 -gt $p.Length){ break }
    $skip=[int](U16 $p $q); $q+=2; $x+=$skip
    if($x -ge $w){ break }
    if($q+2 -gt $p.Length){ break }
    $cnt=[int](U16 $p $q); $q+=2
    for($k=0;$k -lt $cnt -and $x -lt $w;$k++){
      if($q+2 -gt $p.Length){ break }
      $px[$x]=[int](U16 $p $q); $q+=2; $x++
    }
  }
  return ,$px
}

function Decode-Frame([byte[]]$p,[pscustomobject]$info,[int]$frame,[int]$mode){
  $pix=$info.Pix
  if((-not $info.Is8) -and $mode -ne 0){ $pix += $info.Half }
  $pal=$null
  if($info.Is8){ $pal = Get-Palette $p $info $mode }
  $rows=New-Object 'System.Collections.Generic.List[int[]]'
  for($y=0;$y -lt $info.H;$y++){
    $off=[int](U32 $p ($info.Table + ($frame*$info.H + $y)*4))
    if($off -lt 0){ throw ('row offset oob y=' + $y) }
    if($info.Is8){ $rows.Add((Decode-Row8 $p $pix $off $info.W $pal)) }
    else { $rows.Add((Decode-Row16 $p $pix $off $info.W)) }
  }
  return ,$rows
}

function Color565([int]$v){ $r=($v -shr 11) -band 0x1F; $g=($v -shr 5) -band 0x3F; $b=$v -band 0x1F
  return (([int]($r*255/31) -shl 16) -bor ([int]($g*255/63) -shl 8) -bor [int]($b*255/31)) }
function Color555([int]$v){ $r=($v -shr 10) -band 0x1F; $g=($v -shr 5) -band 0x1F; $b=$v -band 0x1F
  return (([int]($r*255/31) -shl 16) -bor ([int]($g*255/31) -shl 8) -bor [int]($b*255/31)) }

function Save-FramePng([byte[]]$p,[pscustomobject]$info,[int]$frame,[int]$mode,[string]$out){
  if($frame -lt 0 -or $frame -ge $info.N){ throw ('frame out of range 0..' + ($info.N-1)) }
  $rows = Decode-Frame $p $info $frame $mode
  $w = [int]$info.W; $h = [int]$info.H
  $bmp = New-Object System.Drawing.Bitmap -ArgumentList $w,$h
  for($y=0;$y -lt $info.H;$y++){
    $row=$rows[$y]
    # 文件行 0 = 图像底部（REA FUN_00422094 目标行指针自下而上递减），导出时垂直翻转。
    $dy = $info.H - 1 - $y
    for($x=0;$x -lt $info.W;$x++){
      $v=$row[$x]
      if($v -lt 0){ $bmp.SetPixel($x,$dy,[System.Drawing.Color]::FromArgb(255,0,255,0)); continue }
      if($info.Is8){ $c = Color555 $v }
      elseif($mode -eq 0){ $c = Color565 $v } else { $c = Color555 $v }
      $bmp.SetPixel($x,$dy,[System.Drawing.Color]::FromArgb(($c -shr 16) -band 255,($c -shr 8) -band 255,$c -band 255))
    }
  }
  $bmp.Save($out,[System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  return ($info.W*$info.H)
}

function Get-Members{
  if(-not $IndexCsv -or -not (Test-Path $IndexCsv)){ throw '需要 -IndexCsv（先跑 mfm-tool -Action list -Csv）' }
  $rows = Import-Csv -LiteralPath $IndexCsv
  return $rows
}

$mfmBytes = $null
if($Action -ne 'export' -and -not (Test-Path $Mfm)){ throw ('找不到 ' + $Mfm) }
if(Test-Path $Mfm){ $mfmBytes=[IO.File]::ReadAllBytes((Resolve-Path $Mfm).Path) }

switch($Action){
  'list' {
    $items = Get-Members | Where-Object { $_.path -match '\.pa1$' }
    '{0} 个 .pa1' -f $items.Count
    $obj = foreach($it in $items){
      $off=[int]$it.off; $len=[int]$it.len
      if($off -lt 0 -or $len -le 0 -or $off+$len -gt $mfmBytes.Length){ continue }
      $p=New-Object byte[] $len; [Array]::Copy($mfmBytes,$off,$p,0,$len)
      try { $i=Read-PakInfo $p; [pscustomobject]@{path=$it.path; w=$i.W; h=$i.H; N=$i.N; bpp=$i.Bpp; B=$i.B; bytes=$len} }
      catch { [pscustomobject]@{path=$it.path; w='ERR'; h=''; N=''; bpp=''; B=''; bytes=$len} }
    }
    $obj | Format-Table -AutoSize
  }
  'verify' {
    $items = Get-Members | Where-Object { $_.path -match '\.pa1$' }
    $ok=0; $fail=0; $failList=@()
    $cov=New-Object 'System.Collections.Generic.List[double]'
    $byBpp=@{}
    foreach($it in $items){
      $off=[int]$it.off; $len=[int]$it.len
      if($off -lt 0 -or $len -le 0 -or $off+$len -gt $mfmBytes.Length){ $fail++; $failList += ($it.path + ' : slice oob'); continue }
      $p=New-Object byte[] $len; [Array]::Copy($mfmBytes,$off,$p,0,$len)
      try{
        $i=Read-PakInfo $p
        if(-not $byBpp.ContainsKey($i.Bpp)){ $byBpp[$i.Bpp]=0 }; $byBpp[$i.Bpp]++
        $rows = Decode-Frame $p $i 0 $Mode
        $n=0; foreach($r in $rows){ foreach($v in $r){ if($v -ge 0){ $n++ } } }
        $cov.Add([Math]::Round(100.0*$n/($i.W*$i.H),1))
        $ok++
      } catch { $fail++; $failList += ($it.path + ' : ' + $_.Exception.Message) }
    }
    "verify: 总 {0} / OK {1} / FAIL {2}（Mode={3}，帧0）" -f $items.Count,$ok,$fail,$Mode
    'bpp 分布: ' + (($byBpp.GetEnumerator() | Sort-Object Name | ForEach-Object { 'bpp{0}={1}' -f $_.Key,$_.Value }) -join ' ')
    if($cov.Count -gt 0){
      $sorted=$cov | Sort-Object
      '帧0 覆盖率: min={0}% / 中位={1}% / max={2}%' -f $sorted[0],$sorted[[int]($sorted.Count/2)],$sorted[-1]
    }
    if($failList.Count -gt 0){ '--- 失败列表 ---'; $failList | Select-Object -First 30 }
    if($fail -gt 0){ exit 1 }
  }
  'export' {
    if(-not $Member){ throw 'export 需要 -Member（如 /TerrainPak/Terrain_Tree.pa1）' }
    if(-not $Out){ throw 'export 需要 -Out（PNG 路径）' }
    $items = Get-Members
    $it = $items | Where-Object { $_.path -eq $Member } | Select-Object -First 1
    if(-not $it){ throw ('找不到成员 ' + $Member) }
    $off=[int]$it.off; $len=[int]$it.len
    $p=New-Object byte[] $len; [Array]::Copy($mfmBytes,$off,$p,0,$len)
    $i=Read-PakInfo $p
    $px = Save-FramePng $p $i $Frame $Mode $Out
    '导出 {0} 帧{1} Mode={2} -> {3}（{4}x{5}，{6} 像素）' -f $Member,$Frame,$Mode,$Out,$i.W,$i.H,$px
  }
}