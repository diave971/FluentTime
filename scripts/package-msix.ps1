# 打包 Microsoft Store MSIX 安装包（支持单架构 .msix 与 x64+arm64 .msixbundle）
#
# 默认采用 Framework-Dependent（依赖微软商店托管的 Microsoft.WindowsAppRuntime.2 框架包），
# 避免随 MSIX 自包含分发体积庞大的专有运行时 DLL（可显著减小包体并降低 GPL-3.0 专有二进制分发风险）。
#
# 用法示例（Windows PowerShell 5.1，在 FluentTime 仓库根目录执行）：
#   1. 本地侧载验收（自动生成并签名开发证书）：
#      powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -GenerateDevCert
#   2. 正式提交 Microsoft Store（无签名包，需先填写 packaging\store.config.json）：
#      powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -Store
#   3. 打包 x64 + ARM64 合并包（.msixbundle，需本机已装 Rust aarch64-pc-windows-msvc 目标）：
#      powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -Store -Arch x64,arm64
#   4. 已有 publish 产物，跳过重新编译快速重打：
#      powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -GenerateDevCert -SkipPublish
#   5. 如需回退到自包含 Windows App SDK 运行时，可附加 -SelfContained。

[CmdletBinding()]
param(
    [string[]]$Arch = @('x64'),

    [switch]$Store,
    [switch]$SelfContained,
    [switch]$SkipPublish,
    [switch]$GenerateDevCert,
    [switch]$InstallCert,

    [string]$Cert,
    [string]$CertPassword = 'password',
    [string]$Version,
    [string]$IdentityName,
    [string]$Publisher,
    [string]$PublisherDisplayName,
    [string]$DisplayName
)

$ErrorActionPreference = 'Stop'
$repoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
Set-Location -LiteralPath $repoRoot

function Format-Size([long]$bytes) {
    if ($bytes -ge 1MB) { '{0:N2} MB' -f ($bytes / 1MB) } else { '{0:N0} KB' -f ($bytes / 1KB) }
}

function ConvertTo-MsixVersion([string]$raw, [bool]$requireZeroRevision = $false) {
    $clean = ($raw -replace '^[vV]', '').Split('+')[0].Split('-')[0]
    $parts = $clean.Split('.')
    if ($parts.Length -lt 3 -or $parts.Length -gt 4) {
        throw "无法将版本号转换为 MSIX 四段格式（Major.YYMM.Build.Revision）：$raw"
    }
    foreach ($p in $parts) {
        if ($p -notmatch '^\d+$') {
            throw "版本号包含非数字段：$raw"
        }
    }
    $revision = if ($parts.Length -eq 4) { [int]$parts[3] } else { 0 }
    if ($requireZeroRevision -and $revision -ne 0) {
        throw "Microsoft Store 要求 MSIX 第 4 位 Revision 必须为 0（当前为 $raw）。第 4 位非 0 的小版本仅用于 GitHub Release 或本地侧载；如需上架商店，请递增第 3 位并将第 4 位归 0。"
    }
    return "$($parts[0]).$($parts[1]).$($parts[2]).$revision"
}

# ---- 1. 校验 winapp CLI
$winappCmd = Get-Command 'winapp' -ErrorAction SilentlyContinue
if (-not $winappCmd) {
    Write-Host '错误：未找到 winapp CLI。请先安装：winget install Microsoft.winappcli' -ForegroundColor Red
    exit 1
}

