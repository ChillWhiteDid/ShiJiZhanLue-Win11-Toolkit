<#
  mfm-tool.ps1 — 世纪战略 data1.mfm 容器工具
  基于静态逆向结论（见 doc\reverse\core\世纪战略-分析报告.md §11 附录 A，原 v2.0 报告已合入）：
    容器 = [u32 dataStart][13 字节前导] + 记录流 + 数据区
    记录 = [u32 type=1][u32 nameLen(含 NUL)][name] + (文件: u32 len | 目录: 子记录... u32 0)
    偏移不存盘，运行时由 dataStart 逐条累加得出。
  仅静态读写，不运行游戏。PowerShell 5.1+ / 7+ 均可。
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory=$true)][ValidateSet('list','verify','extract','replace')] [string]$Action,
  [string]$Mfm = '.\data1.mfm',
  [string]$Path,            # 容器内路径，如 /SystemPak/Cursor.pak
  [string]$File,            # extract 的输出文件 / replace 的输入文件
  [string]$Out,             # replace 的输出容器
  [string]$Csv               # list 导出 csv
)
$ErrorActionPreference = 'Stop'

function Get-U32([byte[]]$b,[int]$o){ [BitConverter]::ToUInt32($b,$o) }
function Set-U32([byte[]]$b,[int]$o,[uint32]$v){ $t=[BitConverter]::GetBytes($v); [Array]::Copy($t,0,$b,$o,4) }

function Read-Tree([byte[]]$b,[int]$p,[string]$prefix,$acc){
  while($true){
    if((Get-U32 $b $p) -eq 0){ return $p+4 }
    $n = Get-U32 $b ($p+4)
    if($n -lt 1 -or $n -gt 255){ throw ("坏记录 @0x{0:x}（前缀 {1}）" -f $p,$prefix) }
    $name = [Text.Encoding]::ASCII.GetString($b,$p+8,$n-1)
    $after = $p+8+$n
    $v = Get-U32 $b $after
    $isDir = $false
    if($v -ge 1 -and $v -le 3){
      $n2 = Get-U32 $b ($after+4)
      if($n2 -ge 1 -and $n2 -le 255){
        $probe = [Text.Encoding]::ASCII.GetString($b,$after+8,$n2-1)
        if($probe -match '^[\x20-\x7e]+$'){ $isDir = $true }
      }
    }
    if($isDir){ $p = Read-Tree $b $after "$prefix/$name" $acc }
    else {
      [void]$acc.Add([pscustomobject]@{ path="$prefix/$name"; lenOff=$after; len=[int64]$v })
      $p = $after+4
    }
  }
}

function Open-Mfm([string]$p){
  $bytes = [IO.File]::ReadAllBytes((Resolve-Path $p).Path)
  $acc = New-Object System.Collections.ArrayList
  $end = Read-Tree $bytes 0x11 '' $acc
  $dataStart = Get-U32 $bytes 0
  $off = [int64]$dataStart
  foreach($e in $acc){ $e | Add-Member -NotePropertyName off -NotePropertyValue $off -Force; $off += $e.len }
  return [pscustomobject]@{ bytes=$bytes; items=$acc; dataStart=$dataStart; dirEnd=$end; tailEnd=$off }
}

function Rle-Decode([byte[]]$src,[int]$outLen){
  $out = New-Object byte[] $outLen; $i=0; $o=0
  while($o -lt $outLen){
    if($i -ge $src.Length){ throw "RLE 流提前结束" }
    $b = $src[$i]; $i++
    if(($b -band 0x80) -ne 0){
      $n = $b -band 0x7F; $v = $src[$i]; $i++
      for($k=0;$k -lt $n;$k++){ if($o -lt $outLen){ $out[$o]=$v; $o++ } }
    } else { $out[$o]=$b; $o++ }
  }
  return ,$out
}

function Rle-Encode([byte[]]$src){
  $list = New-Object System.Collections.Generic.List[byte]; $i=0
  while($i -lt $src.Length){
    $v = $src[$i]; $run = 1
    while(($i+$run) -lt $src.Length -and $src[$i+$run] -eq $v -and $run -lt 127){ $run++ }
    if($run -ge 2){ $list.Add([byte](0x80 -bor $run)); $list.Add($v); $i += $run }
    else { $list.Add($v); $i++ }
  }
  return ,$list.ToArray()
}

