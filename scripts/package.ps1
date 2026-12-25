# 打包：Native AOT Release 发布（含 Rust 产物）→ Inno Setup 编译 → dist/FluentTime-Setup-<版本>.exe
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File scripts/package.ps1
# 前置条件：.NET 10 SDK、Rust 工具链、Inno Setup 6.3+（winget install JRSoftware.InnoSetup）。详见 installer/README.md。

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# ---- 1. 从根 Cargo.toml 的 [workspace.package] 读版本号
$version = $null
$inSection = $false
foreach ($line in Get-Content (Join-Path $root 'Cargo.toml') -Encoding UTF8) {
    $t = $line.Trim()
    if ($t -match '^\[.*\]$') { $inSection = ($t -eq '[workspace.package]'); continue }
    if ($inSection -and $t -match '^version\s*=\s*"([^"]+)"') { $version = $Matches[1]; break }
}
if (-not $version) {
    Write-Host '错误：没能从 Cargo.toml 的 [workspace.package] 读到 version' -ForegroundColor Red
    exit 1
}
Write-Host "==> FluentTime $version" -ForegroundColor Cyan

# ---- 2. 找 ISCC.exe（先找，避免白白构建一遍）
$candidates = @(
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
)
$iscc = $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    Write-Host '错误：没有找到 Inno Setup 6 的 ISCC.exe。请先安装：' -ForegroundColor Red
    Write-Host '    winget install JRSoftware.InnoSetup'
    exit 1
}
Write-Host "    ISCC: $iscc"

# ---- 3. Native AOT Release 发布（MSBuild 会联动构建并带上 Rust 产物）
Write-Host '==> dotnet publish (win-x64 Release Native AOT)' -ForegroundColor Cyan
$publishArgs = @(
    'publish',
    'src\FluentTime.App\FluentTime.App.csproj',
    '-c', 'Release',
    '-r', 'win-x64',
    '-p:Platform=x64',
    '-p:PublishAot=true',
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    "-p:Version=$version"
)
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    Write-Host "FAILED: dotnet publish (exit $LASTEXITCODE)" -ForegroundColor Red
    exit $LASTEXITCODE
}

$publishDir = Join-Path $root 'src\FluentTime.App\bin\x64\Release\net10.0-windows10.0.22621.0\win-x64\publish'
$requiredFiles = @(
    'FluentTime.exe',
    'FluentTimeDaemon.exe',
    'fluenttime_ffi.dll',
    'FluentTime.exe.manifest',
    'Microsoft.Graphics.Canvas.dll'
)
foreach ($name in $requiredFiles) {
    $path = Join-Path $publishDir $name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Write-Host "错误：发布产物不存在：$path" -ForegroundColor Red
        exit 1
    }
}

# ---- 4. 编译安装包（OutputDir 在 fluenttime.iss 里写成 ..\dist）
Write-Host '==> ISCC installer\fluenttime.iss' -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path (Join-Path $root 'dist') | Out-Null
& $iscc /Qp "/DAppVersion=$version" "/DPublishDir=$publishDir" (Join-Path $root 'installer\fluenttime.iss')
if ($LASTEXITCODE -ne 0) {
    Write-Host "FAILED: ISCC (exit $LASTEXITCODE)" -ForegroundColor Red
    exit $LASTEXITCODE
}

$setup = Join-Path $root "dist\FluentTime-Setup-$version.exe"
if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) {
    Write-Host "错误：没有找到输出文件 $setup" -ForegroundColor Red
    exit 1
}

# ---- 5. 体积汇总
function Format-Size([long]$bytes) {
    if ($bytes -ge 1MB) { '{0:N2} MB' -f ($bytes / 1MB) } else { '{0:N0} KB' -f ($bytes / 1KB) }
}
Write-Host ''
Write-Host '==> 完成' -ForegroundColor Green
$summaryFiles = @(
    (Join-Path $publishDir 'FluentTime.exe'),
    (Join-Path $publishDir 'FluentTimeDaemon.exe'),
    (Join-Path $publishDir 'fluenttime_ffi.dll'),
    $setup
)
foreach ($f in $summaryFiles) {
    $item = Get-Item -LiteralPath $f
    Write-Host ('    {0,-32} {1,12}' -f $item.Name, (Format-Size $item.Length))
}
exit 0