# ---- 2. 优先读取 FluentTime.App.csproj 的四段版本号（回退 Cargo.toml）与 store.config.json
$projectVersion = $null
$csprojPath = Join-Path $repoRoot 'src\FluentTime.App\FluentTime.App.csproj'
if (Test-Path -LiteralPath $csprojPath -PathType Leaf) {
    $csprojRaw = Get-Content -LiteralPath $csprojPath -Raw -Encoding UTF8
    if ($csprojRaw -match '<Version\b[^>]*>([^<]+)</Version>') {
        $projectVersion = $Matches[1].Trim()
    }
}
if (-not $projectVersion) {
    $inSection = $false
    foreach ($line in Get-Content (Join-Path $repoRoot 'Cargo.toml') -Encoding UTF8) {
        $t = $line.Trim()
        if ($t -match '^\[.*\]$') { $inSection = ($t -eq '[workspace.package]'); continue }
        if ($inSection -and $t -match '^version\s*=\s*"([^"]+)"') { $projectVersion = $Matches[1]; break }
    }
}
if (-not $projectVersion) {
    throw '没能从 FluentTime.App.csproj 或 Cargo.toml 读到版本号'
}

$semver = if ([string]::IsNullOrWhiteSpace($Version)) { $projectVersion } else { $Version.Trim() -replace '^[vV]', '' }
$msixVersion = ConvertTo-MsixVersion $semver ([bool]$Store)

$configPath = Join-Path $repoRoot 'packaging\store.config.json'
if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
    throw "未找到商店配置文件：$configPath"
}
$storeCfg = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json

$finalIdentityName = if (-not [string]::IsNullOrWhiteSpace($IdentityName)) { $IdentityName } else { [string]$storeCfg.identityName }
$finalPublisher = if (-not [string]::IsNullOrWhiteSpace($Publisher)) { $Publisher } else { [string]$storeCfg.publisher }
$finalPublisherDisplay = if (-not [string]::IsNullOrWhiteSpace($PublisherDisplayName)) { $PublisherDisplayName } else { [string]$storeCfg.publisherDisplayName }
$finalDisplayName = if (-not [string]::IsNullOrWhiteSpace($DisplayName)) { $DisplayName } else { [string]$storeCfg.displayName }

if ($Store) {
    if ($finalPublisher -eq 'CN=FluentTimeDev' -or $finalPublisher -notmatch '^CN=.+') {
        Write-Host '错误：使用 -Store 模式打包前，请先在 packaging\store.config.json 中填入 Partner Center「产品标识」分配的真实 Publisher（例如 CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX）与 IdentityName。' -ForegroundColor Red
        exit 1
    }
    if ($GenerateDevCert -or -not [string]::IsNullOrWhiteSpace($Cert)) {
        Write-Host '错误：-Store 模式用于产出无签名商店包（微软商店审核通过后自动签名），不可同时指定 -GenerateDevCert 或 -Cert。' -ForegroundColor Red
        exit 1
    }
}

$parsedArch = @(
    $Arch |
        ForEach-Object { $_ -split '[,\s]+' } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        ForEach-Object { $_.Trim().ToLowerInvariant() }
)
if ($parsedArch.Count -eq 0) {
    throw '必须至少指定一个目标架构（x64 或 arm64）'
}
foreach ($itemArch in $parsedArch) {
    if ($itemArch -notin @('x64', 'arm64')) {
        throw "不支持的目标架构：$itemArch（仅支持 x64、arm64）"
    }
}
$uniqueArch = @($parsedArch | Select-Object -Unique)
$runtimeMode = if ($SelfContained) { 'Self-Contained' } else { 'Framework-Dependent (Microsoft.WindowsAppRuntime.2)' }
Write-Host "==> FluentTime MSIX 打包 (v$semver / MSIX $msixVersion, Arch: $($uniqueArch -join ', '), Mode: $(if ($Store) { 'Microsoft Store (无签名)' } else { '本地侧载测试' }))" -ForegroundColor Cyan
Write-Host "    Runtime  : $runtimeMode"
Write-Host "    Identity : $finalIdentityName"
Write-Host "    Publisher: $finalPublisher ($finalPublisherDisplay)"

