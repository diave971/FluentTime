# 准备发版：一键原子同步全仓版本号 → 更新 Cargo.lock → 提交 → 打标签。
# 版本号规范：v大版本.年份|月份.递增版本.递增小版本（四段式，例如 1.2701.1.0 或 1.2701.1.1）。
#   - Git Tag / GitHub Release / .csproj / Package.appxmanifest / 应用内关于页：完整四段版本（如 1.2701.1.0）
#   - Cargo.toml / Cargo.lock：受 Cargo SemVer 限制，自动取前三段（如 1.2701.1）
#   - Microsoft Store 要求第 4 位为 0；非 0 小版本仅用于 GitHub Release 或本地侧载。
# 不会自动推送，确认无误后推送标签即由 GitHub Actions 自动构建双架构安装包并发布。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/release.ps1 1.2701.1.0
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/release.ps1 1.2701.1.1
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/release.ps1 1.2701.1.0-beta.1
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/release.ps1 1.2701.1.0 -DryRun
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/release.ps1 1.2701.1.0 -NoCommit

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Version,

    [switch]$NoCommit,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
Set-Location -LiteralPath $root

$Version = $Version.Trim() -replace '^[vV]', ''
if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)\.(\d+)(-[0-9A-Za-z.-]+)?$') {
    Write-Host "版本号格式不对：$Version（请使用四段式：大版本.YYMM.递增版本.递增小版本，例如 1.2701.1.0 或 1.2701.1.0-beta.1）" -ForegroundColor Red
    exit 1
}

$major = [int]$Matches[1]
$minor = [int]$Matches[2]
$patch = [int]$Matches[3]
$revision = [int]$Matches[4]
$prerelease = if ($Matches[5]) { $Matches[5] } else { '' }
foreach ($seg in @($major, $minor, $patch, $revision)) {
    if ($seg -lt 0 -or $seg -gt 65535) {
        Write-Host "版本号数值段超出 Windows AssemblyVersion / MSIX 限制（0..65535）：$Version" -ForegroundColor Red
        exit 1
    }
}
$fourPartVersion = "$major.$minor.$patch.$revision"
$cargoVersion = "$major.$minor.$patch$prerelease"

if (-not $DryRun -and -not $NoCommit) {
    $dirty = & git status --porcelain
    if ($LASTEXITCODE -ne 0) {
        Write-Host '错误：无法检查 git 工作区状态' -ForegroundColor Red
        exit 1
    }
    if ($dirty) {
        Write-Host '工作区有未提交的改动，请先提交或暂存（或使用 -NoCommit / -DryRun）' -ForegroundColor Red
        exit 1
    }

    $prevPref = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & git rev-parse --verify --quiet "refs/tags/v$Version" *> $null
        $tagExists = ($LASTEXITCODE -eq 0)
    } finally {
        $ErrorActionPreference = $prevPref
    }
    if ($tagExists) {
        Write-Host "标签 v$Version 已存在，请更换版本号或先清理旧标签" -ForegroundColor Red
        exit 1
    }
}

function Read-Utf8FileWithMeta([string]$fullPath) {
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        throw "目标文件不存在：$fullPath"
    }
    $bytes = [System.IO.File]::ReadAllBytes($fullPath)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $offset = if ($hasBom) { 3 } else { 0 }
    $text = [System.Text.Encoding]::UTF8.GetString($bytes, $offset, $bytes.Length - $offset)
    return @{
        Bytes  = $bytes
        HasBom = $hasBom
        Text   = $text
    }
}

function Update-RegexMatch {
    param(
        [string]$Content,
        [string]$Pattern,
        [string]$NewValue,
        [string]$Label,
        [bool]$Required = $true
    )

    $regex = New-Object System.Text.RegularExpressions.Regex($Pattern)
    $matchesFound = $regex.Matches($Content)
    if ($matchesFound.Count -eq 0) {
        if ($Required) {
            throw "未能在 $Label 中匹配到预期版本号字段"
        }
        return @{
            Matched = $false
            OldValue = $null
            Content = $Content
        }
    }
    if ($matchesFound.Count -gt 1 -and $Required) {
        throw "在 $Label 中匹配到 $($matchesFound.Count) 处版本号字段（期望唯一匹配），拒绝盲目替换"
    }

    $oldValue = $matchesFound[0].Groups[2].Value
    $evaluator = [System.Text.RegularExpressions.MatchEvaluator]{
        param($m)
        return $m.Groups[1].Value + $NewValue + $m.Groups[3].Value
    }
    $updated = $regex.Replace($Content, $evaluator, 1)
    return @{
        Matched  = $true
        OldValue = $oldValue
        Content  = $updated
    }
}

