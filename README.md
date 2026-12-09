# 讀稿機鏡像（LaptopMirroring）

Windows 筆電專用工具：把筆電的整個桌面畫面即時水平翻轉，輸出到讀稿機（teleprompter）螢幕。不論開啟什麼軟體都能翻轉。

- 版本：0.9.2（發佈候選版）
- 平台：Windows 10 1903 以後／Windows 11，x64 與 ARM64（Snapdragon）各有原生版本
- 使用者文件：[docs/USER-GUIDE.md](docs/USER-GUIDE.md)、[RELEASE-NOTES.md](RELEASE-NOTES.md)

## 運作方式

```
來源螢幕（筆電）──擷取──▶ GPU 紋理 ──翻轉 UV＋縮放／對齊──▶ 讀稿機上的全螢幕輸出視窗
                DXGI Desktop Duplication              Direct3D 11（flip-model swap chain）
                （失敗時改用 Windows.Graphics.Capture）
```

- 擷取與渲染都在 GPU 上完成，不經過 CPU 複製。60Hz 下，從畫面更新到讀稿機顯示約 33ms（2 個 vblank）。
- 每個讀稿機刷新週期最多送出一次（PresentPacer），來源比讀稿機快時合併畫面，避免延遲累積。
- 輸出視窗設定 `WDA_EXCLUDEFROMCAPTURE`，所以「原地翻轉」（來源 = 讀稿機上的 PowerPoint 放映）不會出現鏡中鏡。
- 重要決策記錄在 [docs/decisions/](docs/decisions/)：技術選型（0001）、WGC 備案（0003）、同步顯示與 PowerPoint（0004）、游標限制（0005）等。

## 建置需求

- Windows 10/11
- .NET 8 SDK（8.0.4xx 以上）
- 不需要 Visual Studio。著色器已預先編譯成 DXBC 嵌入 Core（`src/LaptopMirroring.Core/Rendering/Shaders/*.cso`），執行時不需要 d3dcompiler。

## 常用指令

```powershell
# 建置與測試
dotnet build -c Release
dotnet test -c Release

# 執行（開發用）
dotnet run --project src/LaptopMirroring.App -c Release

# 發佈單一 exe（self-contained）
dotnet publish src/LaptopMirroring.App -c Release -r win-x64   --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish/LaptopMirroring
dotnet publish src/LaptopMirroring.App -c Release -r win-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish/LaptopMirroring-arm64

# 產出發佈包 release/LaptopMirroring-<版本>-x64.zip、-arm64.zip（測試 → 兩種架構 publish → 打包）
powershell -ExecutionPolicy Bypass -File tools/release.ps1
powershell -ExecutionPolicy Bypass -File tools/release.ps1 -SkipTests -SkipPublish   # 只重新打包

# 延遲量測（需要第二個螢幕，量測期間不要操作電腦）
powershell -ExecutionPolicy Bypass -File tools/bench-60hz.ps1
```

- 版本號只在 `Directory.Build.props` 的 `<Version>` 修改一次，所有組件、exe 檔案內容和「關於」頁都會跟著更新。
- 更新著色器：修改 `MirrorRenderer.Hlsl` 後，執行 `UPDATE_SHADERS=1 dotnet test`，就會重新產生 `.cso`。

### 隱藏參數（測試、走查用）

| 參數 | 用途 |
|---|---|
| `--tray` | 啟動時不顯示主視窗（開機自動啟動加上「縮到系統匣」時使用） |
| `--capture auto\|dda\|wgc` | 強制指定擷取方式 |
| `--simulate-clone` | 模擬讀稿機是「同步顯示」 |
| `--simulate-ui <狀態>` | 只切換畫面，不開始鏡像：`noteleprompter`、`capture`、`outlost`、`unknown`、`hotkey`、`mirroring`、`ppt`、`inplace`、`pptdialog`、`pptdialog-na` |

### 執行時檔案

- 設定：`%APPDATA%\LaptopMirroring\settings.json`
- 記錄：`%LOCALAPPDATA%\LaptopMirroring\app.log`（每次啟動時覆寫）
- 開機自動啟動：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名稱 `LaptopMirroring`

## 目錄結構

```
LaptopMirroring.sln
Directory.Build.props        版本號、Windows SDK 投影版本
src/
  LaptopMirroring.Core/      擷取、渲染、顯示器列舉、設定、游標限制等（不依賴 UI，可單元測試）
    Capture/                 DDA、WGC 擷取來源與自動切換
    Rendering/               D3D11 渲染、翻轉與縮放數學、預先編譯的著色器
    Mirroring/               MirrorSession（擷取 → 渲染迴圈）、送出節流、PowerPoint 放映偵測
    Displays/                顯示器列舉、EDID 識別、同步顯示偵測與切換
    Input/                   游標限制（ClipCursor＋前景切換監看）
    Startup/                 開機自動啟動
    Presentation/            狀態文案（主視窗、系統匣）
    Settings/  Hotkeys/  Diagnostics/  Native/
  LaptopMirroring.App/       WPF（WPF-UI）介面：主視窗、設定、對話框、系統匣
  MirrorSpike/               早期技術驗證與環境診斷工具
tests/
  LaptopMirroring.Tests/     xUnit 單元測試
  MirrorSpike.Tests/
tools/
  CaptureBench/              端到端延遲量測（時間碼刺激視窗）
  release.ps1                產出發佈包
  bench-60hz.ps1             60Hz 送出節流回歸量測
design/                      介面規格（spec.md）、設計稿、素材
docs/
  PRD.md  STATUS.md  UAT.md  USER-GUIDE.md
  decisions/                 決策記錄（ADR）
  reports/                   各任務報告與截圖
publish/  release/           建置產物（不納入版本控制）
```

開發者：SJ Jason Liu