$manifestTemplatePath = Join-Path $repoRoot 'packaging\Package.appxmanifest'
$storeAssetsDir = Join-Path $repoRoot 'packaging\Assets'
$storeStringsDir = Join-Path $repoRoot 'packaging\Strings'
if (-not (Test-Path -LiteralPath $manifestTemplatePath -PathType Leaf)) {
    throw "未找到清单模板：$manifestTemplatePath"
}
if (-not (Test-Path -LiteralPath (Join-Path $storeAssetsDir 'Square150x150Logo.png') -PathType Leaf)) {
    throw "未找到 MSIX 图标资产目录：$storeAssetsDir（请先运行 winapp manifest update-assets）"
}
$requiredWidgetPreviews = @(
    'Widgets\RingPreview_Light.png',
    'Widgets\RingPreview_Dark.png',
    'Widgets\BarsPreview_Light.png',
    'Widgets\BarsPreview_Dark.png',
    'Widgets\TrendsPreview_Light.png',
    'Widgets\TrendsPreview_Dark.png',
    'Widgets\InputPreview_Light.png',
    'Widgets\InputPreview_Dark.png'
)
foreach ($widgetPreview in $requiredWidgetPreviews) {
    $wpPath = Join-Path $storeAssetsDir $widgetPreview
    if (-not (Test-Path -LiteralPath $wpPath -PathType Leaf)) {
        throw "未找到小组件预览图：$wpPath"
    }
}
if (-not (Test-Path -LiteralPath $storeStringsDir -PathType Container)) {
    throw "未找到多语言清单字符串目录：$storeStringsDir"
}

# ---- 3. 逐架构构建 Native AOT 发布并整理干净 staging 目录
$stagingRoot = Join-Path $repoRoot 'packaging\.staging'
if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stagingRoot | Out-Null

