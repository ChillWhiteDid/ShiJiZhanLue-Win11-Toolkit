#requires -Version 5.1
<#
.SYNOPSIS
  《世纪战略》.mis 任务/关卡文件解析工具（P3）

.DESCRIPTION
  格式结论与证据见 doc\editor\mis-任务关卡格式.md。
  加载器（REA/Ghidra）：
    独立任务 FUN_004361C0 @ 0x4361C0（拼 "Mission\<名>.mis"）
    战役     FUN_004186C0 @ 0x4186C0（拼 "Standard\Data_"）
    菜单扫描 FUN_00423040 @ 0x423040（只读 0x10DC 头）
    地图构造 FUN_00419E80 @ 0x419E80；地形解码 FUN_0041D2F0 @ 0x41D2F0
    城市链表 FUN_00413FC0；城市对象 FUN_00413D60；单位构造 FUN_0043E560

  文件结构（全部小端）：
    +0x0000  0x400          标题区（+0=GBK 标题+NUL；其余多为编辑器内存残留）
    +0x0400  0x400          战前简报（GBK + CRLF，NUL 结尾）
    +0x0800  0x400          胜利文本（同上）
    +0x0C00  0x400          失败文本（同上）
    +0x1000  0xC4           u32[7][7] 阵营关系矩阵（0=敌对，1=盟军）
    +0x10C4  u32            阵营标识 A（[推断] AI/敌方阵营）
    +0x10C8  u32            保留（恒 0）
    +0x10CC  u32            城市记录数 N100
    +0x10D0  u32            单位记录数 N118
    +0x10D4  u32            地图宽 W（X 格数 / 行指针数组长度）
    +0x10D8  u32            地图高 H（每行格数）
    +0x10DC  W*H*5          地图网格（行=W，行内 H 格，每格 5 B）
    +0x10DC+W*H*5   N100*100    城市表
    +…              N118*0x118  单位表（结构见 TgsUnit.ren-格式.md §6.8）

  单元格 5 B：
    +0  [未知]        观察 0..73（疑似渲染高度/图块变体）
    +1  基础地形      0..3 陆地主类型；4=水面
    +2  水面标记      仅 +1==4 且非 0 时地形=5（桥/渡口）
    +3  地物覆盖      0=无；1→6；5..10→地形 6..11；11→不可通行
    +4  [未知]        观察 0..15（疑似地物变体/装饰）

.PARAMETER Action
  list        列出全部 .mis 的标题 / A / 尺寸 / 城市数 / 单位数
  dump        打印单个 .mis 详情（头字段 / 三段文本 / 城市表 / 单位表摘要 / 地形直方图）
  verify      结构不变量 + 尺寸恒等式 + 解析→重建逐字节比对
  export-csv  导出城市表与单位表 CSV（默认 tmp\mis-cities.csv / tmp\mis-units.csv）

.PARAMETER Mis
  dump 用：单个 .mis 路径。

.PARAMETER Dir
  游戏目录。缺省依次尝试 $env:TGS_GAME_DIR、<仓库>\out\game。

.PARAMETER Out
  export-csv 输出前缀（缺省会生成 <前缀>-cities.csv 与 <前缀>-units.csv；默认 tmp\mis）。

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action verify
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action list
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action dump -Mis out\game\Mission\DuneFox.mis
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\mis-parse.ps1 -Action export-csv
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('list', 'dump', 'verify', 'export-csv')]
    [string]$Action,

    [string]$Mis,
    [string]$Dir,
    [string]$Out
)

$ErrorActionPreference = 'Stop'

$script:RepoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$script:HeaderSize = 0x10DC
$script:CitySize = 100
$script:UnitSize = 0x118
$script:Enc = [Text.Encoding]::GetEncoding(936)

# ---------------- 基础工具 ----------------

function Resolve-GameDir {
    param([string]$Given)
    if ($Given) {
        if (-not (Test-Path -LiteralPath $Given)) { throw "游戏目录不存在：$Given" }
        return (Resolve-Path -LiteralPath $Given).Path
    }
    if ($env:TGS_GAME_DIR -and (Test-Path -LiteralPath $env:TGS_GAME_DIR)) {
        return (Resolve-Path -LiteralPath $env:TGS_GAME_DIR).Path
    }
    $def = Join-Path $script:RepoRoot 'out\game'
    if (-not (Test-Path -LiteralPath $def)) { throw "找不到游戏目录：请用 -Dir 指定，或设置 TGS_GAME_DIR（默认 $def）" }
    return $def
}