function Update-CargoWorkspaceVersion([string]$content, [string]$newVersion) {
    $tokens = [regex]::Split($content, '(\r?\n)')
    $inSection = $false
    $replaced = $false
    $oldVersion = $null

    for ($i = 0; $i -lt $tokens.Length; $i++) {
        $tok = $tokens[$i]
        if ($tok -eq "`r`n" -or $tok -eq "`n") { continue }
        $trimmed = $tok.Trim()
        if ($trimmed -match '^\[.*\]$') {
            $inSection = ($trimmed -eq '[workspace.package]')
            continue
        }
        if ($inSection -and $tok -match '^(\s*version\s*=\s*")([^"]+)(".*)$') {
            $oldVersion = $Matches[2]
            $tokens[$i] = $Matches[1] + $newVersion + $Matches[3]
            $replaced = $true
            break
        }
    }

    if (-not $replaced) {
        throw '未能在 Cargo.toml 的 [workspace.package] 中找到 version 字段'
    }

    return @{
        OldValue = $oldVersion
        Content  = ($tokens -join '')
    }
}

# ---- 1. 预读取并规划全部原子更新（任意文件缺失或模式不匹配均在写盘前中止）
$plannedWrites = New-Object System.Collections.Generic.List[hashtable]
$changeNotes = New-Object System.Collections.Generic.List[string]
$backups = New-Object 'System.Collections.Generic.Dictionary[string, byte[]]'
$stagedRelPaths = New-Object System.Collections.Generic.List[string]

function Add-PlannedWrite([string]$relPath, [hashtable]$meta, [string]$newText, [string]$note) {
    $fullPath = Join-Path $root $relPath
    if (-not $backups.ContainsKey($fullPath)) {
        $backups.Add($fullPath, $meta.Bytes)
    }
    $plannedWrites.Add(@{
        RelPath  = $relPath
        FullPath = $fullPath
        HasBom   = $meta.HasBom
        Text     = $newText
    })
    $changeNotes.Add("  $relPath : $note")
    if (-not $stagedRelPaths.Contains($relPath)) {
        $stagedRelPaths.Add($relPath)
    }
}

# 1.1 Cargo.toml（受 Cargo SemVer 语法限制，取前三段 + 可选预发布后缀）
$cargoRel = 'Cargo.toml'
$cargoMeta = Read-Utf8FileWithMeta (Join-Path $root $cargoRel)
$cargoRes = Update-CargoWorkspaceVersion $cargoMeta.Text $cargoVersion
Add-PlannedWrite $cargoRel $cargoMeta $cargoRes.Content "$($cargoRes.OldValue) -> $cargoVersion"

# 1.2 src/FluentTime.App/FluentTime.App.csproj
$csprojRel = 'src/FluentTime.App/FluentTime.App.csproj'
$csprojMeta = Read-Utf8FileWithMeta (Join-Path $root $csprojRel)
$csprojText = $csprojMeta.Text
$r1 = Update-RegexMatch -Content $csprojText -Pattern '(<Version\b[^>]*>)([^<]*)(</Version>)' -NewValue $Version -Label "$csprojRel (<Version>)"
$csprojText = $r1.Content
$r2 = Update-RegexMatch -Content $csprojText -Pattern '(<AssemblyVersion\b[^>]*>)([^<]*)(</AssemblyVersion>)' -NewValue $fourPartVersion -Label "$csprojRel (<AssemblyVersion>)"
$csprojText = $r2.Content
$r3 = Update-RegexMatch -Content $csprojText -Pattern '(<FileVersion\b[^>]*>)([^<]*)(</FileVersion>)' -NewValue $fourPartVersion -Label "$csprojRel (<FileVersion>)"
$csprojText = $r3.Content
Add-PlannedWrite $csprojRel $csprojMeta $csprojText "Version $($r1.OldValue) -> $Version, Assembly/FileVersion $($r2.OldValue) -> $fourPartVersion"

# 1.3 packaging/Package.appxmanifest
$manifestRel = 'packaging/Package.appxmanifest'
$manifestMeta = Read-Utf8FileWithMeta (Join-Path $root $manifestRel)
$manifestRes = Update-RegexMatch -Content $manifestMeta.Text -Pattern '(?s)(<Identity\b[^>]*?\bVersion=")([^"]+)(")' -NewValue $fourPartVersion -Label "$manifestRel (Identity.Version)"
Add-PlannedWrite $manifestRel $manifestMeta $manifestRes.Content "$($manifestRes.OldValue) -> $fourPartVersion"

