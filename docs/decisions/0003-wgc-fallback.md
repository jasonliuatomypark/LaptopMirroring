# ADR 0003：Windows.Graphics.Capture 備案與自動切換

- 狀態：**採用**（PM 確認，2026-12-08：DDA 優先、WGC 備案）
- 關聯：ADR 0001 的附帶條件（要完成 WGC 備案）、ADR 0002

## 背景
DXGI Desktop Duplication（DDA）要求 D3D 裝置建在驅動來源螢幕的 GPU 上。混合顯卡筆電會出現 `DXGI_ERROR_UNSUPPORTED`，
跨 GPU 時則會出現 `E_INVALIDARG`，這時 DDA 無法使用。

## 決定
1. 新增 `WgcCaptureSource`（Windows.Graphics.Capture，由 DWM 供應畫面，不受 GPU 歸屬限制）。
2. `CaptureSourceFactory` 先試 DDA；拋出 `CaptureUnavailableException` 時改用 WGC。若 WGC 也失敗，錯誤訊息會同時帶上兩邊的原因。
3. 來源和切換原因寫進 `app.log` 與〔複製診斷資訊〕。
4. 黃色擷取框：系統為 Win11 / 20348 以上時，先 `GraphicsCaptureAccess.RequestAccessAsync(Borderless)`，再設定 `IsBorderRequired=false`；
   版本不支援或權限被拒時，把原因記進 log。
5. 隱藏參數 `--capture auto|dda|wgc`，用來強制指定來源（測試用）。
6. 專案 TFM 改為 `net8.0-windows10.0.22621.0`，`SupportedOSPlatformVersion=10.0.18362.0`（1903），以便直接使用 CsWinRT 投影；
   `Directory.Build.props` 固定 `WindowsSdkPackageVersion=10.0.22621.57`，因為 Vortice 需要 WinRT.Runtime 2.1 以上。

## 為什麼仍然以 DDA 為優先
在開發機上，WGC 的端到端延遲其實比較低（見 E3 報告），但 DDA 有以下特性：
- 能分辨受保護內容（ProtectedContentMasked）；
- 游標以獨立圖層更新，不必等整張畫面；
- 在 Win10 上沒有黃框問題。
WGC 則有黃框問題，Win10 上也拿不到 Borderless。因此維持 DDA 優先、WGC 備案；之後如果實機資料顯示 WGC 在主流筆電上更好，再調整預設。

## 後果
- 單一 exe 約 79MB（多了 Windows SDK 投影，原本約 71MB）。
- WGC 的游標由 WGC 直接畫進畫面，渲染端不另外疊游標。
