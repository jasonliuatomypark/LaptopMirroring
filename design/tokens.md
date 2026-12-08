# 設計 Token — 色彩與字體（D2）

- 版本：v1.0（高擬真），Designer，2026-12-08
- 對應函式庫：**WPF-UI 4.3.0**。下表的資源名稱都已從 `Wpf.Ui.dll` 4.3.0 內嵌主題字典逐一確認存在。
- 用法原則：**一律用 `{DynamicResource <WPF-UI 資源名>}`**，主題切換（淺色/深色/跟隨系統）時才會自動更新。不要把色碼寫死在 XAML 裡；下表色碼只是讓你核對畫面用的參考值。
- 範例 XAML：`design/assets/xaml/MainWindow.sample.xaml`、`design/assets/xaml/AppStyles.xaml`
- 高擬真稿：`design/mockups/hifi-main.html`、PNG 輸出在 `design/mockups/png/`

---

## 1. 主題設定

```csharp
// App 啟動時：跟隨系統主題與系統強調色
Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme();
Wpf.Ui.Appearance.SystemThemeWatcher.Watch(mainWindow);   // 系統切換深/淺色時自動更新
```

- `App.xaml` 合併 `<ui:ThemesDictionary Theme="Light" />` 與 `<ui:ControlsDictionary />`，再合併本專案的 `AppStyles.xaml`。
- 視窗用 `ui:FluentWindow`，`WindowBackdropType="Mica"`、`ExtendsContentIntoTitleBar="True"`，標題列用 `ui:TitleBar`。
- **強調色跟隨系統**（使用者在 Windows 設定選的顏色）。稿件中以 Windows 預設藍示意。

---

## 2. 色彩 Token

### 2.1 基礎（直接用 WPF-UI 資源）

| 用途 | WPF-UI 資源名稱（Brush） | 淺色參考值 | 深色參考值 |
|---|---|---|---|
| 視窗底色（Mica 不可用時的退回色） | `ApplicationBackgroundBrush` | `#F3F3F3` | `#202020` |
| 主要文字 | `TextFillColorPrimaryBrush` | `#E4000000`（≈#1B1B1B） | `#FFFFFF` |
| 次要文字（說明、標籤） | `TextFillColorSecondaryBrush` | `#9E000000`（≈#5F5F5F） | `#C5FFFFFF`（≈#CFCFCF） |
| 第三層文字（快捷鍵提示、頁尾） | `TextFillColorTertiaryBrush` | `#72000000`（≈#8A8A8A） | `#87FFFFFF`（≈#9A9A9A） |
| 停用文字 | `TextFillColorDisabledBrush` | `#5C000000` | `#5DFFFFFF` |
| 卡片底色（狀態卡「就緒」、螢幕示意） | `CardBackgroundFillColorDefaultBrush` | `#B3FFFFFF` | `#0DFFFFFF` |
| 卡片邊框 | `CardStrokeColorDefaultBrush` | `#0F000000` | `#19000000` |
| 控制項底色（ComboBox、次要按鈕） | `ControlFillColorDefaultBrush` | `#B3FFFFFF` | `#0FFFFFFF` |
| 控制項邊框 | `ControlStrokeColorDefaultBrush` | `#0F000000` | `#12FFFFFF` |
| 分隔線（頁尾上緣） | `DividerStrokeColorDefaultBrush` | `#14000000` | `#15FFFFFF` |
| 強調色填滿（主按鈕「開始鏡像」） | `AccentFillColorDefaultBrush` | `#005FB8` | `#60CDFF` |
| 強調色上的文字 | `TextOnAccentFillColorPrimaryBrush` | `#FFFFFF` | `#000000` |
| 強調色文字（連結、示意圖箭頭） | `AccentTextFillColorPrimaryBrush` | `#003E92` | `#99EBFF` |

### 2.2 狀態語意色（狀態卡、示意圖、徽章）

| 狀態 | 圖示/前景 | 背景 | 淺色參考（前景 / 背景） | 深色參考（前景 / 背景） |
|---|---|---|---|---|
| 就緒 | `TextFillColorSecondaryBrush` | `CardBackgroundFillColorDefaultBrush` | #5F5F5F / #FFFFFF(70%) | #CFCFCF / #FFFFFF(5%) |
| 未偵測到讀稿機（警示） | `SystemFillColorCautionBrush` | `SystemFillColorCautionBackgroundBrush` | `#9D5D00` / `#FFF4CE` | `#FCE100` / `#433519` |
| 鏡像中（成功） | `SystemFillColorSuccessBrush` | `SystemFillColorSuccessBackgroundBrush` | `#0F7B0F` / `#DFF6DD` | `#6CCB5F` / `#393D1B` |
| 錯誤 | `SystemFillColorCriticalBrush` | `SystemFillColorCriticalBackgroundBrush` | `#C42B1C` / `#FDE7E9` | `#FF99A4` / `#442726` |

> 狀態卡外框一律用 `CardStrokeColorDefaultBrush`（與 Windows 11 InfoBar 一致），不另外上色框。

### 2.3 本專案語意對照（Engineer 寫樣式時照這張表找資源）