$stagingDirs = New-Object System.Collections.Generic.List[string]
foreach ($a in $uniqueArch) {
    $platform = if ($a -eq 'arm64') { 'ARM64' } else { 'x64' }
    $rid = "win-$a"
    $publishDir = Join-Path $stagingRoot "_publish-$a"

    if (-not $SkipPublish) {
        Write-Host "==> dotnet publish ($rid Release Native AOT, $runtimeMode)" -ForegroundColor Cyan
        $pkgType = if ($SelfContained) { 'None' } else { 'MSIX' }
        $sdkSelfContained = if ($SelfContained) { 'true' } else { 'false' }
        $publishArgs = @(
            'publish',
            'src\FluentTime.App\FluentTime.App.csproj',
            '-c', 'Release',
            '-r', $rid,
            "-p:Platform=$platform",
            '-p:PublishAot=true',
            "-p:WindowsPackageType=$pkgType",
            "-p:WindowsAppSDKSelfContained=$sdkSelfContained",
            '-p:DebugType=none',
            '-p:DebugSymbols=false',
            "-p:Version=$semver",
            "-p:AssemblyVersion=$msixVersion",
            "-p:FileVersion=$msixVersion",
            '-o', $publishDir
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
            throw "dotnet publish ($rid) 失败，退出码：$exitCode"
        }
        if ($ilWarnings.Count -gt 0) {
            throw "检测到 $($ilWarnings.Count) 条 IL2*/IL3* AOT 警告，拒绝打包。"
        }
    } else {
        $publishDir = Join-Path $repoRoot "src\FluentTime.App\bin\$platform\Release\net10.0-windows10.0.22621.0\$rid\publish"
    }

    $requiredFiles = @(
        'FluentTime.exe',
        'FluentTimeDaemon.exe',
        'fluenttime_ffi.dll',
        'Microsoft.Graphics.Canvas.dll'
    )
    if ($SelfContained) {
        $requiredFiles += 'FluentTime.exe.manifest'
    }
    foreach ($f in $requiredFiles) {
        $p = Join-Path $publishDir $f
        if (-not (Test-Path -LiteralPath $p -PathType Leaf)) {
            throw "发布产物缺失：$p"
        }
    }

    $stageDir = Join-Path $stagingRoot $a
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

    Write-Host "==> 准备 staging 目录 ($a)" -ForegroundColor Cyan
    $roboArgs = @(
        $publishDir,
        $stageDir,
        '/E',
        '/NFL', '/NDL', '/NJH', '/NJS', '/NP',
        '/XF', '*.pdb', 'fluenttime_ffi.pdb'
    )
    & robocopy @roboArgs | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy 复制 publish 目录失败（exit $LASTEXITCODE）"
    }

    # Framework-Dependent 模式下，移除未使用的 Win2D 重复副本及元包传递带入的未用专有原生 DLL（WebView2 / AI / ONNX / DirectML / Bootstrap）
    $runtimesWin2d = Join-Path $stageDir "runtimes\$rid\native\Microsoft.Graphics.Canvas.dll"
    if (Test-Path -LiteralPath $runtimesWin2d -PathType Leaf) {
        Remove-Item -LiteralPath $runtimesWin2d -Force
    }
    if (-not $SelfContained) {
        $unusedTransitiveDlls = @(
            'DirectML.dll',
            'onnxruntime.dll',
            'Microsoft.Windows.AI.MachineLearning.dll',
            'Microsoft.Web.WebView2.Core.dll',
            'WebView2Loader.dll',
            'Microsoft.WindowsAppRuntime.Bootstrap.dll',
            'Microsoft.Windows.ApplicationModel.Background.UniversalBGTask.dll'
        )
        foreach ($unused in $unusedTransitiveDlls) {
            $unusedPath = Join-Path $stageDir $unused
            if (Test-Path -LiteralPath $unusedPath -PathType Leaf) {
                Remove-Item -LiteralPath $unusedPath -Force
            }
        }
    }
    # 清理空 runtimes 目录
    $runtimesDir = Join-Path $stageDir 'runtimes'
    if (Test-Path -LiteralPath $runtimesDir -PathType Container) {
        Get-ChildItem -LiteralPath $runtimesDir -Recurse -Directory |
            Sort-Object { $_.FullName.Length } -Descending |
            Where-Object { (Get-ChildItem -LiteralPath $_.FullName -Force).Count -eq 0 } |
            Remove-Item -Force
        if ((Get-ChildItem -LiteralPath $runtimesDir -Force).Count -eq 0) {
            Remove-Item -LiteralPath $runtimesDir -Force
        }
    }

    # 覆盖/合并 MSIX 规范多尺寸图标到 staging\Assets
    $stageAssets = Join-Path $stageDir 'Assets'
    New-Item -ItemType Directory -Force -Path $stageAssets | Out-Null
    Copy-Item -Path (Join-Path $storeAssetsDir '*') -Destination $stageAssets -Recurse -Force

    # 随包附带 GPL-3.0 协议、第三方许可声明与隐私政策（满足 GPL-3.0 与商店审核要求）
    foreach ($doc in @('LICENSE', 'THIRD-PARTY-NOTICES.txt', 'PRIVACY.md')) {
        $docSrc = Join-Path $repoRoot $doc
        if (Test-Path -LiteralPath $docSrc -PathType Leaf) {
            Copy-Item -LiteralPath $docSrc -Destination (Join-Path $stageDir $doc) -Force
        }
    }

    # 渲染当前架构的 AppxManifest.xml（直接命名为 AppxManifest.xml，避免包内同时残留 Package.appxmanifest）
    [xml]$xml = Get-Content -LiteralPath $manifestTemplatePath -Raw -Encoding UTF8
    $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $ns.AddNamespace('m', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $ns.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')

    $identityNode = $xml.SelectSingleNode('/m:Package/m:Identity', $ns)
    $identityNode.SetAttribute('Name', $finalIdentityName)
    $identityNode.SetAttribute('Publisher', $finalPublisher)
    $identityNode.SetAttribute('Version', $msixVersion)
    $identityNode.SetAttribute('ProcessorArchitecture', $a)

    $displayNode = $xml.SelectSingleNode('/m:Package/m:Properties/m:DisplayName', $ns)
    $displayNode.InnerText = $finalDisplayName
    $pubDisplayNode = $xml.SelectSingleNode('/m:Package/m:Properties/m:PublisherDisplayName', $ns)
    $pubDisplayNode.InnerText = $finalPublisherDisplay

    $visualNode = $xml.SelectSingleNode('/m:Package/m:Applications/m:Application/uap:VisualElements', $ns)
    if ($visualNode) {
        $visualNode.SetAttribute('DisplayName', $finalDisplayName)
    }

    if ($SelfContained) {
        $depNode = $xml.SelectSingleNode('/m:Package/m:Dependencies/m:PackageDependency[@Name="Microsoft.WindowsAppRuntime.2"]', $ns)
        if ($depNode) {
            [void]$depNode.ParentNode.RemoveChild($depNode)
        }
    }

    $stageManifest = Join-Path $stageDir 'AppxManifest.xml'
    $xmlSettings = New-Object System.Xml.XmlWriterSettings
    $xmlSettings.Indent = $true
    $xmlSettings.Encoding = New-Object System.Text.UTF8Encoding($false)
    $writer = [System.Xml.XmlWriter]::Create($stageManifest, $xmlSettings)
    try {
        $xml.Save($writer)
    } finally {
        $writer.Dispose()
    }

    # 合并生成完整 resources.pri（同时索引商店多尺寸 Assets 图标、6 语言清单 .resw 与 FluentTime.pri 资源）
    $priWorkDir = Join-Path $stagingRoot "_pri-$a"
    New-Item -ItemType Directory -Force -Path $priWorkDir | Out-Null

    $assetsListPath = Join-Path $priWorkDir 'assets.resfiles'
    Get-ChildItem -LiteralPath $storeAssetsDir -Recurse -Filter '*.png' |
        ForEach-Object { "Assets\$($_.FullName.Substring($storeAssetsDir.Length + 1))" } |
        Set-Content -LiteralPath $assetsListPath -Encoding ASCII

    # 暂存 .resw 到 staging\Strings 供 makepri 按目录语言限定符索引，编译完成后删除原始 .resw
    $stageStrings = Join-Path $stageDir 'Strings'
    Copy-Item -LiteralPath $storeStringsDir -Destination $stageStrings -Recurse -Force
    $reswListPath = Join-Path $priWorkDir 'strings.resfiles'
    Get-ChildItem -LiteralPath $stageStrings -Recurse -Filter '*.resw' |
        ForEach-Object { $_.FullName.Substring($stageDir.Length + 1) } |
        Set-Content -LiteralPath $reswListPath -Encoding ASCII

    $fluentPriPath = Join-Path $stageDir 'FluentTime.pri'
    $hasFluentPri = Test-Path -LiteralPath $fluentPriPath -PathType Leaf
    $priIndexXml = ''
    if ($hasFluentPri) {
        $priListPath = Join-Path $priWorkDir 'pri.resfiles'
        Set-Content -LiteralPath $priListPath -Value 'FluentTime.pri' -Encoding ASCII
        $priIndexXml = @"
  <index root="\" startIndexAt="$priListPath">
    <default>
      <qualifier name="Language" value="zh-CN" />
      <qualifier name="Contrast" value="standard" />
      <qualifier name="Scale" value="100" />
      <qualifier name="HomeRegion" value="001" />
      <qualifier name="TargetSize" value="256" />
      <qualifier name="LayoutDirection" value="LTR" />
      <qualifier name="Theme" value="dark" />
      <qualifier name="AlternateForm" value="" />
      <qualifier name="DXFeatureLevel" value="DX9" />
      <qualifier name="Configuration" value="" />
      <qualifier name="DeviceFamily" value="Universal" />
      <qualifier name="Custom" value="" />
    </default>
    <indexer-config type="resfiles" qualifierDelimiter="." />
    <indexer-config type="PRI" />
    <indexer-config type="priinfo" emitStrings="true" emitPaths="true" emitEmbeddedData="true" />
  </index>
"@
    }

    $priConfigPath = Join-Path $priWorkDir 'priconfig.xml'
    @"
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<resources targetOsVersion="10.0.0" majorVersion="1">
  <index root="\" startIndexAt="$assetsListPath">
    <default>
      <qualifier name="Language" value="zh-CN" />
      <qualifier name="Contrast" value="standard" />
      <qualifier name="Scale" value="100" />
      <qualifier name="HomeRegion" value="001" />
      <qualifier name="TargetSize" value="256" />
      <qualifier name="LayoutDirection" value="LTR" />
      <qualifier name="Theme" value="dark" />
      <qualifier name="AlternateForm" value="" />
      <qualifier name="DXFeatureLevel" value="DX9" />
      <qualifier name="Configuration" value="" />
      <qualifier name="DeviceFamily" value="Universal" />
      <qualifier name="Custom" value="" />
    </default>
    <indexer-config type="resfiles" qualifierDelimiter="." />
    <indexer-config type="folder" foldernameAsQualifier="true" filenameAsQualifier="true" qualifierDelimiter="." />
  </index>
  <index root="\" startIndexAt="$reswListPath">
    <default>
      <qualifier name="Language" value="zh-CN" />
      <qualifier name="Contrast" value="standard" />
      <qualifier name="Scale" value="100" />
      <qualifier name="HomeRegion" value="001" />
      <qualifier name="TargetSize" value="256" />
      <qualifier name="LayoutDirection" value="LTR" />
      <qualifier name="Theme" value="dark" />
      <qualifier name="AlternateForm" value="" />
      <qualifier name="DXFeatureLevel" value="DX9" />
      <qualifier name="Configuration" value="" />
      <qualifier name="DeviceFamily" value="Universal" />
      <qualifier name="Custom" value="" />
    </default>
    <indexer-config type="resfiles" qualifierDelimiter="." />
    <indexer-config type="folder" foldernameAsQualifier="true" filenameAsQualifier="true" qualifierDelimiter="." />
    <indexer-config type="RESW" convertDotsToSlashes="true" />
  </index>
$priIndexXml
</resources>
"@ | Set-Content -LiteralPath $priConfigPath -Encoding UTF8

    Write-Host "==> 合并生成 resources.pri ($a)" -ForegroundColor Cyan
    $mergedPriPath = Join-Path $stageDir 'resources.pri'
    & winapp tool makepri new /pr $stageDir /cf $priConfigPath /mn $stageManifest /of $mergedPriPath /o
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $mergedPriPath -PathType Leaf)) {
        throw "makepri 合并生成 resources.pri 失败（exit $LASTEXITCODE）"
    }

    # 移除已被编译进 resources.pri 的原始 .resw 目录与顶层零散 .pri 文件
    if (Test-Path -LiteralPath $stageStrings) {
        Remove-Item -LiteralPath $stageStrings -Recurse -Force
    }
    Get-ChildItem -LiteralPath $stageDir -Filter '*.pri' |
        Where-Object { $_.Name -ine 'resources.pri' } |
        Remove-Item -Force

    $stagingDirs.Add($stageDir)
}

