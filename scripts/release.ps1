# 发布脚本：读取 csproj 版本 → 自包含单文件发布 → Inno 安装包 → 生成 dist\latest.json（供应用内更新检查）
# 用法：pwsh -File scripts\release.ps1 -Notes "更新说明"
param(
    [string]$Notes = '',
    [string]$Repo = 'AdaJyao/AudioRouter',
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$csproj = Join-Path $root 'src\AudioRouter.Tray\AudioRouter.Tray.csproj'
[xml]$proj = Get-Content $csproj -Raw
$ver = $null
foreach ($pg in $proj.Project.PropertyGroup) { if ($pg.Version) { $ver = [string]$pg.Version; break } }
if (-not $ver) { throw 'Version property missing in AudioRouter.Tray.csproj' }
"version = $ver"

$iss = Join-Path $root 'installer\AudioRouter.iss'
$issText = Get-Content $iss -Raw
$issText = $issText -replace '#define MyAppVersion "[^"]+"', "#define MyAppVersion `"$ver`""
$issText = $issText -replace 'VersionInfoVersion=[0-9.]+', "VersionInfoVersion=$ver.0"
[System.IO.File]::WriteAllText($iss, $issText, (New-Object System.Text.UTF8Encoding($false)))

if (-not $SkipBuild) {
    & (Join-Path $root 'scripts\publish.ps1') | Out-Host
    if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE) { throw "publish failed ($LASTEXITCODE)" }
}

$iscc = @('C:\Program Files (x86)\Inno Setup 6\ISCC.exe', 'C:\Program Files\Inno Setup 6\ISCC.exe') | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe (Inno Setup 6) not found' }
& $iscc $iss | Out-Host
if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE) { throw "ISCC failed ($LASTEXITCODE)" }

$dist = Join-Path $root 'dist'
$portable = Join-Path $dist 'win-x64\AudioRouter.Tray.exe'
$setup = Join-Path $dist "installer\AudioRouter-Setup-$ver.exe"
if (-not (Test-Path $portable)) { throw "missing $portable" }
if (-not (Test-Path $setup)) { throw "missing $setup" }

$base = "https://github.com/$Repo/releases/download/v$ver"
$manifest = [ordered]@{
    version     = $ver
    publishedAt = (Get-Date).ToString('o')
    notes       = $Notes
    portable    = [ordered]@{
        file   = 'AudioRouter.Tray.exe'
        url    = "$base/AudioRouter.Tray.exe"
        sha256 = (Get-FileHash $portable -Algorithm SHA256).Hash
        size   = (Get-Item $portable).Length
    }
    installer   = [ordered]@{
        file   = "AudioRouter-Setup-$ver.exe"
        url    = "$base/AudioRouter-Setup-$ver.exe"
        sha256 = (Get-FileHash $setup -Algorithm SHA256).Hash
        size   = (Get-Item $setup).Length
    }
}
$out = Join-Path $dist 'latest.json'
[System.IO.File]::WriteAllText($out, ($manifest | ConvertTo-Json -Depth 5) + "`n", (New-Object System.Text.UTF8Encoding($false)))
"release manifest: $out"
Get-Content $out
