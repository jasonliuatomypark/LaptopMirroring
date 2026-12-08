# ADR 0002 — App 架構（E2 正式骨架）

- 狀態：**採用**（PM 確認，2026-12-08）
- 相關：ADR 0001（技術選型）、`design/spec.md`、`design/tokens.md`、`docs/reports/Engineer-20261208-E2.md`

## 決策

### 1. 專案切分
| 專案 | 內容 |
|---|---|
| `src/LaptopMirroring.Core` | 不依賴 UI 框架：擷取（`ICaptureSource`）、渲染、鏡像工作階段、螢幕列舉（EDID）、設定、熱鍵註冊、狀態文案 |
| `src/LaptopMirroring.App` | WPF + WPF-UI 4.3.0：主視窗、設定視窗、系統匣、識別浮層、`AppController`（狀態機） |
| `tests/LaptopMirroring.Tests` | Core 的單元測試 |
| `src/MirrorSpike`、`tests/MirrorSpike.Tests` | E1 Spike，保留當量測工具（`--stimulus --stats`），之後可以移除 |

### 2. 擷取來源抽象介面 `ICaptureSource`
- 渲染端只依賴 `ICaptureSource` 提供的 D3D11 裝置、SRV、游標狀態。
- 目前的實作是 `DuplicationCaptureSource`（DDA）；E3 的 Windows.Graphics.Capture 實作同一個介面。
- `CaptureSourceFactory` 是切換點：擷取失敗會丟出 `CaptureUnavailableException`，E3 會在這裡改用 WGC。

### 3. 輸出視窗用原生 Win32 HWND，不用 WPF Window
- 每次開始鏡像就建立一條專屬執行緒（`MirrorSession`），在這條執行緒上建立 HWND、擷取來源、swap chain，並自己抽訊息。
- 視窗樣式：`WS_POPUP` + `WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`（不出現在工作列和 Alt+Tab、不搶 PowerPoint 的焦點），擋掉 `WM_CLOSE`（Alt+F4 關不掉），並套用 `WDA_EXCLUDEFROMCAPTURE`。
- 理由：渲染迴圈不受 WPF UI 執行緒影響（例如設定視窗動畫、對話框），延遲穩定；DXGI swap chain 直接綁 HWND 最單純。

### 4. 系統匣：WinForms `NotifyIcon` + WPF-UI 樣式的 WPF `ContextMenu`
- **不採用 `WPF-UI.Tray`**：它的 NotifyIcon 註冊後不會跟著更新圖示，也沒有氣泡通知，而 spec 需要依狀態換 4 種圖示，也需要 W8 通知。
- WinForms `NotifyIcon` 可以隨時換圖示；`ShowBalloonTip` 在 Win10/11 會顯示成系統通知（Toast），不需要另外處理 AppUserModelID 或 WinRT Toast。
- 右鍵選單用 WPF `ContextMenu`（自動套用 WPF-UI 樣式），開啟時對選單視窗呼叫 `SetForegroundWindow`，點選單外面才會自動關閉。
- 圖示用 Designer D2 的 `tray/{light|dark}/tray-{state}.ico`，依登錄值 `SystemUsesLightTheme` 選亮色或暗色組，`UserPreferenceChanged` 時重新套用。

### 5. 全域快捷鍵
- 用 message-only 視窗（`HwndSource`，父視窗 `HWND_MESSAGE`）接收 `WM_HOTKEY`，跟主視窗是否顯示無關。
- 預設 `Ctrl+Alt+Shift+M`（PM 決定）；加 `MOD_NOREPEAT`。
- 設定頁錄製新組合鍵時先暫停全域熱鍵，錄到後**先試註冊，成功才存檔**；失敗就恢復原本的組合鍵並顯示紅字。

### 6. 設定保存與螢幕記憶
- `%APPDATA%\LaptopMirroring\settings.json`。寫入時先寫暫存檔再取代；檔案損毀時改用預設值，並把損毀檔保留成 `.bad`。
- 螢幕識別順序：**DevicePath**（`DisplayConfigGetDeviceInfo`，同一台螢幕接同一個孔時不變）→ **EDID 製造商碼＋產品碼**（同型號有多台時，再用 GDI 名稱或友善名稱區分）→ 最後才用 GDI 名稱（只限沒有 EDID 的螢幕）。
- 存檔時機：手動改選螢幕時，以及按下「開始鏡像」時（等於使用者確認了這組配對）。
- 「內建螢幕」用 `outputTechnology` 判斷（INTERNAL／eDP／UDI embedded）。

### 7. 其他
- 單一執行個體：具名 Mutex，再次啟動時用具名事件把既有主視窗帶到前景。`--tray` 參數會直接縮到系統匣啟動（給之後的開機自動啟動用）。
- 螢幕變更：`SystemEvents.DisplaySettingsChanged`，延遲 400ms 合併多次事件後重新列舉。
- 日誌：`%LOCALAPPDATA%\LaptopMirroring\app.log`（每次啟動覆寫）。
- DPI：app.manifest 宣告 PerMonitorV2；擷取、輸出視窗、識別浮層、之後的 ClipCursor 都用實體像素。
- 主題：啟動時讀 `AppsUseLightTheme` 套用亮色或暗色，視窗用 `SystemThemeWatcher.Watch` 跟隨系統切換。

## 影響
- `UseWPF` 和 `UseWindowsForms` 同時開啟，需要在 csproj 移除 `System.Windows.Forms`、`System.Drawing` 的隱含 using，避免型別衝突（已處理）。
- 單一 exe 約 71MB（self-contained、壓縮）。
