[CmdletBinding()]
param(
    [switch]$SkipPublish,
    [switch]$Locked,
    [switch]$StrictBindings
)

$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
Set-Location -LiteralPath $repoRoot

function Invoke-NativeStep {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,
        [Parameter(Mandatory = $true)]
        [string]$Executable,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [switch]$CaptureOutput
    )

    Write-Host "==> $Name" -ForegroundColor Cyan
    $prevPref = $ErrorActionPreference
    $captured = New-Object System.Collections.Generic.List[string]
    try {
        $ErrorActionPreference = 'Continue'
        if ($CaptureOutput) {
            & $Executable @Arguments 2>&1 | ForEach-Object {
                $line = $_.ToString()
                $captured.Add($line)
                Write-Host $line
            }
        } else {
            & $Executable @Arguments
        }
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevPref
    }

    if ($exitCode -ne 0) {
        Write-Host "FAILED: $Name (exit $exitCode)" -ForegroundColor Red
        exit $exitCode
    }

    if ($CaptureOutput) {
        return $captured
    }
}

$cargoLockedArgs = @()
if ($Locked) {
    $cargoLockedArgs = @('--locked')
}

# 1. Rust unit tests and FFI offline tests
$testArgs = @('test', '--workspace') + $cargoLockedArgs
Invoke-NativeStep -Name ('cargo ' + ($testArgs -join ' ')) -Executable 'cargo' -Arguments $testArgs

# 2. Rust clippy gate (-D warnings across all targets)
$clippyArgs = @('clippy', '--workspace', '--all-targets') + $cargoLockedArgs + @('--', '-D', 'warnings')
Invoke-NativeStep -Name ('cargo ' + ($clippyArgs -join ' ')) -Executable 'cargo' -Arguments $clippyArgs

if (-not $SkipPublish) {
    # 3. C# x64 Native AOT Release publish gate
    $publishArgs = @(
        'publish',
        'src\FluentTime.App\FluentTime.App.csproj',
        '-c', 'Release',
        '-r', 'win-x64',
        '-p:Platform=x64',
        '-p:PublishAot=true',
        '-p:DebugType=none',
        '-p:DebugSymbols=false'
    )
    $publishLines = Invoke-NativeStep -Name 'dotnet publish (win-x64 Release Native AOT)' -Executable 'dotnet' -Arguments $publishArgs -CaptureOutput

    # Hard assertion 1: Zero IL2* / IL3* trimmer or AOT warnings
    $ilWarnings = New-Object System.Collections.Generic.List[string]
    foreach ($line in $publishLines) {
        if ($line -match '(?i)\b(?:warning|error)\s+IL[23]\d{3}\b') {
            $ilWarnings.Add($line)
        }
    }
    if ($ilWarnings.Count -gt 0) {
        Write-Host "FAILED: Detected $($ilWarnings.Count) IL2*/IL3* AOT/trimmer warning(s):" -ForegroundColor Red
        foreach ($w in $ilWarnings) {
            Write-Host "  $w" -ForegroundColor Red
        }
        exit 1
    }
    Write-Host '  [PASS] 0 IL2*/IL3* warnings.' -ForegroundColor Green

    # Hard assertion 2: Publish directory integrity & zero fluenttime_ffi.pdb
    $publishDir = Join-Path $repoRoot 'src\FluentTime.App\bin\x64\Release\net10.0-windows10.0.22621.0\win-x64\publish'
    if (-not (Test-Path -LiteralPath $publishDir -PathType Container)) {
        Write-Host "FAILED: Publish directory not found: $publishDir" -ForegroundColor Red
        exit 1
    }

    $requiredFiles = @(
        'FluentTime.exe',
        'FluentTime.exe.manifest',
        'fluenttime_ffi.dll',
        'FluentTimeDaemon.exe',
        'Microsoft.Graphics.Canvas.dll'
    )
    foreach ($fileName in $requiredFiles) {
        $fullPath = Join-Path $publishDir $fileName
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            Write-Host "FAILED: Required publish artifact missing: $fullPath" -ForegroundColor Red
            exit 1
        }
    }
    Write-Host '  [PASS] All required publish artifacts present.' -ForegroundColor Green

    $forbiddenPdbs = Get-ChildItem -LiteralPath $publishDir -Recurse -Filter 'fluenttime_ffi.pdb' -ErrorAction SilentlyContinue
    if ($forbiddenPdbs) {
        Write-Host 'FAILED: Publish directory must not contain fluenttime_ffi.pdb:' -ForegroundColor Red
        foreach ($pdb in $forbiddenPdbs) {
            Write-Host "  $($pdb.FullName)" -ForegroundColor Red
        }
        exit 1
    }
    Write-Host '  [PASS] Publish directory contains no fluenttime_ffi.pdb.' -ForegroundColor Green
}

# 4. csbindgen binding drift check (src/FluentTime.App/Interop/NativeMethods.g.cs)
$bindingRelPath = 'src/FluentTime.App/Interop/NativeMethods.g.cs'
$gitCmd = Get-Command 'git' -ErrorAction SilentlyContinue
if ($gitCmd) {
    $prevPref = $ErrorActionPreference
    $inWorkTree = $false
    try {
        $ErrorActionPreference = 'Continue'
        $wt = & git rev-parse --is-inside-work-tree 2>$null
        if ($LASTEXITCODE -eq 0 -and ($wt -join '').Trim() -eq 'true') {
            $inWorkTree = $true
        }
    } finally {
        $ErrorActionPreference = $prevPref
    }

    if ($inWorkTree) {
        Write-Host "==> csbindgen binding drift check ($bindingRelPath)" -ForegroundColor Cyan
        $prevPref = $ErrorActionPreference
        try {
            $ErrorActionPreference = 'Continue'
            & git diff --quiet -- $bindingRelPath
            $diffExit = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $prevPref
        }

        if ($diffExit -eq 0) {
            Write-Host '  [PASS] NativeMethods.g.cs has no uncommitted drift.' -ForegroundColor Green
        } else {
            $prevPref = $ErrorActionPreference
            try {
                $ErrorActionPreference = 'Continue'
                & git diff --stat -- $bindingRelPath
            } finally {
                $ErrorActionPreference = $prevPref
            }

            if ($StrictBindings) {
                Write-Host "FAILED: $bindingRelPath drifted from the git index. Commit the regenerated binding or fix crates/fluenttime-ffi/src/ffi.rs." -ForegroundColor Red
                exit 1
            } else {
                Write-Host "  [WARN] $bindingRelPath has uncommitted changes relative to the git index." -ForegroundColor Yellow
                Write-Host '         Stage/commit it if FFI exports changed, or pass -StrictBindings to fail on drift (enforced in CI).' -ForegroundColor Yellow
            }
        }
    }
}

Write-Host 'All checks passed.' -ForegroundColor Green
exit 0
