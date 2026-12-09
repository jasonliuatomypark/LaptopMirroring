<#
.SYNOPSIS
  E3.3 補量測：讀稿機 60Hz 時「送出節流」開／關的延遲回歸比較。

.DESCRIPTION
  需要：兩個延伸螢幕、這台電腦約 2 分鐘沒人使用、螢幕保持開啟（PM 協調後執行）。
  流程：建置 CaptureBench → 檢查環境 → 節流／不節流交替各跑 2 次（每次 10 秒）→ 輸出比較表。
  結果寫到 -Out 資料夾（每次的 json 與 log），並印出可直接貼進報告的 Markdown 表格。
  時間碼解碼數為 0 代表桌面沒有更新（例如螢幕省電），該次結果標示「無效」。

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\bench-60hz.ps1
#>
param(
  [int]$Seconds = 10,
  [int]$Rounds = 2,
  [string]$Out = "docs\reports\assets\E3.3-60hz"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# 1. 環境檢查（共用電腦規則：只警告，不結束別人的程序）
$busy = Get-Process -Name LaptopMirroring, POWERPNT, MirrorSpike -ErrorAction SilentlyContinue
if ($busy) {
  Write-Warning ("下列程式正在執行，會干擾量測：" + (($busy | ForEach-Object { "$($_.ProcessName)(PID $($_.Id))" }) -join ", "))
  Write-Warning "請先請對方關閉，再重新執行本腳本。"
  exit 3
}
Add-Type -AssemblyName System.Windows.Forms
$screens = [System.Windows.Forms.Screen]::AllScreens
if ($screens.Count -lt 2) { Write-Warning "只偵測到 $($screens.Count) 個螢幕，需要延伸模式的第二個螢幕。"; exit 2 }

# 2. 建置
dotnet build tools\CaptureBench -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "CaptureBench 建置失敗" }
$bench = Get-ChildItem "tools\CaptureBench\bin\Release" -Recurse -Filter CaptureBench.exe | Select-Object -First 1
New-Item -ItemType Directory -Force $Out | Out-Null

# 3. 交替量測，降低「環境隨時間變化」的影響
$rows = @()
for ($r = 1; $r -le $Rounds; $r++) {
  foreach ($mode in "pacing", "no-pacing") {
    $tag = "$mode-$r"
    $json = Join-Path (Resolve-Path $Out) "$tag.json"
    $log = Join-Path (Resolve-Path $Out) "$tag.log"
    $benchArgs = @("--capture", "dda", "--seconds", $Seconds, "--stats", $json, "--log", $log)
    if ($mode -eq "no-pacing") { $benchArgs += "--no-pacing" }
    Write-Host "量測 $tag ..."
    $p = Start-Process $bench.FullName -ArgumentList $benchArgs -PassThru -Wait
    $j = Get-Content $json -Raw -Encoding UTF8 | ConvertFrom-Json
    $rows += [pscustomobject]@{
      Run = $tag; Pacing = ($mode -eq "pacing"); ExitCode = $p.ExitCode
      Fps = $j.fpsAvg; Coalesced = $j.coalescedPerSecAvg
      Avg = $j.latencyAvgMs; P50 = $j.latencyP50Ms; P95 = $j.latencyP95Ms; Max = $j.latencyMaxMs
      Decoded = $j.timecodeDecoded; Failed = $j.timecodeFailed
      # 時間碼解碼成功率 ≥ 99% 且送出 fps > 30 才算有效（偶爾 1 張撕裂解不出來不影響延遲統計）
      Valid = ($p.ExitCode -eq 0 -and $j.timecodeDecoded -gt 0 -and $j.timecodeDecoded -ge 0.99 * ($j.timecodeDecoded + $j.timecodeFailed) -and $j.fpsAvg -gt 30)
      Error = $j.error
    }
    Start-Sleep 2
  }
}

# 4. 輸出
$rows | Export-Csv (Join-Path $Out "summary.csv") -NoTypeInformation -Encoding UTF8
"| 次 | 節流 | 送出 fps | 每秒合併 | 延遲 平均 | p50 | p95 | 最大 | 時間碼 | 有效 |"
"|---|---|---|---|---|---|---|---|---|---|"
foreach ($x in $rows) {
  "| $($x.Run) | $(if ($x.Pacing) {'開'} else {'關'}) | $($x.Fps) | $($x.Coalesced) | $($x.Avg) ms | $($x.P50) | $($x.P95) | $($x.Max) | $($x.Decoded)/$($x.Decoded + $x.Failed) | $(if ($x.Valid) {'有效'} else {'無效'}) |"
}
$ok = $rows | Where-Object Valid
foreach ($pac in $true, $false) {
  $g = $ok | Where-Object { $_.Pacing -eq $pac }
  if ($g) { "節流$(if ($pac) {'開'} else {'關'})：有效 $(@($g).Count) 次，平均延遲 $([math]::Round(($g | Measure-Object Avg -Average).Average, 2)) ms，p95 平均 $([math]::Round(($g | Measure-Object P95 -Average).Average, 2)) ms" }
}
if (@($ok).Count -lt $rows.Count) { Write-Warning "有 $($rows.Count - @($ok).Count) 次無效（桌面沒更新或出錯）。常見原因是電腦無人操作後自動鎖定：請確認量測期間不會自動鎖定、螢幕開著，再重跑。" }
