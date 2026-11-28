# doc\reverse\evidence\ —— 证据样本

本目录保存《世纪战略》逆向分析用到的**证据样本**，只读。样本来源与哈希见 [`../README.md`](../README.md) §2。

| 文件 | 大小 (B) | SHA-256 | 来源 |
|---|---|---|---|
| `data1.mfm-files.csv` | 27,931 | `8FE327E89B1FD33B5E484CC0BE592D0FA84B268CFBD736C64E63FDFCF687AB91` | `mfm-tool.ps1 -Action list -Csv`：原版 `data1.mfm` 全部 658 个成员的 `path,off,len` 清单（含 3 个目录下的 658 个文件） |
| `Cursor.bmp` | 216,248 | `EECB8338E51549AFB8C62730C97CE8371CF4E635114C824863AE254F744CA8A2` | 从原版 `data1.mfm` 的 `/SystemPak/Cursor.pak`（53,591 B 成员）按「24 字节头 + RLE」解压得到的标准 BMP：328×656、8bpp、索引色、未压缩（`bfOffBits=1078`） |

## 复现方式

```powershell
# CSV 清单
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action list `
  -Mfm out\game\data1.mfm -Csv out\tmp\data1-files.csv

# BMP 样本
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mfm-tool.ps1 -Action extract `
  -Mfm out\game\data1.mfm -Path /SystemPak/Cursor.pak -File cursor.bmp
# 期望：53,591 B 成员 -> 216,248 B BMP，SHA-256 = EECB8338…CA8A2
```

## 不放在这里的东西

- **原版 `data1.mfm`**（56,337,307 B）和**改写容器**（`data1.mod.mfm` / `data1.replace-test.mfm`，各 56,326,969 B）：属游戏本体 / 派生物，放 `out\game\`、`out\mfm\`，`.gitignore` 忽略。
- 后续逆向新产出的样本：新增文件并在这里登记哈希；不要覆盖已有样本。
