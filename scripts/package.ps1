# 打包：Native AOT Release 发布（含 Rust 产物）→ Inno Setup 编译 → dist/FluentTime-Setup-<版本>-<架构>.exe
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/package.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/package.ps1 -Arch arm64
# 前置条件：.NET 10 SDK、Rust 工具链（ARM64 需 rustup target add aarch64-pc-windows-msvc）、Inno Setup 6.3+ / 7.x（winget install JRSoftware.InnoSetup）。详见 installer/README.md。

[CmdletBinding()]
param(
    [ValidateSet('x64', 'arm64')]
    [string]$Arch = 'x64',

    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
Set-Location -LiteralPath $root

$archNormalized = $Arch.ToLowerInvariant()
$platform = if ($archNormalized -eq 'arm64') { 'ARM64' } else { 'x64' }
$rid = "win-$archNormalized"

function ConvertTo-FourPartVersion([string]$raw) {
    $clean = ($raw -replace '^[vV]', '').Split('+')[0].Split('-')[0]
    $parts = $clean.Split('.')
    if ($parts.Length -lt 3 -or $parts.Length -gt 4) {
        throw "无法将版本号转换为四段格式（Major.YYMM.Build.Revision）：$raw"
    }
    foreach ($p in $parts) {
        if ($p -notmatch '^\d+$') {
            throw "版本号包含非数字段：$raw"
        }
    }
    $revision = if ($parts.Length -eq 4) { $parts[3] } else { '0' }
    return "$($parts[0]).$($parts[1]).$($parts[2]).$revision"
}

# ---- 1. 优先从 FluentTime.App.csproj 读取四段完整版本号（回退 Cargo.toml）
$version = $null
$csprojPath = Join-Path $root 'src\FluentTime.App\FluentTime.App.csproj'
if (Test-Path -LiteralPath $csprojPath -PathType Leaf) {
    $csprojRaw = Get-Content -LiteralPath $csprojPath -Raw -Encoding UTF8
    if ($csprojRaw -match '<Version\b[^>]*>([^<]+)</Version>') {
        $version = $Matches[1].Trim()
    }
}
if (-not $version) {
    $inSection = $false
    foreach ($line in Get-Content -LiteralPath (Join-Path $root 'Cargo.toml') -Encoding UTF8) {
        $t = $line.Trim()
        if ($t -match '^\[.*\]$') { $inSection = ($t -eq '[workspace.package]'); continue }
        if ($inSection -and $t -match '^version\s*=\s*"([^"]+)"') { $version = $Matches[1]; break }
    }
}
if (-not $version) {
    Write-Host '错误：没能从 FluentTime.App.csproj 或 Cargo.toml 读到版本号' -ForegroundColor Red
    exit 1
}
$fourPartVersion = ConvertTo-FourPartVersion $version
Write-Host "==> FluentTime $version ($archNormalized / $rid)" -ForegroundColor Cyan

# ---- 2. 找 ISCC.exe（先找，避免白白构建一遍；兼容 Inno Setup 7 与 Inno Setup 6）
$searchBases = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs')) | Where-Object { $_ }
$candidates = New-Object System.Collections.Generic.List[string]
foreach ($dirName in @('Inno Setup 7', 'Inno Setup 6')) {
    foreach ($base in $searchBases) {
        $candidates.Add((Join-Path (Join-Path $base $dirName) 'ISCC.exe'))
    }
}
$iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    Write-Host '错误：没有找到 Inno Setup 6.3+ / 7.x 的 ISCC.exe。请先安装：' -ForegroundColor Red
    Write-Host '    winget install JRSoftware.InnoSetup'
    exit 1
}
Write-Host "    ISCC: $iscc"

$publishDir = Join-Path $root "src\FluentTime.App\bin\$platform\Release\net10.0-windows10.0.22621.0\$rid\publish"

# ---- 3. Native AOT Release 发布（MSBuild 会联动构建并带上对应架构 Rust 产物）
if (-not $SkipPublish) {
    Write-Host "==> dotnet publish ($rid Release Native AOT)" -ForegroundColor Cyan
    $publishArgs = @(
        'publish',
        'src\FluentTime.App\FluentTime.App.csproj',
        '-c', 'Release',
        '-r', $rid,
        "-p:Platform=$platform",
        '-p:PublishAot=true',
        '-p:DebugType=none',
        '-p:DebugSymbols=false',
        "-p:Version=$version",
        "-p:AssemblyVersion=$fourPartVersion",
        "-p:FileVersion=$fourPartVersion"
    )
    $ilWarnings = New-Object System.Collections.Generic.List[string]
    $prevPref = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & dotnet @publishArgs 2>&1 | ForEach-Object {
            $line = $_.ToString()
            Write-Host $line
            if ($line -match '(?i)\b(?:warning|error)\s+IL[23]\d{3}\b') {
                $ilWarnings.Add($line)
            }
        }
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevPref
    }
    if ($exitCode -ne 0) {
        Write-Host "FAILED: dotnet publish ($rid) (exit $exitCode)" -ForegroundColor Red
        exit $exitCode
    }
    if ($ilWarnings.Count -gt 0) {
        Write-Host "FAILED: 检测到 $($ilWarnings.Count) 条 IL2*/IL3* AOT 警告，拒绝打包：" -ForegroundColor Red
        foreach ($w in $ilWarnings) {
            Write-Host "  $w" -ForegroundColor Red
        }
        exit 1
    }
}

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

$forbiddenPdbs = Get-ChildItem -LiteralPath $publishDir -Recurse -Filter 'fluenttime_ffi.pdb' -ErrorAction SilentlyContinue
if ($forbiddenPdbs) {
    Write-Host '错误：发布目录禁止包含 fluenttime_ffi.pdb' -ForegroundColor Red
    exit 1
}

# ---- 4. 编译安装包（OutputDir 在 fluenttime.iss 里写成 ..\dist）
Write-Host "==> ISCC installer\fluenttime.iss (TargetArch=$archNormalized)" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path (Join-Path $root 'dist') | Out-Null
& $iscc /Qp "/DAppVersion=$version" "/DTargetArch=$archNormalized" "/DPublishDir=$publishDir" (Join-Path $root 'installer\fluenttime.iss')
if ($LASTEXITCODE -ne 0) {
    Write-Host "FAILED: ISCC (exit $LASTEXITCODE)" -ForegroundColor Red
    exit $LASTEXITCODE
}

$setup = Join-Path $root "dist\FluentTime-Setup-$version-$archNormalized.exe"
if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) {
    Write-Host "错误：没有找到输出文件 $setup" -ForegroundColor Red
    exit 1
}

# ---- 5. 体积与校验和汇总
function Format-Size([long]$bytes) {
    if ($bytes -ge 1MB) { '{0:N2} MB' -f ($bytes / 1MB) } else { '{0:N0} KB' -f ($bytes / 1KB) }
}
$setupSha256 = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host ''
Write-Host "==> 完成 ($archNormalized)" -ForegroundColor Green
$summaryFiles = @(
    (Join-Path $publishDir 'FluentTime.exe'),
    (Join-Path $publishDir 'FluentTimeDaemon.exe'),
    (Join-Path $publishDir 'fluenttime_ffi.dll'),
    $setup
)
foreach ($f in $summaryFiles) {
    $item = Get-Item -LiteralPath $f
    Write-Host ('    {0,-40} {1,12}' -f $item.Name, (Format-Size $item.Length))
}
Write-Host "    SHA256: $setupSha256"
exit 0