$m = Open-Mfm $Mfm

switch($Action){
  'list' {
    "{0} 个文件，数据区起点 {1}，目录区终点 {2}" -f $m.items.Count,$m.dataStart,$m.dirEnd
    $m.items | Select-Object path,off,len | Format-Table -AutoSize
    if($Csv){ $m.items | Select-Object path,off,len | Export-Csv -LiteralPath $Csv -NoTypeInformation -Encoding UTF8; "csv -> $Csv" }
  }
  'verify' {
    $sum = ($m.items | Measure-Object len -Sum).Sum
    $size = $m.bytes.Length
    $okSum  = ($sum -eq ($size - $m.dataStart))
    $okEnd  = ($m.tailEnd -eq $size)
    $okDir  = ($m.dirEnd -le $m.dataStart)
    "files      : $($m.items.Count)"
    "dataStart  : $($m.dataStart)"
    "sum(len)   : $sum   期望 $($size - $m.dataStart)   -> $okSum"
    "末尾对齐   : $($m.tailEnd)   文件大小 $size      -> $okEnd"
    "目录区终点 : $($m.dirEnd)  <= dataStart          -> $okDir"
    if($okSum -and $okEnd -and $okDir){ "VERDICT: OK" } else { "VERDICT: BROKEN"; exit 1 }
  }
  'extract' {
    if(-not $Path -or -not $File){ throw "extract 需要 -Path 和 -File" }
    $e = $m.items | Where-Object { $_.path -eq $Path }
    if(-not $e){ throw "找不到 $Path" }
    $seg = New-Object byte[] $e.len; [Array]::Copy($m.bytes,$e.off,$seg,0,$e.len)
    if($e.len -ge 24 -and (Get-U32 $seg 0) -ge 1 -and (Get-U32 $seg 0) -le 0x100){
      $rawSize = Get-U32 $seg 16; $packed = Get-U32 $seg 20
      $payload = New-Object byte[] $packed; [Array]::Copy($seg,24,$payload,0,$packed)
      $raw = Rle-Decode $payload $rawSize
      [IO.File]::WriteAllBytes((Join-Path (Get-Location) $File),$raw)
      "解压 $(24+$packed)=$($e.len) B -> $rawSize B : $File"
    } else {
      [IO.File]::WriteAllBytes((Join-Path (Get-Location) $File),$seg)
      "原样导出 $($e.len) B（非 24 字节头格式）: $File"
    }
  }
  'replace' {
    if(-not $Path -or -not $File -or -not $Out){ throw "replace 需要 -Path -File -Out" }
    $e = $m.items | Where-Object { $_.path -eq $Path }
    if(-not $e){ throw "找不到 $Path" }
    $newRaw = [IO.File]::ReadAllBytes((Resolve-Path $File).Path)
    $hdr = New-Object byte[] 24; [Array]::Copy($m.bytes,$e.off,$hdr,0,24)
    if(-not ((Get-U32 $hdr 0) -ge 1 -and (Get-U32 $hdr 0) -le 0x100)){ throw "该成员不是 24 字节头格式，不能直接替换" }
    Set-U32 $hdr 16 ([uint32]$newRaw.Length)
    $packed = Rle-Encode $newRaw
    Set-U32 $hdr 20 ([uint32]$packed.Length)
    $member = New-Object byte[] (24+$packed.Length)
    [Array]::Copy($hdr,0,$member,0,24); [Array]::Copy($packed,0,$member,24,$packed.Length)
    $ms = New-Object IO.MemoryStream
    $ms.Write($m.bytes,0,$e.lenOff)
    $ms.Write([BitConverter]::GetBytes([uint32]$member.Length),0,4)
    $ms.Write($m.bytes,$e.lenOff+4,$e.off-($e.lenOff+4))
    $ms.Write($member,0,$member.Length)
    $ms.Write($m.bytes,$e.off+$e.len,$m.bytes.Length-($e.off+$e.len))
    [IO.File]::WriteAllBytes((Join-Path (Get-Location) $Out),$ms.ToArray())
    "写出 $Out : $($ms.Length) B（原 $($m.bytes.Length) B, delta $($ms.Length-$m.bytes.Length)）"
    $ms.Dispose()
  }
}
