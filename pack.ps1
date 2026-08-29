# 本地一键打包：版本计数 +1（version/buildcount.txt），发布 PC(win-x64) + APK(android-arm64)，两端同号。
# 用法：powershell -ExecutionPolicy Bypass -File pack.ps1   （或 ./pack.ps1）
# 可选：-NoIncrement  CI/连续打包时跳过 +1（保留当前计数）。
param([switch]$NoIncrement)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$countFile = Join-Path $root 'version\buildcount.txt'

# 版本计数 +1（默认）；计数按年重置（当年构建次数，点4）。版本文件：buildcount.txt(计数) + buildyear.txt(上次构建年)
$yearFile = Join-Path $root 'version\buildyear.txt'
$year = [int](Get-Date -Format yyyy)
$ver = ''
if (-not $NoIncrement) {
    $count = [int]((Get-Content $countFile -Raw).Trim())
    $lastYear = if (Test-Path $yearFile) { [int](Get-Content $yearFile -Raw).Trim() } else { 0 }
    if ($lastYear -ne $year) { $count = 1 } else { $count++ }      # 跨年重置为 1（点4）
    Set-Content -Path $countFile -Value $count -NoNewline -Encoding utf8
    Set-Content -Path $yearFile -Value $year -NoNewline -Encoding utf8
}
$count = [int]((Get-Content $countFile -Raw).Trim())
$ver = "1.$year.$count"
Write-Host "==== 打包版本 $ver ===="

# NativeAOT(vswhere) 需要 Visual Studio Installer 目录在 PATH
$env:PATH = "$env:PATH;C:\Program Files (x86)\Microsoft Visual Studio\Installer"

Push-Location $root
try {
    Write-Host "---- [1/2] PC (win-x64 NativeAOT) ----"
    dotnet publish (Join-Path $root 'src\MusicPlayer.Desktop\MusicPlayer.Desktop.csproj') -c Release -r win-x64 --self-contained true

    Write-Host "---- [2/2] Android (android-arm64) ----"
    $androidArgs = @()
    if ($env:MP_ACCEPT_ANDROID_LICENSES -eq '1') { $androidArgs += '-p:AcceptAndroidSDKLicenses=true' }
    dotnet publish (Join-Path $root 'src\MusicPlayer.Android\MusicPlayer.Android.csproj') -c Release -f net10.0-android -r android-arm64 @androidArgs
}
finally {
    Pop-Location
}

Write-Host "==== 完成 $ver ===="
Write-Host "   PC : $root\src\MusicPlayer.Desktop\bin\Release\net10.0-windows\win-x64\publish\MusicPlayer.exe"
Write-Host "   APK: $root\src\MusicPlayer.Android\bin\Release\net10.0-android\android-arm64\com.musicplayer.app-Signed.apk"
Write-Host "   计数已 +1 (已写回 version/buildcount.txt)；CI 记得 commit 该文件。"