# 1.4 src/FluentTime.App/Interop/Dtos.cs
$dtosRel = 'src/FluentTime.App/Interop/Dtos.cs'
$dtosMeta = Read-Utf8FileWithMeta (Join-Path $root $dtosRel)
$dtosRes = Update-RegexMatch -Content $dtosMeta.Text -Pattern '(\[JsonPropertyName\("version"\)\]\s+public\s+string\s+Version\s*\{\s*get;\s*set;\s*\}\s*=\s*")([^"]+)(";)' -NewValue $Version -Label "$dtosRel (SettingsDto.Version)"
Add-PlannedWrite $dtosRel $dtosMeta $dtosRes.Content "$($dtosRes.OldValue) -> $Version"

# 1.5 可选联动文件（存在且匹配时一并同步，避免关于页回退版本号与文档示例漂移）
$settingsRel = 'src/FluentTime.App/Components/Settings/SettingsPage.cs'
$settingsFull = Join-Path $root $settingsRel
if (Test-Path -LiteralPath $settingsFull -PathType Leaf) {
    $settingsMeta = Read-Utf8FileWithMeta $settingsFull
    $settingsRes = Update-RegexMatch -Content $settingsMeta.Text -Pattern '(const\s+string\s+fallbackVersion\s*=\s*")(\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?)(";)' -NewValue $Version -Label $settingsRel -Required $false
    if ($settingsRes.Matched) {
        Add-PlannedWrite $settingsRel $settingsMeta $settingsRes.Content "$($settingsRes.OldValue) -> $Version"
    }
}

$storeDocRel = 'packaging/STORE_SUBMISSION.md'
$storeDocFull = Join-Path $root $storeDocRel
if ($revision -eq 0 -and (Test-Path -LiteralPath $storeDocFull -PathType Leaf)) {
    $storeDocMeta = Read-Utf8FileWithMeta $storeDocFull
    $storeDocRes = Update-RegexMatch -Content $storeDocMeta.Text -Pattern '(FluentTime-)(\d+\.\d+\.\d+\.\d+)(-x64\.msix)' -NewValue $fourPartVersion -Label $storeDocRel -Required $false
    if ($storeDocRes.Matched) {
        Add-PlannedWrite $storeDocRel $storeDocMeta $storeDocRes.Content "$($storeDocRes.OldValue) -> $fourPartVersion"
    }
}

# 1.6 备份 Cargo.lock 以便出错时原子回滚
$lockRel = 'Cargo.lock'
$lockFull = Join-Path $root $lockRel
if (-not (Test-Path -LiteralPath $lockFull -PathType Leaf)) {
    throw "未找到 $lockRel"
}
$backups.Add($lockFull, [System.IO.File]::ReadAllBytes($lockFull))
$stagedRelPaths.Add($lockRel)

Write-Host "==> 目标发布版本：v$Version（四段 Assembly/MSIX：$fourPartVersion；Cargo SemVer：$cargoVersion）" -ForegroundColor Cyan
if ($revision -ne 0) {
    Write-Host "注意：第 4 段小版本为 $revision（非 0），仅适用于 GitHub Release / 本地侧载，不可直接提交 Microsoft Store。" -ForegroundColor Yellow
}
foreach ($note in $changeNotes) {
    Write-Host $note
}
Write-Host "  Cargo.lock : cargo update --workspace --offline"

if ($DryRun) {
    Write-Host ''
    Write-Host '[DryRun] 校验全部通过，未修改任何文件。' -ForegroundColor Green
    exit 0
}

# ---- 2. 原子写盘 + 更新 Cargo.lock（任意步骤失败即按原始字节全量回滚）
try {
    foreach ($item in $plannedWrites) {
        $enc = New-Object System.Text.UTF8Encoding($item.HasBom)
        [System.IO.File]::WriteAllText($item.FullPath, $item.Text, $enc)
    }

    Write-Host '==> cargo update --workspace --offline' -ForegroundColor Cyan
    $prevPref = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & cargo update --workspace --offline
        $cargoExit = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevPref
    }
    if ($cargoExit -ne 0) {
        throw "cargo update --workspace --offline 失败（exit $cargoExit）"
    }
} catch {
    Write-Host "失败，正在原子回滚所有已修改文件：$($_.Exception.Message)" -ForegroundColor Red
    foreach ($kv in $backups.GetEnumerator()) {
        [System.IO.File]::WriteAllBytes($kv.Key, $kv.Value)
    }
    exit 1
}

if ($NoCommit) {
    Write-Host ''
    Write-Host "已完成版本号同步（v$Version，未执行 git commit / tag）。修改文件：" -ForegroundColor Green
    foreach ($rel in $stagedRelPaths) {
        Write-Host "    $rel"
    }
    exit 0
}

# ---- 3. 提交并打标签
& git add -- @stagedRelPaths
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& git commit -m "chore(release): v$Version"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& git tag "v$Version"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ''
Write-Host "已原子同步全仓版本号、提交并打好标签 v$Version。确认无误后推送：" -ForegroundColor Green
Write-Host "    git push origin main v$Version"
exit 0
