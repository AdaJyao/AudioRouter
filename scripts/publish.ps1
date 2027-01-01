# 发布 AudioRouter.Tray 为 win-x64 单文件；默认自包含（无需预装 .NET），加 -FrameworkDependent 可减小体积。
# 注意：单文件若要“零自解压”启动，不能把运行时原生库打进 bundle 由 host 解压到 %TEMP%\.net：
#   - Tray csproj 的 RemoveUnusedWpfNativeLibraries 目标移除了 5 个未用到的 WPF 原生库（wpfgfx/PresentationNative/PenImc/D3DCompiler/vcruntime140_cor3）；
#   - IncludeNativeLibrariesForSelfExtract=true 保留给真正需要的原生库，但当前 WinForms 应用没有任何一项需要解压；
#   - 启动后若 %TEMP% 不可写，Program.cs 中 EnableVisualStyles 的失败已被吞掉（退回经典样式），不会导致打不开。
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [switch]$FrameworkDependent
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'src\AudioRouter.Tray\AudioRouter.Tray.csproj'
$out = Join-Path $root "dist\$Runtime"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }

$pubArgs = @('publish', $proj, '-c', $Configuration, '-r', $Runtime, '-o', $out, '-nologo',
             '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
             '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None', '-p:DebugSymbols=false')
if ($FrameworkDependent) { $pubArgs += @('--self-contained', 'false') } else { $pubArgs += @('--self-contained', 'true') }
& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$exe = Join-Path $out 'AudioRouter.Tray.exe'
if (-not (Test-Path $exe)) { throw "publish output missing: $exe" }
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
"published: $exe  ($size MB)"
