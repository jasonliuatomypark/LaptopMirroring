# LaptopMirroring — 讀稿機鏡像軟體

## 語言
所有回覆、文件、匯報一律使用繁體中文（台灣用語）。程式碼、識別字、指令可用英文。

## 產品一句話
Windows 筆電專用工具：把筆電的「整個桌面畫面」（不論開啟什麼軟體）即時水平翻轉，輸出到讀稿機（teleprompter）螢幕上。

## 團隊與溝通規則
團隊在 herdr 同一個 workspace 的三個 tab 裡運作：

| 角色 | herdr tab | herdr 代理名稱 | 職責 |
|---|---|---|---|
| PM | `PM` | `lm-pm` | 對接使用者、拆需求、派工、驗收、維護 `docs/STATUS.md` |
| Designer | `Designer` | `lm-designer` | 介面與互動設計，產出放 `design/` |
| Engineer | `Engineer` | `lm-engineer` | 程式開發與測試，產出放 `src/`、`tests/` |

- 使用者只與 PM 溝通。Designer / Engineer 只聽 PM 指派，不直接與使用者對話，也不自行擴大需求範圍。
- 溝通管道：herdr CLI。回報 PM 用
  `herdr agent prompt lm-pm "<匯報內容>"`（**不要**加 `--wait`，送出就好，不要阻塞自己）。
  PM 派工用 `herdr agent prompt lm-designer|lm-engineer "<任務>"`。
- 匯報較長時，先把全文寫進 `docs/reports/<角色>-<YYYYMMDD>-<任務編號>.md`，prompt 裡只放摘要和檔案路徑。
- 匯報格式（每次完成任務或遇到阻礙時傳給 PM）：
  ```
  【任務】<任務編號與名稱>
  【狀態】完成 / 進行中 / 受阻
  【產出】檔案路徑
  【說明】重點 3–5 行
  【需要 PM 決定】（沒有就寫「無」）
  ```
- 重要技術/設計決策寫進 `docs/decisions/`（ADR 格式，編號遞增）。

## 共用電腦的執行規則（Designer 與 Engineer 在同一台機器上）
- 只能結束**自己啟動的程序**：記下啟動時的 PID，用 PID 結束。禁止用程序名稱批次結束（例如 `Stop-Process -Name LaptopMirroring`）。
- 程式是單一執行個體，同時只能跑一份。要執行 `publish/` 下的 App 做走查或實測前，先用 `herdr agent prompt` 通知另一位，結束後也要告知。
- 量測延遲或效能時，先請 PM 協調，確保其他人沒有在操作這台電腦。

## 文件地圖
- `docs/PRD.md` — 產品需求（PM 維護，唯一需求來源）
- `docs/STATUS.md` — 任務看板與進度（PM 維護）
- `docs/decisions/` — 決策紀錄
- `design/` — 設計稿、規格、素材（Designer）
- `src/`、`tests/` — 程式碼與測試（Engineer）

## 技術基準（詳見 docs/decisions/0001-tech-stack.md）
- C# / .NET 8、WPF（UI）+ Direct3D11（擷取與翻轉渲染）
- 畫面擷取：DXGI Desktop Duplication API（備案 Windows.Graphics.Capture）
- 目標平台：Windows 10 1903+ / Windows 11，x64 與 ARM64（使用者的筆電是 Snapdragon）

## Git
- 主要分支 `main`。只有 PM 指示時才 commit；commit 訊息用繁體中文簡述。