| App 語意名稱 | 用在哪 | 對應 WPF-UI 資源 |
|---|---|---|
| `Status.Ready.Icon` | W1 狀態圖示 | `TextFillColorSecondaryBrush` |
| `Status.Ready.Bg` | W1 狀態卡 | `CardBackgroundFillColorDefaultBrush` |
| `Status.Warning.Icon / Bg` | W2 | `SystemFillColorCautionBrush` / `SystemFillColorCautionBackgroundBrush` |
| `Status.Mirroring.Icon / Bg` | W3 | `SystemFillColorSuccessBrush` / `SystemFillColorSuccessBackgroundBrush` |
| `Status.Error.Icon / Bg` | W4 | `SystemFillColorCriticalBrush` / `SystemFillColorCriticalBackgroundBrush` |
| `Status.Card.Stroke` | 所有狀態卡 | `CardStrokeColorDefaultBrush` |
| `Primary.Start` | 開始鏡像按鈕 | `ui:Button Appearance="Primary"`（自動用 `AccentFillColorDefaultBrush`） |
| `Primary.Stop.Fg / Stroke` | 停止鏡像按鈕（外框樣式） | `SystemFillColorCriticalBrush`（前景與 2px 框），底色 `ControlFillColorDefaultBrush` |
| `Diagram.Monitor.Fill` | 螢幕示意矩形 | `CardBackgroundFillColorDefaultBrush` |
| `Diagram.Monitor.Stroke` | 一般狀態 | `ControlStrokeColorSecondaryBrush`（1.5px） |
| `Diagram.Output.Stroke` | 輸出端（就緒） | `AccentTextFillColorPrimaryBrush`（1.5px 虛線 4,3） |
| `Diagram.Output.Stroke.Live` | 輸出端（鏡像中） | `SystemFillColorSuccessBrush`（2px 實線） |
| `Diagram.Output.Stroke.Off` | 未連接/中斷 | `TextFillColorDisabledBrush`（1.5px 虛線） |
| `Hint.Keycap.Bg / Stroke` | 快捷鍵 Keycap | `ControlFillColorDefaultBrush` / `ControlStrokeColorDefaultBrush`，下緣 2px 用 `ControlStrokeColorSecondaryBrush` |

---

## 3. 字體 Token

- 字型：WPF-UI 預設的 `ContentControlThemeFontFamily`（Segoe UI Variable → Segoe UI）。
- **中文字形**：視窗根元素務必設 `Language="zh-TW"`（或 `xml:lang="zh-TW"`），WPF 的複合字型才會退回到 **Microsoft JhengHei UI**；沒設的話中文可能被配到日文或簡中字形。
- 用 `ui:TextBlock FontTypography="..."` 或直接套樣式 `{StaticResource XxxTextBlockStyle}`：

| App 用途 | FontTypography / 樣式 | 字級 / 字重 / 行高 |
|---|---|---|
| 狀態卡標題（準備就緒、鏡像中…） | `Subtitle` / `SubtitleTextBlockStyle` | 20 / Semibold / 28 |
| 主按鈕文字 | 自訂：FontSize 18、FontWeight SemiBold（無對應內建級距） | 18 / Semibold / 24 |
| 狀態卡說明、欄位標籤、ComboBox 內容 | `Body` / `BodyTextBlockStyle` | 14 / Regular / 20 |
| 欄位標籤強調（選用） | `BodyStrong` / `BodyStrongTextBlockStyle` | 14 / Semibold / 20 |
| 快捷鍵提示、示意圖標籤、標題列文字 | `Caption` / `CaptionTextBlockStyle` | 12 / Regular / 16 |
| 設定頁標題 | `Title` / `TitleTextBlockStyle` | 28 / Semibold / 36 |
| 識別螢幕大號碼 | 自訂 FontSize 120 SemiBold | — |

---

## 4. 形狀與間距

| Token | 值 | WPF-UI 資源 |
|---|---|---|
| 控制項圓角（ComboBox、一般按鈕） | 4 | `ControlCornerRadius` |
| 卡片/主按鈕/浮層圓角 | 8 | `OverlayCornerRadius` |
| 間距級距 | 4 / 8 / 12 / 16 / 24 | （無，直接寫 Thickness） |
| 主視窗左右內距 | 24 | — |
| 區塊間距 | 16（欄位與欄位之間 12） | — |

---

## 5. 圖示（SymbolRegular / SymbolFilled，WPF-UI 內建 Fluent System Icons）

| 位置 | 圖示 |
|---|---|
| 狀態：就緒 | `Record24`（Regular） |
| 狀態：未偵測到讀稿機 | `Warning24`（Filled） |
| 狀態：鏡像中 | `CheckmarkCircle24`（Filled） |
| 狀態：錯誤 | `ErrorCircle24`（Filled） |
| 主按鈕：開始 / 停止 | `Play24`（Filled） / `Stop24`（Filled） |
| 識別螢幕按鈕 | `ScreenSearch20` |
| 翻轉模式（頁尾、示意圖中央） | `FlipHorizontal20` |
| 設定 | `Settings20` |
| 鎖定提示（鏡像中下拉選單） | `LockClosed16` |
| 開啟顯示設定 | `Desktop20` |
| 重試 / 詳細資訊 | `ArrowClockwise20` / `Info20` |
