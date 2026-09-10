# 本地一键打包：版本计数 +1（version/buildcount.txt），发布 PC(win-x64 NativeAOT) + APK(android-arm64)，两端同号，
# 并把两端产物各自打成 zip 归档到根目录 artifacts\<版本>\ 下：
#   artifacts\<版本>\PC.<版本>.zip    （publish 内容，已剔除 *.pdb 符号）
#   artifacts\<版本>\Android.<版本>.zip （仅含 Signed APK）
# 用法：powershell -ExecutionPolicy Bypass -File pack.ps1   （或 ./pack.ps1）
# 可选：
#   -NoIncrement  CI/连续打包时跳过 +1（保留当前计数）。
#   -NoAot        PC 逃生口：改普通 self-contained 发布（关掉 NativeAOT，免 MSVC 工具链，仅快速验证用；默认即 AOT）。
#   -ZipOnly      不重新发布，仅把现有发布产物打成 zip（补归档/重打包用，版本取当前计数）。
param([switch]$NoIncrement, [switch]$NoAot, [switch]$ZipOnly)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$countFile = Join-Path $root 'version\buildcount.txt'

# 版本计数 +1（默认）；计数按年重置（当年构建次数，点4）。-NoIncrement/-ZipOnly 跳过 +1。版本文件：buildcount.txt(计数) + buildyear.txt(上次构建年)
$yearFile = Join-Path $root 'version\buildyear.txt'
$year = [int](Get-Date -Format yyyy)
$didIncrement = $false
if (-not ($NoIncrement -or $ZipOnly)) {
    $count = [int]((Get-Content $countFile -Raw).Trim())
    $lastYear = if (Test-Path $yearFile) { [int](Get-Content $yearFile -Raw).Trim() } else { 0 }
    if ($lastYear -ne $year) { $count = 1 } else { $count++ }      # 跨年重置为 1（点4）
    Set-Content -Path $countFile -Value $count -NoNewline -Encoding utf8
    Set-Content -Path $yearFile -Value $year -NoNewline -Encoding utf8
    $didIncrement = $true
}
$count = [int]((Get-Content $countFile -Raw).Trim())
$ver = "1.$year.$count"
Write-Host "==== 打包版本 $ver ===="

if (-not $ZipOnly) {
    # NativeAOT(vswhere) 需要 Visual Studio Installer 目录在 PATH；仅 AOT 模式需要，-NoAot 逃生口跳过（免 MSVC 工具链）
    if (-not $NoAot) {
        $env:PATH = "$env:PATH;C:\Program Files (x86)\Microsoft Visual Studio\Installer"
    }

    Push-Location $root
    try {
        $pcMode = if ($NoAot) { '非 AOT 逃生口' } else { 'NativeAOT' }
        Write-Host "---- [1/2] PC (win-x64, $pcMode) ----"
        # 显式声明 AOT（默认），不依赖 csproj 的 PublishAot；-NoAot 时覆写为 false
        $pcArgs = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', "-p:PublishAot=$(-not $NoAot)")
        dotnet publish (Join-Path $root 'src\MusicPlayer.Desktop\MusicPlayer.Desktop.csproj') @pcArgs

        Write-Host "---- [2/2] Android (android-arm64) ----"
        $androidArgs = @()
        if ($env:MP_ACCEPT_ANDROID_LICENSES -eq '1') { $androidArgs += '-p:AcceptAndroidSDKLicenses=true' }
        dotnet publish (Join-Path $root 'src\MusicPlayer.Android\MusicPlayer.Android.csproj') -c Release -f net10.0-android -r android-arm64 @androidArgs
    }
    finally {
        Pop-Location
    }
}

# 归档 zip：artifacts\<版本>\PC.<版本>.zip + Android.<版本>.zip（artifacts/ 已在 .gitignore，不入库）
$pcPublishDir = Join-Path $root 'src\MusicPlayer.Desktop\bin\Release\net10.0-windows\win-x64\publish'
$apk = Join-Path $root 'src\MusicPlayer.Android\bin\Release\net10.0-android\android-arm64\com.musicplayer.app-Signed.apk'
if (-not (Test-Path (Join-Path $pcPublishDir 'MusicPlayer.exe')) -or -not (Test-Path $apk)) {
    Write-Warning '发布产物缺失（PC exe 或 APK 不存在），跳过打 zip。请先跑完整打包。'
}
else {
    $outDir = Join-Path $root "artifacts\$ver"
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $pcZip = Join-Path $outDir "PC.$ver.zip"
    $androidZip = Join-Path $outDir "Android.$ver.zip"
    Write-Host "---- [zip] 归档到 artifacts\$ver ----"
    if (Test-Path $pcZip) { Remove-Item $pcZip -Force }
    if (Test-Path $androidZip) { Remove-Item $androidZip -Force }
    # PC：剔掉 *.pdb 符号（运行不需要，体积大减）+ *.zip（防把 publish 残留 zip 套进去）；文件放 zip 根，解压即用
    Get-ChildItem -Path $pcPublishDir -File | Where-Object { $_.Extension -notin @('.pdb', '.zip') } | Compress-Archive -DestinationPath $pcZip
    Compress-Archive -Path $apk -DestinationPath $androidZip
    Write-Host "   PC     : $pcZip"
    Write-Host "   Android: $androidZip"
}

Write-Host "==== 完成 $ver ===="
Write-Host "   PC exe : $pcPublishDir\MusicPlayer.exe"
Write-Host "   APK    : $apk"
Write-Host "   zip    : $root\artifacts\$ver\"
if ($didIncrement) { Write-Host '   计数已 +1 (已写回 version/buildcount.txt)；CI 记得 commit 该文件。' }