# ---- 4. 调用 winapp package 生成 .msix 或 .msixbundle
$distDir = Join-Path $repoRoot 'dist'
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

$isBundle = $stagingDirs.Count -gt 1
$suffix = if ($Store) { '-store' } else { '' }
$outExt = if ($isBundle) { '.msixbundle' } else { '.msix' }
$archTag = if ($isBundle) { ($uniqueArch -join '_') } else { $uniqueArch[0] }
$outFile = Join-Path $distDir "FluentTime-$msixVersion-$archTag$suffix$outExt"

$packArgs = New-Object System.Collections.Generic.List[string]
$packArgs.Add('package')
foreach ($d in $stagingDirs) {
    $packArgs.Add($d)
}
$packArgs.Add('--output')
$packArgs.Add($outFile)
$packArgs.Add('--skip-pri')

if ($Store) {
    $packArgs.Add('--no-sign')
} elseif (-not [string]::IsNullOrWhiteSpace($Cert)) {
    $packArgs.Add('--cert')
    $packArgs.Add($Cert)
    $packArgs.Add('--cert-password')
    $packArgs.Add($CertPassword)
} elseif ($GenerateDevCert) {
    $devCertPath = Join-Path $repoRoot 'packaging\devcert.pfx'
    $needGenerateCert = -not (Test-Path -LiteralPath $devCertPath -PathType Leaf)
    if (-not $needGenerateCert) {
        try {
            $secPwd = ConvertTo-SecureString -String $CertPassword -AsPlainText -Force
            $pfx = Get-PfxData -FilePath $devCertPath -Password $secPwd -ErrorAction Stop
            $certSubject = ($pfx.EndEntityCertificates | Select-Object -First 1).Subject
            if (-not [string]::Equals($certSubject, $finalPublisher, [System.StringComparison]::OrdinalIgnoreCase)) {
                Write-Host "==> 检测到现有 packaging\devcert.pfx 主题 ($certSubject) 与当前 Publisher ($finalPublisher) 不匹配，正在重建测试证书" -ForegroundColor Yellow
                Remove-Item -LiteralPath $devCertPath -Force
                $needGenerateCert = $true
            }
        } catch {
            Write-Host "==> 无法校验现有 packaging\devcert.pfx，正在重新生成测试证书" -ForegroundColor Yellow
            Remove-Item -LiteralPath $devCertPath -Force -ErrorAction SilentlyContinue
            $needGenerateCert = $true
        }
    }
    if ($needGenerateCert) {
        Write-Host '==> 生成本地测试签名证书 packaging\devcert.pfx' -ForegroundColor Cyan
        & winapp cert generate --manifest (Join-Path $stagingDirs[0] 'AppxManifest.xml') --output $devCertPath --password $CertPassword
        if ($LASTEXITCODE -ne 0) {
            throw "winapp cert generate 失败（exit $LASTEXITCODE）"
        }
    }
    if ($InstallCert) {
        Write-Host '==> 安装并信任本地测试证书（需管理员权限）' -ForegroundColor Cyan
        & winapp cert install $devCertPath --password $CertPassword
        if ($LASTEXITCODE -ne 0) {
            throw "winapp cert install 失败（exit $LASTEXITCODE）"
        }
    }
    $packArgs.Add('--cert')
    $packArgs.Add($devCertPath)
    $packArgs.Add('--cert-password')
    $packArgs.Add($CertPassword)
} else {
    $packArgs.Add('--no-sign')
}

