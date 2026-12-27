[CmdletBinding()]
param(
    [switch]$NoBuild,
    [switch]$WithRust,
    [switch]$SkipRust,
    [switch]$Release,
    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = 'x64',
    [switch]$UseProdData,
    [string]$DataDir,
    [switch]$WithDaemon,
    [switch]$NoKill,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

if ($UseProdData -and -not [string]::IsNullOrWhiteSpace($DataDir)) {
    throw '[Run-Dev] -UseProdData and -DataDir cannot be specified together.'
}
if ($WithRust -and $SkipRust) {
    throw '[Run-Dev] -WithRust and -SkipRust cannot be specified together.'
}

$repoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$gitMarker = Join-Path $repoRoot '.git'
$isWorktree = Test-Path -LiteralPath $gitMarker -PathType Leaf
$leafName = Split-Path -Leaf $repoRoot
$parentLeaf = Split-Path -Leaf (Split-Path -Parent $repoRoot)
$worktreeTag = if ($isWorktree) {
    $rawTag = if ($leafName -ieq 'FluentTime' -and -not [string]::IsNullOrWhiteSpace($parentLeaf)) { $parentLeaf } else { $leafName }
    ($rawTag -replace '[^a-zA-Z0-9_-]', '-').Trim('-')
} else {
    ''
}

$skipRustBuild = $false
if ($WithRust) {
    $skipRustBuild = $false
} elseif ($SkipRust) {
    $skipRustBuild = $true
}

$effectiveDataDir = $null
$dataDirInheritedFromEnv = $false
if (-not [string]::IsNullOrWhiteSpace($DataDir)) {
    $effectiveDataDir = [System.IO.Path]::GetFullPath($DataDir.Trim())
} elseif ($UseProdData) {
    $effectiveDataDir = $null
} elseif (-not [string]::IsNullOrWhiteSpace($env:FLUENTTIME_DATA_DIR)) {
    $effectiveDataDir = [System.IO.Path]::GetFullPath($env:FLUENTTIME_DATA_DIR.Trim())
    $dataDirInheritedFromEnv = $true
} else {
    $defaultDirName = if ($isWorktree -and -not [string]::IsNullOrWhiteSpace($worktreeTag)) {
        "FluentTime-dev-$worktreeTag"
    } else {
        'FluentTime-dev'
    }
    $effectiveDataDir = [System.IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA $defaultDirName))
}

$config = if ($Release) { 'Release' } else { 'Debug' }
$csproj = Join-Path $repoRoot 'src\FluentTime.App\FluentTime.App.csproj'
$exeDir = Join-Path $repoRoot "src\FluentTime.App\bin\$Platform\$config\net10.0-windows10.0.22621.0"
$exePath = [System.IO.Path]::GetFullPath((Join-Path $exeDir 'FluentTime.exe'))
$dllPath = [System.IO.Path]::GetFullPath((Join-Path $exeDir 'fluenttime_ffi.dll'))
$daemonPath = [System.IO.Path]::GetFullPath((Join-Path $exeDir 'FluentTimeDaemon.exe'))

$buildArgs = @('build', $csproj, "-p:Platform=$Platform", '-c', $config)
if ($skipRustBuild) {
    $buildArgs += '-p:SkipRustBuild=true'
}

$roleLabel = if ($isWorktree) { "worktree ($(if ($worktreeTag) { $worktreeTag } else { $leafName }))" } else { 'main' }
$dataDirDisplay = if ($effectiveDataDir) { $effectiveDataDir } else { '<prod:%LOCALAPPDATA%\FluentTime>' }

if ($DryRun) {
    Write-Host '[Run-Dev DryRun]'
    Write-Host "  RepoRoot      : $repoRoot"
    Write-Host "  TreeRole      : $roleLabel"
    Write-Host "  Configuration : $config | Platform=$Platform"
    Write-Host "  NoBuild       : $NoBuild"
    Write-Host "  SkipRustBuild : $skipRustBuild"
    Write-Host "  BuildCommand  : $(if ($NoBuild) { '<skipped>' } else { 'dotnet ' + ($buildArgs -join ' ') })"
    Write-Host "  DataDir       : $dataDirDisplay$(if ($dataDirInheritedFromEnv) { ' [inherited from $env:FLUENTTIME_DATA_DIR]' })"
    Write-Host "  WithDaemon    : $WithDaemon"
    Write-Host "  ExePath       : $exePath"
    Write-Host "  DaemonPath    : $daemonPath"
    exit 0
}

function Stop-ExactTreeProcess {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProcessName,
        [Parameter(Mandatory = $true)]
        [string]$TargetExePath
    )

    $running = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue
    foreach ($proc in $running) {
        $procPath = $null
        try {
            $procPath = $proc.Path
        } catch {
            continue
        }
        if ($procPath -and [string]::Equals([System.IO.Path]::GetFullPath($procPath), $TargetExePath, [System.StringComparison]::OrdinalIgnoreCase)) {
            Write-Host "[Run-Dev] Stopping existing $ProcessName instance for this tree (PID $($proc.Id))..."
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            $deadline = [DateTime]::UtcNow.AddSeconds(5)
            while ([DateTime]::UtcNow -lt $deadline) {
                if (-not (Get-Process -Id $proc.Id -ErrorAction SilentlyContinue)) {
                    break
                }
                Start-Sleep -Milliseconds 100
            }
        }
    }
}

if (-not $NoBuild) {
    if (-not $NoKill) {
        Stop-ExactTreeProcess -ProcessName 'FluentTime' -TargetExePath $exePath
        Stop-ExactTreeProcess -ProcessName 'FluentTimeDaemon' -TargetExePath $daemonPath
    }

    Write-Host "[Run-Dev] Building ($roleLabel): dotnet $($buildArgs -join ' ')"
    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
    throw "[Run-Dev] Executable not found: $exePath (run without -NoBuild first)."
}
if (-not (Test-Path -LiteralPath $dllPath -PathType Leaf)) {
    throw "[Run-Dev] Native library not found: $dllPath (run without -SkipRust first)."
}
if ($WithDaemon -and -not (Test-Path -LiteralPath $daemonPath -PathType Leaf)) {
    throw "[Run-Dev] Daemon executable not found: $daemonPath (run without -SkipRust first)."
}

$prevDataDir = $env:FLUENTTIME_DATA_DIR
try {
    if ($effectiveDataDir) {
        New-Item -ItemType Directory -Force -Path $effectiveDataDir | Out-Null
        $env:FLUENTTIME_DATA_DIR = $effectiveDataDir
    } else {
        Remove-Item Env:FLUENTTIME_DATA_DIR -ErrorAction SilentlyContinue
    }

    if ($dataDirInheritedFromEnv) {
        Write-Warning "[Run-Dev] DataDir inherited from `$env:FLUENTTIME_DATA_DIR ($effectiveDataDir). Pass -UseProdData or -DataDir to override."
    }

    if ($WithDaemon) {
        Write-Host "[Run-Dev] Launching daemon $daemonPath (DataDir: $dataDirDisplay)"
        Start-Process -FilePath $daemonPath -WorkingDirectory $exeDir | Out-Null
        Start-Sleep -Milliseconds 300
    }

    Write-Host "[Run-Dev] Launching $exePath (DataDir: $dataDirDisplay)"
    Start-Process -FilePath $exePath -WorkingDirectory $exeDir | Out-Null
} finally {
    if ($null -ne $prevDataDir) {
        $env:FLUENTTIME_DATA_DIR = $prevDataDir
    } else {
        Remove-Item Env:FLUENTTIME_DATA_DIR -ErrorAction SilentlyContinue
    }
}