function Get-MisFiles {
    param([string]$GameDir)
    $list = New-Object System.Collections.ArrayList
    foreach ($sub in @('Mission', 'Standard')) {
        $pat = Join-Path $GameDir ("{0}\*.mis" -f $sub)
        Get-ChildItem -Path $pat -ErrorAction SilentlyContinue | ForEach-Object { [void]$list.Add($_) }
    }
    return @($list | Sort-Object FullName)
}

function Split-TextLines {
    param([byte[]]$Bytes, [int]$Offset, [int]$Length)
    $raw = $script:Enc.GetString($Bytes, $Offset, $Length)
    return @($raw -split "`r`n")
}

function Get-TerrainIndex {
    param([byte]$B1, [byte]$B2, [byte]$B3)
    if ($B3 -eq 1) { return 6 }
    if ($B3 -gt 4) {
        if ($B3 -ge 5 -and $B3 -le 10) { return ($B3 + 1) }
        return -1
    }
    if ($B1 -le 3) { return [int]$B1 }
    if ($B1 -eq 4) {
        if ($B2 -ne 0) { return 5 }
    }
    return -1
}

function Format-Hex4 { param([byte[]]$b, [int]$o) return ('{0:X2} {1:X2} {2:X2} {3:X2}' -f $b[$o], $b[$o + 1], $b[$o + 2], $b[$o + 3]) }

function Test-BytesEqual {
    param([byte[]]$A, [byte[]]$B)
    if ($null -eq $A -or $null -eq $B) { return $false }
    if ($A.Length -ne $B.Length) { return $false }
    for ($i = 0; $i -lt $A.Length; $i++) {
        if ($A[$i] -ne $B[$i]) { return $false }
    }
    return $true
}

# ---------------- 解析 ----------------

