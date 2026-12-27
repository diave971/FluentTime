[CmdletBinding()]
param(
    [int]$Days = 200,
    [string]$Out = '',
    [switch]$NoSeed,
    [switch]$NoLaunch,
    [switch]$WithDaemon,
    [switch]$NoBuild,
    [switch]$SkipRust,
    [switch]$Release,
    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = 'x64',
    [switch]$NoIcons,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$gitMarker = Join-Path $repoRoot '.git'
$isWorktree = Test-Path -LiteralPath $gitMarker -PathType Leaf
if ([string]::IsNullOrWhiteSpace($Out)) {
    $leafName = Split-Path -Leaf $repoRoot
    $parentLeaf = Split-Path -Leaf (Split-Path -Parent $repoRoot)
    $worktreeTag = if ($isWorktree) {
        $rawTag = if ($leafName -ieq 'FluentTime' -and -not [string]::IsNullOrWhiteSpace($parentLeaf)) { $parentLeaf } else { $leafName }
        ($rawTag -replace '[^a-zA-Z0-9_-]', '-').Trim('-')
    } else {
        ''
    }
    $defaultDemoDir = if ($isWorktree -and -not [string]::IsNullOrWhiteSpace($worktreeTag)) {
        "FluentTime-demo-$worktreeTag"
    } else {
        'FluentTime-demo'
    }
    $Out = Join-Path $env:LOCALAPPDATA $defaultDemoDir
}
$outDir = [System.IO.Path]::GetFullPath($Out.Trim())
$prodDir = [System.IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'FluentTime'))

if ([string]::Equals($outDir.TrimEnd('\', '/'), $prodDir.TrimEnd('\', '/'), [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "[demo] Refusing to write demo data into production directory: $prodDir"
}

$iconsDir = Join-Path $outDir 'cache\demo-icons'

if ($DryRun) {
    Write-Host '[demo DryRun]'
    Write-Host "  RepoRoot   : $repoRoot"
    Write-Host "  OutDir     : $outDir"
    Write-Host "  Days       : $Days"
    Write-Host "  NoSeed     : $NoSeed"
    Write-Host "  NoIcons    : $NoIcons"
    Write-Host "  NoLaunch   : $NoLaunch"
    Write-Host "  WithDaemon : $WithDaemon"
    if (-not $NoSeed) {
        $seedPreview = "cargo run -p fluenttime-core --example demo_data -- --out `"$outDir`" --days $Days --force"
        if (-not $NoIcons) {
            $seedPreview += " --icons `"$iconsDir`""
        }
        Write-Host "  SeedCmd    : $seedPreview"
    }
    if (-not $NoLaunch) {
        $runDevScript = Join-Path $PSScriptRoot 'Run-Dev.ps1'
        $runParams = @{
            DataDir  = $outDir
            Platform = $Platform
            DryRun   = $true
        }
        if ($WithDaemon) { $runParams['WithDaemon'] = $true }
        if ($NoBuild)    { $runParams['NoBuild']    = $true }
        if ($SkipRust)   { $runParams['SkipRust']   = $true }
        if ($Release)    { $runParams['Release']    = $true }
        & $runDevScript @runParams
    }
    exit 0
}

function Invoke-CargoChecked {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$CargoArgs,
        [switch]$CaptureStdout
    )

    $prevLocation = Get-Location
    $prevPref = $ErrorActionPreference
    try {
        Set-Location -LiteralPath $repoRoot
        $ErrorActionPreference = 'Continue'
        if ($CaptureStdout) {
            $lines = & cargo @CargoArgs
            $code = $LASTEXITCODE
            if ($code -ne 0) {
                throw "cargo $($CargoArgs -join ' ') failed with exit code $code"
            }
            return $lines
        } else {
            & cargo @CargoArgs
            $code = $LASTEXITCODE
            if ($code -ne 0) {
                throw "cargo $($CargoArgs -join ' ') failed with exit code $code"
            }
        }
    } finally {
        $ErrorActionPreference = $prevPref
        Set-Location -LiteralPath $prevLocation
    }
}

if (-not $NoSeed) {
    $useIcons = $false
    if (-not $NoIcons) {
        Write-Host '==> [demo] Extracting local app icons (best-effort)...' -ForegroundColor Cyan
        try {
            New-Item -ItemType Directory -Force -Path $iconsDir | Out-Null
            Add-Type -AssemblyName System.Drawing
            $pathLines = Invoke-CargoChecked -CargoArgs @('run', '-q', '-p', 'fluenttime-core', '--example', 'demo_data', '--', '--print-paths') -CaptureStdout
            foreach ($line in $pathLines) {
                if ([string]::IsNullOrWhiteSpace($line)) {
                    continue
                }
                $parts = $line -split "`t", 2
                if ($parts.Length -lt 2) {
                    continue
                }
                $exe = $parts[0]
                $exeFullPath = $parts[1]
                try {
                    $icon = [System.Drawing.Icon]::ExtractAssociatedIcon($exeFullPath)
                    if ($null -ne $icon) {
                        $bmp = $icon.ToBitmap()
                        try {
                            $bmp.Save((Join-Path $iconsDir "$exe.png"), [System.Drawing.Imaging.ImageFormat]::Png)
                            $useIcons = $true
                        } finally {
                            $bmp.Dispose()
                            $icon.Dispose()
                        }
                    }
                } catch {
                    Write-Host "    skip icon: $exe" -ForegroundColor DarkGray
                }
            }
        } catch {
            Write-Warning "[demo] Icon extraction skipped: $($_.Exception.Message)"
        }
    }

    Write-Host "==> [demo] Seeding $Days days of demo data into $outDir ..." -ForegroundColor Cyan
    $seedArgs = @(
        'run', '-p', 'fluenttime-core', '--example', 'demo_data', '--',
        '--out', $outDir,
        '--days', $Days.ToString(),
        '--force'
    )
    if ($useIcons) {
        $seedArgs += @('--icons', $iconsDir)
    }
    Invoke-CargoChecked -CargoArgs $seedArgs
}

if (-not $NoLaunch) {
    $runDevScript = Join-Path $PSScriptRoot 'Run-Dev.ps1'
    $runParams = @{
        DataDir  = $outDir
        Platform = $Platform
    }
    if ($WithDaemon) { $runParams['WithDaemon'] = $true }
    if ($NoBuild)    { $runParams['NoBuild']    = $true }
    if ($SkipRust)   { $runParams['SkipRust']   = $true }
    if ($Release)    { $runParams['Release']    = $true }

    Write-Host "==> [demo] Starting FluentTime via Run-Dev.ps1 (DataDir: $outDir)..." -ForegroundColor Cyan
    & $runDevScript @runParams
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

exit 0
