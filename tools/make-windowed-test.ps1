# ============================================================
#  make-windowed-test.ps1
#  生成「强制窗口模式」的只读测试副本（P1 实验用）：
#    复制 out\game\Tgs.exe -> out\p1\Tgs-windowed-test.exe
#    把 VA 0x43C48A 的 JZ(0x74) 改成 JNZ(0x75) —— 运行期强制走
#    DDSCL_NORMAL(8) 窗口分支，跳过 SetDisplayMode。
#  原版 Tgs.exe 不会被修改；补丁前校验源哈希与目标字节。
# ============================================================
[CmdletBinding()]
param(
  [string]$GameDir = '',
  [string]$OutFile = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $GameDir) { $GameDir = Join-Path $root 'out\game' }
if (-not $OutFile) { $OutFile = Join-Path $root 'out\p1\Tgs-windowed-test.exe' }

$src = Join-Path $GameDir 'Tgs.exe'
$expectedSrcHash = '79A7603788438D8AABCF3E1922F319EA00A1D86E80F077DCCFB346A3822B309F'
$patchOffset = 0x3C48A          # VA 0x43C48A - ImageBase 0x400000
$oldByte = 0x74                 # JZ
$newByte = 0x75                 # JNZ

if (-not (Test-Path $src)) { throw "source not found: $src" }
$srcHash = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
if ($srcHash -ne $expectedSrcHash) { throw "source hash mismatch: $srcHash (expected $expectedSrcHash)" }
$outDir = Split-Path -Parent $OutFile
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

Copy-Item -LiteralPath $src -Destination $OutFile -Force
$bytes = [IO.File]::ReadAllBytes($OutFile)
if ($bytes[$patchOffset] -ne $oldByte) {
  throw ("unexpected byte at offset 0x{0:X}: 0x{1:X2} (expected 0x{2:X2})" -f $patchOffset, $bytes[$patchOffset], $oldByte)
}
$bytes[$patchOffset] = $newByte
[IO.File]::WriteAllBytes($OutFile, $bytes)

$outHash = (Get-FileHash -LiteralPath $OutFile -Algorithm SHA256).Hash
Write-Host ("source : {0}" -f $src)
Write-Host ("output : {0}" -f $OutFile)
Write-Host ("patch  : file offset 0x{0:X} (VA 0x{1:X}): 0x{2:X2} -> 0x{3:X2}  [JZ -> JNZ]" -f $patchOffset, ($patchOffset + 0x400000), $oldByte, $newByte)
Write-Host ("sha256 : {0}" -f $outHash)
Write-Host "原版 Tgs.exe 未被修改。"
