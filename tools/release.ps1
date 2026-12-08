<#
.SYNOPSIS
  產出發佈包：release/LaptopMirroring-<版本>-x64.zip、-arm64.zip。

.DESCRIPTION
  1. 從 Directory.Build.props 讀版本號。
  2. 測試（可用 -SkipTests 略過）。
  3. 兩種架構各自 publish 成單一 exe（self-contained）。
  4. 打包：exe、RELEASE-NOTES.md、docs/USER-GUIDE.md，以及使用說明裡用相對路徑引用的圖片（保留目錄結構，圖片才顯示得出來）。

  publish/ 可能正被其他人執行（共用電腦規則）：exe 被鎖住時會停止並提示，不會強制結束任何程序。

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\release.ps1
  powershell -ExecutionPolicy Bypass -File tools\release.ps1 -SkipTests -SkipPublish   # 只重新打包（例如使用說明更新後）
#>
param([switch]$SkipTests, [switch]$SkipPublish)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

[xml]$props = Get-Content (Join-Path $root "Directory.Build.props") -Encoding UTF8
$version = ($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not $version) { throw "Directory.Build.props 找不到 <Version>" }
Write-Host "版本 $version"

if (-not $SkipTests) {
  dotnet test -c Release --nologo
  if ($LASTEXITCODE -ne 0) { throw "測試失敗，停止發佈" }
}

$targets = @(
  @{ Rid = "win-x64";   Arch = "x64";   Out = "publish\LaptopMirroring" },
  @{ Rid = "win-arm64"; Arch = "arm64"; Out = "publish\LaptopMirroring-arm64" }
)

if (-not $SkipPublish) {
  foreach ($t in $targets) {
    $exe = Join-Path $root "$($t.Out)\LaptopMirroring.exe"
    if (Test-Path $exe) {
      try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Dispose() }
      catch { throw "$exe 正在執行（可能是其他人在測試）。請等對方結束後再發佈；本腳本不會結束別人的程序。" }
    }
    dotnet publish src\LaptopMirroring.App -c Release -r $t.Rid --self-contained true `
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
      -o $t.Out --nologo
    if ($LASTEXITCODE -ne 0) { throw "publish $($t.Rid) 失敗" }
  }
}

# 使用說明引用的圖片（src="..." 或 ](...)，只收相對路徑）
$guide = Join-Path $root "docs\USER-GUIDE.md"
$guideText = Get-Content $guide -Raw -Encoding UTF8
$images = [regex]::Matches($guideText, '(?:src="|\]\()(?!https?:)([^")]+\.(?:png|jpg|jpeg|gif|svg))') |
  ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force (Join-Path $root "release") | Out-Null

foreach ($t in $targets) {
  $name = "LaptopMirroring-$version-$($t.Arch)"
  $zip = Join-Path $root "release\$name.zip"
  if (Test-Path $zip) { Remove-Item $zip }
  $files = [ordered]@{
    "$name/LaptopMirroring.exe" = Join-Path $root "$($t.Out)\LaptopMirroring.exe"
    "$name/RELEASE-NOTES.md"    = Join-Path $root "RELEASE-NOTES.md"
    "$name/docs/USER-GUIDE.md"  = $guide
  }
  foreach ($img in $images) {
    $src = Join-Path (Split-Path $guide) ($img -replace '/', '\')
    if (-not (Test-Path $src)) { throw "使用說明引用的圖片不存在：$img" }
    $files["$name/docs/$img"] = $src
  }
  # 用 ZipArchive 直接寫入，項目名稱一律用 / 分隔（PowerShell 5.1 的 Compress-Archive 會寫成 \）
  $fs = [IO.File]::Open($zip, 'CreateNew')
  $archive = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
  try {
    foreach ($e in $files.GetEnumerator()) {
      if (-not (Test-Path $e.Value)) { throw "找不到 $($e.Value)" }
      [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $e.Value, $e.Key, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
  } finally { $archive.Dispose(); $fs.Dispose() }
  $mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
  Write-Host "產出 release\$name.zip（$mb MB，$($files.Count) 個檔案）"
}
