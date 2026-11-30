#requires -Version 5.1
<#
.SYNOPSIS
  《世纪战略》TgsUnit.ren 容器 / 单位记录 / 槽网格解析工具（P3）

.DESCRIPTION
  格式结论与证据见 doc\editor\TgsUnit.ren-格式.md。
  加载器（REA/Ghidra）：FUN_00418b60 @ VA 0x418B60；组构造 FUN_00441690；
  单位构造 FUN_004412e0；槽初始化 FUN_004410a0。

  文件结构（全部小端）：
    +0x000  char[0x20]  magic = "Unit Editor 1.5 John Rain 1998.8"
    +0x020  u32         groupCount = 5
    +0x024  组记录（按 groupCount 交错出现，不是集中目录）：
              char[0x20] 组名（GBK，NUL 填充）
              u32        unitCount
              unitCount × 0x1A240  单位记录
    单位记录 0x1A240：
      +0x000  char[0x20]  单位类名（GBK，如 "常规步兵"）
      +0x020  10 级 × 8 变体 × 0x37C 槽网格（行=等级-1；本数据仅列 0..4 有内容）
      +0x116E0 35,680 B 常量填充（18 条记录逐字节相同，加载器不读）
    槽 0x37C：
      +0x000  char[0x20]  显示名（GBK，含等级前缀，如 "7级雪原兵"）
      +0x020..+0x173      85 个 s32 字段（加载器按 9 个块逐块拷入内存槽）
      +0x174  char[0x104] "_PIC" 资源包路径（ASCII，如 UnitPak\IA_PIC.pak）
      +0x278  char[0x104] 动画资源包路径（ASCII，如 UnitPak\IA.pak）

.PARAMETER Action
  list        列出组 / 单位 / 槽填充统计
  dump        打印某单位的等级×变体槽表与关键字段
  verify      结构不变量自检（铺满、名称、路径、网格范围等）
  export-csv  导出全部填充槽为 CSV（默认 tmp\units.csv）

.PARAMETER Ren
  TgsUnit.ren 路径。缺省依次尝试 $env:TGS_GAME_DIR\TgsUnit.ren、<仓库>\out\game\TgsUnit.ren。

.PARAMETER Unit
  dump 用：单位名（精确或唯一子串）。

.PARAMETER Out
  export-csv 输出路径（缺省 <仓库>\tmp\units.csv）。

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\ren-parse.ps1 -Action verify
  powershell -ExecutionPolicy Bypass -File tools\ren-parse.ps1 -Action dump -Unit 常规步兵
  powershell -ExecutionPolicy Bypass -File tools\ren-parse.ps1 -Action export-csv -Out tmp\units.csv
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('list', 'dump', 'verify', 'export-csv')]
    [string]$Action,

    [string]$Ren,
    [string]$Unit,
    [string]$Out
)

$ErrorActionPreference = 'Stop'

# ---------------- 常量（与 doc\editor\TgsUnit.ren-格式.md 保持一致） ----------------
$Magic          = 'Unit Editor 1.5 John Rain 1998.8'
$HeaderSize     = 0x24
$GroupHeader    = 0x24
$UnitRecordSize = 0x1A240
$UnitNameSize   = 0x20
$GridOffset     = 0x20
$GridRows       = 10          # 等级 1..10
$GridCols       = 8           # 变体槽容量；本数据仅 0..4 使用
$GameCols       = 5           # 加载器实际读取的列数
$SlotSize       = 0x37C
$RowStride      = $GridCols * $SlotSize      # 0x1BE0
$ReservedOffset = $GridOffset + $GridRows * $RowStride   # 0x116E0
$SlotNameSize   = 0x20
$SlotPicOffset  = 0x174
$SlotPakOffset  = 0x278
$SlotPathSize   = 0x104
$Gbk            = [Text.Encoding]::GetEncoding(936)

