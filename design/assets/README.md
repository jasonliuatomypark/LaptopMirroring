# design/assets — 素材清單（D2）

| 路徑 | 內容 | 用法 |
|---|---|---|
| `tray/light/tray-{state}.ico` | **淺色工作列**用（深色圖示），每個 .ico 內含 16/20/24/32 px | Windows 依 DPI 自動挑尺寸：100%→16、125%→20、150%→24、200%→32 |
| `tray/dark/tray-{state}.ico` | **深色工作列**用（白色圖示） | 讀登錄值 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\SystemUsesLightTheme`（1＝淺色工作列）決定用哪一組，變更時（`WM_SETTINGCHANGE`）重新套用 |
| `tray/*/tray-{state}-{size}.png` | 同上的單張 PNG，方便檢視或給不吃 .ico 的 API | — |
| `app/AppIcon.ico` | App icon，內含 16/20/24/32/40/48/64/256 | csproj `<ApplicationIcon>`、視窗圖示 |
| `app/AppIcon-{size}.png` | 單張 PNG（標題列用 32 縮到 16 顯示即可） | `ui:TitleBar.Icon` |
| `app/AppIcon.svg` | 向量原稿（大尺寸、安裝程式、說明文件用） | ≤40px 請用 PNG/ICO 的像素對齊版 |
| `xaml/AppStyles.xaml` | 狀態卡、主按鈕、Keycap、示意圖等樣式，全用 WPF-UI DynamicResource | 合併進 App.xaml |
| `xaml/MainWindow.sample.xaml` | 主視窗 W1 版面範例，已編譯並實際執行驗證 | 複製後改成 Binding |
| `src/make_icons.py` | 圖示產生腳本（Pillow） | 修改顏色/造型後重跑：`python design/assets/src/make_icons.py` |

`{state}`：`idle`（就緒）、`mirroring`（鏡像中，綠點）、`warning`（未接讀稿機，黃三角）、`error`（錯誤，紅叉）。