Write-Host "==> winapp $($packArgs -join ' ')" -ForegroundColor Cyan
& winapp @packArgs
if ($LASTEXITCODE -ne 0) {
    throw "winapp package 失败（exit $LASTEXITCODE）"
}

if (-not (Test-Path -LiteralPath $outFile -PathType Leaf)) {
    throw "未找到输出的 MSIX 文件：$outFile"
}

$item = Get-Item -LiteralPath $outFile
$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $fs = [System.IO.File]::OpenRead($outFile)
    try {
        $sha256 = ([System.BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-', '').ToLowerInvariant()
    } finally {
        $fs.Dispose()
    }
} finally {
    $sha.Dispose()
}

if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host '==> MSIX 打包完成' -ForegroundColor Green
Write-Host "    模式  : $runtimeMode"
Write-Host "    文件  : $($item.FullName)"
Write-Host "    大小  : $(Format-Size $item.Length)"
Write-Host "    SHA256: $sha256"
if ($Store) {
    Write-Host ''
    Write-Host '下一步：前往 Microsoft Partner Center → Apps and games → FluentTime → Packages 上传此文件。' -ForegroundColor Cyan
} elseif ($GenerateDevCert -or -not [string]::IsNullOrWhiteSpace($Cert)) {
    Write-Host ''
    Write-Host '本地侧载测试命令：' -ForegroundColor Cyan
    Write-Host "    Add-AppxPackage `"$($item.FullName)`""
    Write-Host '（若首次安装报证书不受信任，请以管理员身份运行：winapp cert install packaging\devcert.pfx）'
}
exit 0