function Read-Mis {
    param([string]$Path)

    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt $script:HeaderSize) {
        throw ("文件过短（{0} B < 0x10DC）：{1}" -f $bytes.Length, $Path)
    }

    # 标题：标题区 0x400 内必须出现 NUL
    $titleLen = 0
    while ($titleLen -lt 0x400 -and $bytes[$titleLen] -ne 0) { $titleLen++ }
    if ($titleLen -ge 0x400) { throw "标题未在 0x400 内结束：$Path" }
    $title = $script:Enc.GetString($bytes, 0, $titleLen)

    # 三段文本
    $texts = @{}
    foreach ($sec in @(0x400, 0x800, 0xC00)) {
        $len = 0
        while ($len -lt 0x400 -and $bytes[$sec + $len] -ne 0) { $len++ }
        if ($len -ge 0x400) { throw ("0x{0:X} 文本区未在 0x400 内结束：{1}" -f $sec, $Path) }
        $texts[$sec] = [pscustomobject]@{
            Offset = $sec
            Length = $len
            Text   = $script:Enc.GetString($bytes, $sec, $len)
            Lines  = @(Split-TextLines -Bytes $bytes -Offset $sec -Length $len)
        }
    }

    # 参数区
    $teamId    = [BitConverter]::ToUInt32($bytes, 0x10C4)
    $reserved  = [BitConverter]::ToUInt32($bytes, 0x10C8)
    $cityCount = [BitConverter]::ToUInt32($bytes, 0x10CC)
    $unitCount = [BitConverter]::ToUInt32($bytes, 0x10D0)
    $width     = [BitConverter]::ToUInt32($bytes, 0x10D4)
    $height    = [BitConverter]::ToUInt32($bytes, 0x10D8)

    if ($width -le 0 -or $height -le 0 -or $width -gt 200 -or $height -gt 200) {
        throw ("地图尺寸非法：{0}x{1}（{2}）" -f $width, $height, $Path)
    }
    if ($cityCount -gt 10000 -or $unitCount -gt 10000) { throw "城市/单位数非法：$Path" }

    $cellOffset = $script:HeaderSize
    $cellBytes  = [int64]$width * [int64]$height * 5
    $cityOffset = [int64]$cellOffset + $cellBytes
    $unitOffset = [int64]$cityOffset + [int64]$cityCount * $script:CitySize
    $fileCalc   = [int64]$unitOffset + [int64]$unitCount * $script:UnitSize

    if ($fileCalc -gt $bytes.Length) {
        throw ("尺寸恒等式超出文件：计算 {0} > 实际 {1}（{2}）" -f $fileCalc, $bytes.Length, $Path)
    }

    # 单元格（保留原始字节，供无损重建）
    $cells = New-Object byte[] ([int]$cellBytes)
    [Array]::Copy($bytes, $cellOffset, $cells, 0, [int]$cellBytes)

    # 城市表
    $cities = New-Object System.Collections.ArrayList
    for ($i = 0; $i -lt $cityCount; $i++) {
        $o = [int]($cityOffset + [int64]$i * $script:CitySize)
        $nameLen = 0
        while (($o + $nameLen) -lt $bytes.Length -and $nameLen -lt 64 -and $bytes[$o + $nameLen] -ne 0) { $nameLen++ }
        $name = $script:Enc.GetString($bytes, $o, $nameLen)
        [void]$cities.Add([pscustomobject]@{
            Index  = $i
            Offset = $o
            Name   = $name
            Owner  = [BitConverter]::ToUInt32($bytes, $o + 0x20)
            X      = [BitConverter]::ToUInt32($bytes, $o + 0x24)
            Y      = [BitConverter]::ToUInt32($bytes, $o + 0x28)
            F44    = [BitConverter]::ToUInt32($bytes, $o + 0x44)
            F48    = [BitConverter]::ToUInt32($bytes, $o + 0x48)
            F4C    = [BitConverter]::ToUInt32($bytes, $o + 0x4C)
            F50    = [BitConverter]::ToUInt32($bytes, $o + 0x50)
            F54    = [BitConverter]::ToUInt32($bytes, $o + 0x54)
            F58    = [BitConverter]::ToUInt32($bytes, $o + 0x58)
            F5C    = [BitConverter]::ToUInt32($bytes, $o + 0x5C)
            F60    = [BitConverter]::ToUInt32($bytes, $o + 0x60)
            Raw    = [byte[]]($bytes[$o..($o + $script:CitySize - 1)])
        })
    }

    # 单位表
    $units = New-Object System.Collections.ArrayList
    for ($i = 0; $i -lt $unitCount; $i++) {
        $o = [int]($unitOffset + [int64]$i * $script:UnitSize)
        [void]$units.Add([pscustomobject]@{
            Index  = $i
            Offset = $o
            Group  = [BitConverter]::ToUInt32($bytes, $o + 0x00)
            SlotIn = [BitConverter]::ToUInt32($bytes, $o + 0x04)
            Level  = [BitConverter]::ToUInt32($bytes, $o + 0x08)
            Variant= [BitConverter]::ToUInt32($bytes, $o + 0x0C)
            X      = [BitConverter]::ToUInt32($bytes, $o + 0x10)
            Y      = [BitConverter]::ToUInt32($bytes, $o + 0x14)
            Team   = $bytes[$o + 0x58]
            Raw    = [byte[]]($bytes[$o..($o + $script:UnitSize - 1)])
        })
    }

    # 无损重建（原始字节直拼）
    $rebuilt = New-Object byte[] ([int]$fileCalc)
    [Array]::Copy($bytes, 0, $rebuilt, 0, $script:HeaderSize)
    [Array]::Copy($cells, 0, $rebuilt, $script:HeaderSize, $cells.Length)
    $p = [int]$cityOffset
    foreach ($c in $cities) { [Array]::Copy($c.Raw, 0, $rebuilt, $p, $script:CitySize); $p += $script:CitySize }
    foreach ($u in $units) { [Array]::Copy($u.Raw, 0, $rebuilt, $p, $script:UnitSize); $p += $script:UnitSize }

    # 地形直方图
    $terrain = @{}
    for ($i = 0; $i -lt ($width * $height); $i++) {
        $t = Get-TerrainIndex -B1 $cells[$i * 5 + 1] -B2 $cells[$i * 5 + 2] -B3 $cells[$i * 5 + 3]
        if ($terrain.ContainsKey($t)) { $terrain[$t] = $terrain[$t] + 1 } else { $terrain[$t] = 1 }
    }

    return [pscustomobject]@{
        Path        = (Resolve-Path -LiteralPath $Path).Path
        Name        = (Split-Path -Leaf $Path)
        Bytes       = $bytes
        Size        = $bytes.Length
        Title       = $title
        TextBrief   = $texts[0x400]
        TextWin     = $texts[0x800]
        TextLose    = $texts[0xC00]
        TeamId      = $teamId
        Reserved    = $reserved
        CityCount   = $cityCount
        UnitCount   = $unitCount
        Width       = $width
        Height      = $height
        CellOffset  = $cellOffset
        CityOffset  = $cityOffset
        UnitOffset  = $unitOffset
        FileCalc    = $fileCalc
        Cells       = $cells
        Cities      = @($cities)
        Units       = @($units)
        Terrain     = $terrain
        Rebuilt     = $rebuilt
    }
}

# ---------------- 动作 ----------------

