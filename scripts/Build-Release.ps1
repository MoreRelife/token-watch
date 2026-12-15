<#
.SYNOPSIS
    Build TokenWatch framework-dependent release and portable ZIP.
#>
[CmdletBinding()]
param(
    [string]$Version = "3.2.0"
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$Proj = Join-Path $Root "src\TokenWatch\TokenWatch.csproj"
$PublishDir = Join-Path $Root "publish"
$DistDir = Join-Path $Root "dist"
$ReadmePath = Join-Path $DistDir "使用说明.txt"

New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

$readme = @"
Codex 用量助手（TokenWatch v$Version）使用说明
==============================================

一、快速开始
1. 解压本压缩包到任意固定文件夹（如 D:\Apps\CodexTokenWatch），不要放在临时目录。
2. 运行环境：Windows 10/11 (x64)，需已安装 .NET 9 Desktop Runtime（如双击提示缺少运行时，按弹窗提示前往微软官网一键安装即可）。
3. 双击 TokenWatch.exe 即可启动。
4. 支持系统托盘常驻、置顶悬浮胶囊（点击顶部图钉按钮切换），以及开机自启（在设置页或托盘右键开启）。

二、自动适配说明（单核 GPT / 双核）
- 默认「自动」模式：
  * 仅使用 GPT / Codex 的电脑：自动进入「GPT 单核纯净模式」，界面干净无冗余，自动同步周额度、5h 短期窗口（Plus/Pro）、精确重置时间与每日预算分配。
  * 同时安装了 Antigravity（agy CLI）的电脑：自动启用「双核模式（Codex × Gemini）」，支持双源实时同步、错峰配比建议与联合排班。
- 可随时点击右上角齿轮「设置」→「运行模式」手动切换为：自动 / 仅 GPT / 双核。

三、数据来源与兼容说明
- 优先静默调用本机官方 Codex CLI（codex.exe app-server）每 90 秒实时读取当前账号最新额度与重置时间（0 token 消耗、免重复登录）。
- 若未安装新版 Codex CLI 或处于离线状态，自动降级读取本机 %USERPROFILE%\.codex\sessions 日志，不会报错中断。
- 所有配置与缓存仅保存在本机 %LOCALAPPDATA%\CodexTokenWatch，不上传任何数据，不访问认证凭据。

四、常见问题
- 想调整上下班时间或周末是否工作？点击主面板「周六」快切，或进「设置」调整工作时段与每日权重；若已有近期用量，也可点击「一键套用智能建议权重」。
- 想把置顶小条恢复到屏幕可见位置或打开配置目录？右键右下角托盘图标，或在设置页左下角点击「打开数据目录」。
"@
[System.IO.File]::WriteAllText($ReadmePath, $readme, [System.Text.UTF8Encoding]::new($false))

Write-Host "=== 1. Build framework-dependent release -> publish/ ==="
dotnet publish $Proj -c Release -r win-x64 --no-self-contained -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "Framework-dependent publish failed" }

$liteStage = Join-Path $DistDir "TokenWatch-v$Version-Win64-Lite"
if (Test-Path $liteStage) { Remove-Item $liteStage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $liteStage | Out-Null
Copy-Item (Join-Path $PublishDir "TokenWatch.exe"),
          (Join-Path $PublishDir "TokenWatch.dll"),
          (Join-Path $PublishDir "TokenWatch.deps.json"),
          (Join-Path $PublishDir "TokenWatch.runtimeconfig.json"),
          $ReadmePath $liteStage -Force
$liteZip = Join-Path $DistDir "TokenWatch-v$Version-Win64-Lite.zip"
if (Test-Path $liteZip) { Remove-Item $liteZip -Force }
Compress-Archive -Path (Join-Path $liteStage "*") -DestinationPath $liteZip -CompressionLevel Optimal
Write-Host "Built Lite ZIP: $liteZip ($([math]::Round((Get-Item $liteZip).Length / 1KB, 1)) KB)"

Write-Host "`n=== 2. Check offline self-contained packs & build portable single-file ZIP ==="
$packsRoot = "C:\Program Files\dotnet\packs"
$hasCorePack = Test-Path (Join-Path $packsRoot "Microsoft.NETCore.App.Runtime.win-x64")
$hasDesktopPack = Test-Path (Join-Path $packsRoot "Microsoft.WindowsDesktop.App.Runtime.win-x64")
Write-Host "Local runtime packs: Core=$hasCorePack Desktop=$hasDesktopPack"

if ($hasCorePack -and $hasDesktopPack) {
    $portableStage = Join-Path $DistDir "TokenWatch-v$Version-Win64-Portable"
    if (Test-Path $portableStage) { Remove-Item $portableStage -Recurse -Force }
    dotnet publish $Proj -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -o $portableStage
    if ($LASTEXITCODE -eq 0) {
        Get-ChildItem $portableStage -Filter "*.pdb" | Remove-Item -Force -ErrorAction SilentlyContinue
        Copy-Item $ReadmePath $portableStage -Force
        $portableZip = Join-Path $DistDir "TokenWatch-v$Version-Win64-Portable.zip"
        if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
        Compress-Archive -Path (Join-Path $portableStage "*") -DestinationPath $portableZip -CompressionLevel Optimal
        Write-Host "Built Self-Contained Portable ZIP: $portableZip ($([math]::Round((Get-Item $portableZip).Length / 1MB, 2)) MB)"
    } else {
        Write-Warning "Self-contained publish exited with $LASTEXITCODE; Lite ZIP is still ready."
    }
} else {
    Write-Host "Self-contained packs not pre-cached locally; skipped offline self-contained build."
}