# 槽内 s32 字段偏移（加载器逐块拷贝的 85 个 4 字节字段）
$SlotFieldOffsets = @()
$SlotFieldOffsets += @(0x20..0x34 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0x38..0x4B | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0x4C..0x57 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0x58..0xA7 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0xA8..0xD7 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0xD8..0x107 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0x108..0x137 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0x138..0x167 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets += @(0x168..0x173 | Where-Object { ($_ % 4) -eq 0 })
$SlotFieldOffsets = @($SlotFieldOffsets | Sort-Object -Unique)

# dump 展示的关键字段（[推断] 语义见格式文档；未知字段按偏移显示）
$KeyFields = @(
    @{ Off = 0x020; Label = 'HP候选' },
    @{ Off = 0x028; Label = '造价候选' },
    @{ Off = 0x058; Label = 'f58' },
    @{ Off = 0x060; Label = 'f60' },
    @{ Off = 0x07C; Label = '攻候选' },
    @{ Off = 0x080; Label = '防候选' },
    @{ Off = 0x084; Label = 'f84' },
    @{ Off = 0x094; Label = 'f94' },
    @{ Off = 0x098; Label = 'f98' },
    @{ Off = 0x09C; Label = 'f9C' },
    @{ Off = 0x0A0; Label = 'fA0' },
    @{ Off = 0x0A4; Label = 'fA4' }
)

# ---------------- 定位与读取 ----------------
$script:Data = $null
$script:RenPath = $null

function Resolve-RenPath {
    param([string]$Explicit)
    $root = Split-Path -Parent $PSScriptRoot
    $candidates = New-Object System.Collections.ArrayList
    if ($Explicit) { [void]$candidates.Add($Explicit) }
    if ($env:TGS_GAME_DIR) { [void]$candidates.Add((Join-Path $env:TGS_GAME_DIR 'TgsUnit.ren')) }
    [void]$candidates.Add((Join-Path $root 'out\game\TgsUnit.ren'))
    foreach ($c in $candidates) {
        $full = [IO.Path]::GetFullPath($c)
        if (Test-Path -LiteralPath $full) { return $full }
    }
    throw ("未找到 TgsUnit.ren。用 -Ren 指定，或把游戏放到 out\game\，或设置 TGS_GAME_DIR。`n已尝试：" + ($candidates -join '；'))
}

function Read-Data {
    param([string]$Path)
    $script:RenPath = Resolve-RenPath $Path
    $script:Data = [IO.File]::ReadAllBytes($script:RenPath)
}

function Get-GbkString {
    param([int]$Offset, [int]$Max)
    $end = $Offset
    $limit = [Math]::Min($Offset + $Max, $script:Data.Length)
    while ($end -lt $limit -and $script:Data[$end] -ne 0) { $end++ }
    if ($end -eq $Offset) { return '' }
    return $Gbk.GetString($script:Data, $Offset, $end - $Offset)
}

function Get-AsciiString {
    param([int]$Offset, [int]$Max)
    $end = $Offset
    $limit = [Math]::Min($Offset + $Max, $script:Data.Length)
    while ($end -lt $limit -and $script:Data[$end] -ne 0) { $end++ }
    if ($end -eq $Offset) { return '' }
    return [Text.Encoding]::ASCII.GetString($script:Data, $Offset, $end - $Offset)
}

function Get-S32 {
    param([int]$Offset)
    return [BitConverter]::ToInt32($script:Data, $Offset)
}

# ---------------- 结构解析 ----------------
function Read-Ren {
    if ($script:Data.Length -lt $HeaderSize) { throw '文件过小，不是 TgsUnit.ren' }
    $magic = Get-GbkString 0 $UnitNameSize
    if ($magic -ne $Magic) { throw ("magic 不匹配：'{0}'（期望 '{1}'）" -f $magic, $Magic) }
    $groupCount = Get-S32 0x20
    if ($groupCount -lt 1 -or $groupCount -gt 64) { throw "groupCount 异常：$groupCount" }

    $off = $HeaderSize
    $groups = New-Object System.Collections.ArrayList
    $units = New-Object System.Collections.ArrayList
    for ($g = 0; $g -lt $groupCount; $g++) {
        if ($off + $GroupHeader -gt $script:Data.Length) { throw "第 $g 组越界" }
        $groupOffset = $off
        $groupName = Get-GbkString $off $UnitNameSize
        $unitCount = Get-S32 ($off + 0x20)
        if ([string]::IsNullOrEmpty($groupName)) { throw "第 $g 组名为空（@0x$('{0:X}' -f $off)）" }
        if ($unitCount -lt 0 -or $unitCount -gt 512) { throw "第 $g 组 unitCount 异常：$unitCount" }
        $off += $GroupHeader
        $groupUnits = New-Object System.Collections.ArrayList
        for ($u = 0; $u -lt $unitCount; $u++) {
            if ($off + $UnitRecordSize -gt $script:Data.Length) { throw "组 $groupName 第 $u 个单位越界" }
            $unitName = Get-GbkString $off $UnitNameSize
            if ([string]::IsNullOrEmpty($unitName)) { throw "组 $groupName 第 $u 个单位名为空（@0x$('{0:X}' -f $off)）" }
            $unit = [pscustomobject]@{
                Group       = $groupName
                GroupIndex  = $g
                Name        = $unitName
                IndexInGroup = $u
                Offset      = $off
            }
            [void]$groupUnits.Add($unit)
            [void]$units.Add($unit)
            $off += $UnitRecordSize
        }
        [void]$groups.Add([pscustomobject]@{
            Name   = $groupName
            Index  = $g
            Offset = $groupOffset
            Count  = $unitCount
            Units  = $groupUnits
        })
    }
    if ($off -ne $script:Data.Length) {
        throw ("结构未铺满：解析结束 0x{0:X}，文件大小 0x{1:X}" -f $off, $script:Data.Length)
    }
    return [pscustomobject]@{
        Magic       = $magic
        GroupCount  = $groupCount
        Groups      = $groups
        Units       = $units
        Size        = $script:Data.Length
    }
}

function Get-Slot {
    param([int]$RecordOffset, [int]$Row, [int]$Col)
    $slotOffset = $RecordOffset + $GridOffset + $Row * $RowStride + $Col * $SlotSize
    $name = Get-GbkString $slotOffset $SlotNameSize
    if ([string]::IsNullOrEmpty($name)) { return $null }
    $fields = @{}
    foreach ($fo in $SlotFieldOffsets) { $fields[$fo] = Get-S32 ($slotOffset + $fo) }
    return [pscustomobject]@{
        RecordOffset = $RecordOffset
        Row          = $Row
        Col          = $Col
        Level        = $Row + 1
        SlotOffset   = $slotOffset
        Name         = $name
        PicPak       = Get-AsciiString ($slotOffset + $SlotPicOffset) $SlotPathSize
        Pak          = Get-AsciiString ($slotOffset + $SlotPakOffset) $SlotPathSize
        Fields       = $fields
    }
}

function Get-UnitSlots {
    param($UnitRecord)
    $list = New-Object System.Collections.ArrayList
    for ($r = 0; $r -lt $GridRows; $r++) {
        for ($c = 0; $c -lt $GridCols; $c++) {
            $slot = Get-Slot $UnitRecord.Offset $r $c
            if ($null -ne $slot) { [void]$list.Add($slot) }
        }
    }
    return $list
}

# ---------------- 输出动作 ----------------
function Get-VariantHint {
    param([string]$SlotName)
    # 去掉 "N级" 前缀，仅用于展示
    if ($SlotName -match '^\d+级(.+)$') { return $Matches[1] }
    return $SlotName
}

function Invoke-List {
    $ren = Read-Ren
    $hash = (Get-FileHash -LiteralPath $script:RenPath -Algorithm SHA256).Hash
    Write-Host '=== TgsUnit.ren ==='
    Write-Host ("文件: {0}" -f $script:RenPath)
    Write-Host ("大小: {0:N0} B   SHA-256: {1}" -f $ren.Size, $hash)
    Write-Host ("magic: {0}   组数: {1}" -f $ren.Magic, $ren.GroupCount)
    Write-Host ''
    foreach ($g in $ren.Groups) {
        Write-Host ("[组 {0}] {1}（{2} 个单位）" -f $g.Index, $g.Name, $g.Count)
        foreach ($u in $g.Units) {
            $slots = Get-UnitSlots $u
            $game = @($slots | Where-Object { $_.Col -lt $GameCols }).Count
            $variants = @($slots | ForEach-Object { Get-VariantHint $_.Name } | Select-Object -Unique)
            Write-Host ("  {0,-10} 记录@0x{1:X6}  槽 {2,2}/50  变体: {3}" -f `
                $u.Name, $u.Offset, $game, ($variants -join ' / '))
        }
    }
}

function Invoke-Dump {
    if (-not $Unit) { throw 'dump 需要 -Unit <单位名>' }
    $ren = Read-Ren
    $all = @($ren.Units)
    $matches = @($all | Where-Object { $_.Name -eq $Unit })
    if ($matches.Count -eq 0) { $matches = @($all | Where-Object { $_.Name -like "*$Unit*" }) }
    if ($matches.Count -eq 0) { throw "未找到单位：$Unit（可用 -Action list 查看）" }
    if ($matches.Count -gt 1) {
        throw ("单位名不唯一：{0}。候选：{1}" -f $Unit, (($matches | ForEach-Object { $_.Group + '/' + $_.Name }) -join '、'))
    }
    $u = $matches[0]
    $slots = Get-UnitSlots $u
    Write-Host ("=== {0} / {1}（记录 @0x{2:X6}）===" -f $u.Group, $u.Name, $u.Offset)
    Write-Host ("填充槽: {0} / 游戏读取槽位 10级×{1}变体 = 50" -f $slots.Count, $GameCols)
    Write-Host ''

    # 等级 × 变体表
    $header = '等级\列'
    for ($c = 0; $c -lt $GameCols; $c++) { $header += ("  c{0}" -f $c).PadRight(14) }
    Write-Host $header
    for ($r = 0; $r -lt $GridRows; $r++) {
        $line = ('{0,2}' -f ($r + 1)).PadRight(10)
        for ($c = 0; $c -lt $GameCols; $c++) {
            $slot = $slots | Where-Object { $_.Row -eq $r -and $_.Col -eq $c } | Select-Object -First 1
            $cell = if ($slot) { $slot.Name } else { '-' }
            $line += ('  ' + $cell).PadRight(14)
        }
        Write-Host $line
    }
    Write-Host ''

    # 明细：每级 col0 + 该级全部非空变体
    Write-Host '--- 槽明细 ---'
    foreach ($slot in $slots) {
        $rel = $slot.SlotOffset - $u.Offset
        Write-Host ("[L{0} c{1}] @+0x{2:X} {3}" -f $slot.Level, $slot.Col, $rel, $slot.Name)
        $parts = @()
        foreach ($kf in $KeyFields) {
            $v = $slot.Fields[$kf.Off]
            $parts += ("{0}=0x{1:X}({2})" -f $kf.Label, $kf.Off, $v)
        }
        Write-Host ('  字段: ' + ($parts -join '  '))
        Write-Host ('  PIC: {0}   PAK: {1}' -f $slot.PicPak, $slot.Pak)
    }
}

function Test-BytesEqual {
    param([byte[]]$A, [byte[]]$B)
    if ($A.Length -ne $B.Length) { return $false }
    return ([BitConverter]::ToString($A) -eq [BitConverter]::ToString($B))
}

function Invoke-Verify {
    $fail = New-Object System.Collections.ArrayList
    $pass = New-Object System.Collections.ArrayList
    function Assert2([bool]$cond, [string]$name, [string]$detail) {
        if ($cond) { [void]$pass.Add($name) } else { [void]$fail.Add(($name + $(if ($detail) { "（$detail）" } else { '' }))) }
    }

    $ren = Read-Ren
    $hash = (Get-FileHash -LiteralPath $script:RenPath -Algorithm SHA256).Hash
    Write-Host ("文件: {0}" -f $script:RenPath)
    Write-Host ("SHA-256: {0}" -f $hash)
    Assert2 ($ren.Magic -eq $Magic) 'magic 正确' ''
    Assert2 ($ren.GroupCount -ge 1) '组数合法' ''
    Assert2 ($ren.Size -eq $HeaderSize + $ren.GroupCount * $GroupHeader + $ren.Units.Count * $UnitRecordSize) `
        '结构铺满（首部 + 组头 + 单位记录 = 文件大小）' ''

    $totalSlots = 0
    $badCols = 0
    $badPath = 0
    $emptyGameUnit = 0
    $badReserved = 0
    $reservedRef = $null
    foreach ($u in $ren.Units) {
        $slots = Get-UnitSlots $u
        $totalSlots += $slots.Count
        if (@($slots | Where-Object { $_.Col -lt $GameCols }).Count -eq 0) { $emptyGameUnit++ }
        foreach ($s in $slots) {
            if ($s.Col -ge $GameCols) { $badCols++ }
            if ($s.PicPak -notmatch '^UnitPak\\[A-Za-z0-9_]+_PIC\.pak$') { $badPath++ }
            if ($s.Pak -notmatch '^UnitPak\\[A-Za-z0-9_]+\.pak$') { $badPath++ }
        }
        # 预留区：18 条记录应为同一常量模板（本数据观察；不满足只告警不失败）
        $ro = $u.Offset + $ReservedOffset
        $chunk = New-Object byte[] ($UnitRecordSize - $ReservedOffset)
        [Array]::Copy($script:Data, $ro, $chunk, 0, $chunk.Length)
        if ($null -eq $reservedRef) { $reservedRef = $chunk }
        elseif (-not (Test-BytesEqual $chunk $reservedRef)) { $badReserved++ }
    }
    Assert2 ($totalSlots -gt 0) '至少有一个填充槽' ''
    Assert2 ($badCols -eq 0) '填充槽均在加载器读取范围（列 0..4）' ("越界列 $badCols 个")
    Assert2 ($badPath -eq 0) 'PIC/PAK 路径格式合法（UnitPak\*）' ("异常 $badPath 个")
    Assert2 ($emptyGameUnit -eq 0) '每个单位至少一个游戏槽' ("$emptyGameUnit 个空单位")
    Assert2 ($badReserved -eq 0) '预留区为常量模板（18 条一致）' ("$badReserved 条不同")

    Write-Host ''
    foreach ($p in $pass) { Write-Host ("PASS {0}" -f $p) }
    foreach ($f in $fail) { Write-Host ("FAIL {0}" -f $f) -ForegroundColor Red }
    Write-Host ''
    if ($fail.Count -eq 0) {
        Write-Host ("结果: ALL PASS（{0} 个单位 / {1} 个填充槽）" -f $ren.Units.Count, $totalSlots)
        exit 0
    } else {
        Write-Host ("结果: {0} PASS / {1} FAIL" -f $pass.Count, $fail.Count)
        exit 1
    }
}

function Invoke-ExportCsv {
    $ren = Read-Ren
    if (-not $Out) {
        $root = Split-Path -Parent $PSScriptRoot
        $Out = Join-Path $root 'tmp\units.csv'
    }
    $outFull = [IO.Path]::GetFullPath($Out)
    $outDir = Split-Path -Parent $outFull
    if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

    $rows = New-Object System.Collections.ArrayList
    foreach ($u in $ren.Units) {
        $slots = Get-UnitSlots $u
        foreach ($s in $slots) {
            $row = [ordered]@{
                Group        = $u.Group
                Unit         = $u.Name
                Level        = $s.Level
                Col          = $s.Col
                RecordOffset = ('0x{0:X6}' -f $u.Offset)
                SlotOffset   = ('0x{0:X6}' -f $s.SlotOffset)
                Name         = $s.Name
                PicPak       = $s.PicPak
                Pak          = $s.Pak
            }
            foreach ($fo in $SlotFieldOffsets) { $row[('+0x{0:X3}' -f $fo)] = $s.Fields[$fo] }
            [void]$rows.Add([pscustomobject]$row)
        }
    }
    $rows | Export-Csv -LiteralPath $outFull -NoTypeInformation -Encoding UTF8
    Write-Host ("导出 {0} 行 × {1} 列 -> {2}" -f $rows.Count, (($rows[0] | Get-Member -MemberType NoteProperty).Count), $outFull)
}

# ---------------- 主流程 ----------------
Read-Data $Ren
switch ($Action) {
    'list'       { Invoke-List }
    'dump'       { Invoke-Dump }
    'verify'     { Invoke-Verify }
    'export-csv' { Invoke-ExportCsv }
}