function Invoke-List {
    param([string]$GameDir)
    $files = @(Get-MisFiles -GameDir $GameDir)
    Write-Host ("{0,-34} {1,8} {2,20} {3,3} {4,9} {5,6} {6,6}" -f 'file', 'bytes', 'title', 'A', 'WxH', 'N100', 'N118')
    foreach ($f in $files) {
        $m = Read-Mis -Path $f.FullName
        Write-Host ("{0,-34} {1,8} {2,20} {3,3} {4,9} {5,6} {6,6}" -f $m.Name, $m.Size, $m.Title, $m.TeamId, ("{0}x{1}" -f $m.Width, $m.Height), $m.CityCount, $m.UnitCount)
    }
    Write-Host ("共 {0} 个文件" -f $files.Count)
}

function Invoke-Dump {
    param([string]$MisPath)
    if (-not $MisPath) { throw "dump 需要 -Mis <path>" }
    $m = Read-Mis -Path $MisPath

    Write-Host ("=== {0} ===" -f $m.Name)
    Write-Host ("path      : {0}" -f $m.Path)
    Write-Host ("size      : {0} B（恒等式计算 {1} B，相等={2}）" -f $m.Size, $m.FileCalc, ($m.Size -eq $m.FileCalc))
    Write-Host ("title     : {0}" -f $m.Title)
    Write-Host ("teamId(A) : {0}   保留(0x10C8)={1}" -f $m.TeamId, $m.Reserved)
    Write-Host ("map       : {0} x {1}（{2} 格；网格 0x{3:X}，城市 0x{4:X}，单位 0x{5:X}）" -f $m.Width, $m.Height, ($m.Width * $m.Height), $m.CellOffset, $m.CityOffset, $m.UnitOffset)
    Write-Host ("counts    : 城市 {0} / 单位 {1}" -f $m.CityCount, $m.UnitCount)

    Write-Host ''
    Write-Host '--- 文本 ---'
    foreach ($pair in @(@('简报', $m.TextBrief), @('胜利', $m.TextWin), @('失败', $m.TextLose))) {
        Write-Host ("[{0}] 0x{1:X} len={2} lines={3}" -f $pair[0], $pair[1].Offset, $pair[1].Length, $pair[1].Lines.Count)
        foreach ($line in $pair[1].Lines) { Write-Host ("  | {0}" -f $line) }
    }

    Write-Host ''
    Write-Host '--- 城市表 ---'
    foreach ($c in $m.Cities) {
        Write-Host ("#{0,-2} {1,-10} owner=t{2} xy=({3},{4})  +44={5} +48={6} +4C={7} +50={8} +54={9} +58={10} +5C={11} +60={12}" -f `
            $c.Index, $c.Name, $c.Owner, $c.X, $c.Y, $c.F44, $c.F48, $c.F4C, $c.F50, $c.F54, $c.F58, $c.F5C, $c.F60)
    }

    Write-Host ''
    Write-Host '--- 单位表（摘要）---'
    $teamHist = @{}
    foreach ($u in $m.Units) {
        if ($teamHist.ContainsKey($u.Team)) { $teamHist[$u.Team] = $teamHist[$u.Team] + 1 } else { $teamHist[$u.Team] = 1 }
    }
    Write-Host ("队伍分布：" + (($teamHist.GetEnumerator() | Sort-Object Name | ForEach-Object { 't{0}={1}' -f $_.Key, $_.Value }) -join ' '))
    foreach ($u in @($m.Units | Select-Object -First 8)) {
        Write-Host ("#{0,-3} g={1} u={2} lv-1={3} var={4} xy=({5},{6}) team={7}" -f $u.Index, $u.Group, $u.SlotIn, $u.Level, $u.Variant, $u.X, $u.Y, $u.Team)
    }
    if ($m.UnitCount -gt 8) { Write-Host ('… 共 {0} 条' -f $m.UnitCount) }

    Write-Host ''
    Write-Host '--- 地形直方图（FUN_0041D2F0 解码）---'
    $parts = @()
    foreach ($k in ($m.Terrain.Keys | Sort-Object)) {
        $name = if ($k -eq -1) { '不可通行' } else { 'T' + $k }
        $parts += ('{0}={1}' -f $name, $m.Terrain[$k])
    }
    Write-Host ($parts -join ' ')
}

function Invoke-Verify {
    param([string]$GameDir)
    $files = @(Get-MisFiles -GameDir $GameDir)
    if ($files.Count -eq 0) { throw "未找到 .mis 文件（$GameDir）" }

    $fail = 0
    $sumCells = 0; $sumCities = 0; $sumUnits = 0
    foreach ($f in $files) {
        $problems = New-Object System.Collections.ArrayList
        $m = $null
        try {
            $m = Read-Mis -Path $f.FullName
            if ($m.Size -ne $m.FileCalc) { [void]$problems.Add('尺寸恒等式不成立') }
            if (-not (Test-BytesEqual -A $m.Bytes -B $m.Rebuilt)) {
                [void]$problems.Add('解析→重建不一致')
            }
            foreach ($c in $m.Cities) {
                if ($c.X -ge $m.Width -or $c.Y -ge $m.Height) { [void]$problems.Add(('城市#{0} 坐标越界' -f $c.Index)); break }
                if ($c.Owner -gt 6) { [void]$problems.Add(('城市#{0} owner={1} 越界' -f $c.Index, $c.Owner)); break }
            }
            foreach ($u in $m.Units) {
                if ($u.X -ge $m.Width -or $u.Y -ge $m.Height) { [void]$problems.Add(('单位#{0} 坐标越界' -f $u.Index)); break }
                if ($u.Level -gt 9 -or $u.Variant -gt 4) { [void]$problems.Add(('单位#{0} 等级/变体越界' -f $u.Index)); break }
            }
            $sumCells += ($m.Width * $m.Height); $sumCities += $m.CityCount; $sumUnits += $m.UnitCount
        } catch {
            [void]$problems.Add($_.Exception.Message)
        }

        if ($problems.Count -eq 0) {
            Write-Host ("PASS {0}  ({1} B)" -f $m.Name, $m.Size)
        } else {
            $fail++
            Write-Host ("FAIL {0}  -> {1}" -f $f.Name, ($problems -join '；'))
        }
    }
    Write-Host ''
    Write-Host ("files={0}  cells={1}  cities={2}  units={3}  failures={4}" -f $files.Count, $sumCells, $sumCities, $sumUnits, $fail)
    if ($fail -eq 0) {
        Write-Host ("结果: ALL PASS（{0} 个文件；结构 + 恒等式 + 解析→重建逐字节一致）" -f $files.Count)
        exit 0
    } else {
        Write-Host ("结果: {0} 个文件未通过" -f $fail)
        exit 1
    }
}

function Invoke-ExportCsv {
    param([string]$GameDir, [string]$OutPrefix)
    if (-not $OutPrefix) { $OutPrefix = Join-Path $script:RepoRoot 'tmp\mis' }
    $outDir = Split-Path -Parent $OutPrefix
    if ($outDir -and -not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

    $cityRows = New-Object System.Collections.ArrayList
    $unitRows = New-Object System.Collections.ArrayList
    foreach ($f in (Get-MisFiles -GameDir $GameDir)) {
        $m = Read-Mis -Path $f.FullName
        foreach ($c in $m.Cities) {
            [void]$cityRows.Add([pscustomobject]@{
                File = $m.Name; Index = $c.Index; Name = $c.Name; Owner = $c.Owner; X = $c.X; Y = $c.Y;
                F44 = $c.F44; F48 = $c.F48; F4C = $c.F4C; F50 = $c.F50; F54 = $c.F54; F58 = $c.F58; F5C = $c.F5C; F60 = $c.F60
            })
        }
        foreach ($u in $m.Units) {
            [void]$unitRows.Add([pscustomobject]@{
                File = $m.Name; Index = $u.Index; Group = $u.Group; SlotIn = $u.SlotIn; LevelMinus1 = $u.Level;
                Variant = $u.Variant; X = $u.X; Y = $u.Y; Team = $u.Team
            })
        }
    }

    $cityCsv = "$OutPrefix-cities.csv"
    $unitCsv = "$OutPrefix-units.csv"
    $cityRows | Export-Csv -LiteralPath $cityCsv -NoTypeInformation -Encoding UTF8
    $unitRows | Export-Csv -LiteralPath $unitCsv -NoTypeInformation -Encoding UTF8
    Write-Host ("导出城市 {0} 行 -> {1}" -f $cityRows.Count, $cityCsv)
    Write-Host ("导出单位 {0} 行 -> {1}" -f $unitRows.Count, $unitCsv)
}

# ---------------- 主流程 ----------------

$gameDir = Resolve-GameDir -Given $Dir
switch ($Action) {
    'list'       { Invoke-List -GameDir $gameDir }
    'dump'       { Invoke-Dump -MisPath $Mis }
    'verify'     { Invoke-Verify -GameDir $gameDir }
    'export-csv' { Invoke-ExportCsv -GameDir $gameDir -OutPrefix $Out }
}