# 任務看板（PM 維護）

最後更新：2026-12-09

| 編號 | 任務 | 負責 | 狀態 |
|---|---|---|---|
| T0 | 建立專案環境、herdr 團隊與文件 | PM | ✅ 完成 |
| D1 | 資訊架構 + 線框稿 | Designer | ✅ 完成 |
| E1 | 技術 Spike：擷取 + 水平翻轉輸出原型 | Engineer | ✅ 完成（58.7fps、延遲 15–33ms，ADR 0001 採用） |
| D2 | 高擬真稿 + 系統匣圖示 + App icon + 主題 token | Designer | ✅ 完成 |
| E2 | 正式骨架：主視窗、系統匣、全域熱鍵、設定保存、ICaptureSource | Engineer | ✅ 完成（34/34 測試，ADR 0002 採用） |
| U1 | 實機驗收：docs/UAT.md（A–E 共 22 項） | 使用者 | 🔄 進行中（v0.9.0 PPT 放映未翻轉 → v0.9.1 修正，使用者本機實測 PPT 正常） |
| E4.1 | PowerPoint 放映自動原地翻轉（設定開關，預設開） | Engineer | ✅ 完成（v0.9.1，使用者實測通過） |
| D4.1 | 自動原地翻轉文案＋使用說明更新 | Designer | ✅ 完成 |
| E4.2 | 加上開發者標示（SJ Jason Liu） | Engineer | ✅ 完成（v0.9.2） |
| E3 | Windows.Graphics.Capture 備案（混合顯卡）＋自動切換 | Engineer | ✅ 完成（ADR 0003 採用）|
| E3.1 | ARM64 原生版本 + 實機 log 延遲分析 | Engineer | ✅ 完成 |
| D3 | E2 實作畫面視覺走查 + spec 同步 | Designer | ✅ 完成（必修 3、建議 6）|
| E3.2 | 同步顯示偵測與引導（Win+P 延伸）＋ PPT 放映情境處理 | Engineer | ✅ 完成（ADR 0004 採用，含 PPT 原地翻轉） |
| D4 | 走查同步顯示卡、PPT 提示列與對話框 | Designer | ✅ 完成 |
| E3.3 | 送出頻率限制在讀稿機更新率＋合併游標更新（延遲改善方案 4） | Engineer | ✅ 完成（60Hz：節流開 17ms 對關 34ms，無回歸） |
| E2.1 | 修正 D3 + D4 走查項目（各必修 3、建議 6） | Engineer | ✅ 完成 |
| D5 | E2.1 驗收走查（--simulate-ui） | Designer | ✅ 通過 |
| E4 | 游標限制（ClipCursor + 看門狗） | Engineer | ✅ 完成（ADR 0005 採用） |
| D6 | 走查滑鼠限制開關＋撰寫使用說明 docs/USER-GUIDE.md | Designer | ✅ 完成（E5 後補充說明） |
| E5 | 設定頁其餘項目：縮放／對齊（R9）、開機啟動＋縮到系統匣（R8） | Engineer | ✅ 完成 |
| D7 | 走查 E5 設定頁＋使用說明補充 R8/R9 | Designer | ✅ 完成（使用說明定稿） |
| E6 | 發佈候選版 v0.9.0（x64/ARM64 zip、RELEASE-NOTES、README） | Engineer | ✅ 完成（v0.9.0 已打包） |

## 已確認事項
- Q1：讀稿機為外接螢幕＋延伸模式（使用者確認）
- Q2：筆電本身畫面維持正常（使用者確認）
- 預設快捷鍵 Ctrl+Alt+Shift+M（PM 決定：Ctrl+Alt+M 會攔截 Word/PPT 的插入註解）
- 啟動時縮到系統匣（預設關）、游標限制（預設開）（PM 決定）
- 鏡像中狀態列不顯示 fps（PM 決定：畫面靜止時 fps 趨近 0，容易被誤會成卡住）
