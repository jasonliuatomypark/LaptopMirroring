# ADR 0001 — 技術選型

- 狀態：**採用**（PM 定案，2026-12-08，依 E1 Spike 結果；附帶條件：須完成 WGC 備案以涵蓋混合顯卡筆電）
- 決策：C# / .NET 8 + WPF 介面；擷取用 DXGI Desktop Duplication，Direct3D11 以翻轉的貼圖座標渲染到輸出螢幕上的無邊框全螢幕視窗。函式庫建議 Vortice.Windows。

## 理由
- 系統層級擷取整個桌面，跟前景是哪個軟體無關，符合「不論開啟任何軟體」。
- 全程 GPU 處理（擷取 → 貼圖 → 翻轉渲染），延遲低。
- Windows 內建 Magnification API 的全螢幕轉換不支援鏡像，所以不採用。
- 電腦上已安裝 .NET 8 SDK，WPF 開發系統匣、設定介面都很快。

## 風險 / 待驗證
- 游標要自己畫（Desktop Duplication 會另外回傳游標形狀與位置）。
- 輸出視窗要設 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`，避免鏡中鏡。
- 混合顯示卡筆電（內顯 + 獨顯）可能出現 DXGI_ERROR_UNSUPPORTED，要準備 Windows.Graphics.Capture 備案。

## Spike 結論草稿（Engineer，2026-12-08，待 PM 定案）

詳見 `docs/reports/Engineer-20261208-E1.md`。

- **建議狀態：採用**。Desktop Duplication → D3D11 翻轉 UV 渲染 → 無邊框全螢幕輸出視窗，在開發機（RTX 4070 Ti SUPER，2560×1440 @59Hz）實測平均 58–59 fps（跑滿刷新率），桌面畫面產生到讀稿機螢幕 vblank 的延遲穩定在 15.5–33ms，p95 約 48ms（暖機期間），符合 R5。
- **函式庫**：Vortice.Windows 3.8.3（Direct3D11、DXGI、D3DCompiler），執行時編譯 HLSL，用系統內建的 d3dcompiler_47.dll，不需要額外的原生 DLL。
- **防鏡中鏡**：`SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` 可用（Win10 2004+）；舊版 Win10 退回 `WDA_MONITOR`（擷取端會看到黑塊）。
- **游標**：DDA 給的游標形狀與位置自己畫，已實作，XOR 反相游標目前是近似處理。
- **混合顯卡**：依 output 找所屬 adapter 建立裝置，並逐一嘗試其他 adapter（已實作）；仍失敗時改用 Windows.Graphics.Capture 備案（未實作，預估 1–2 天）。正式版需要 `ICaptureSource` 抽象介面。
- **UI**：WPF + WPF-UI 4.3.0（已驗證 .NET 8 可建置）。輸出視窗用獨立 HWND + DXGI swap chain，不放進 WPF 視覺樹。
- **待實機驗證**：混合顯卡筆電、讀稿機接在獨顯 HDMI 的跨 GPU 呈現、鎖定/UAC 後恢復、HDR 來源。
