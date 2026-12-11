param(
    [version] $Version = '1.1.0.0'
)

$ErrorActionPreference = 'Stop'
if ($Version.Build -lt 0 -or $Version.Revision -lt 0 -or
    @($Version.Major, $Version.Minor, $Version.Build, $Version.Revision).Where({ $_ -gt 65535 }).Count -gt 0) {
    throw 'Version must have four numeric components between 0 and 65535.'
}
$root = Split-Path -Parent $PSScriptRoot
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vsPath = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
if (-not $vsPath) { throw 'Visual Studio with MSBuild was not found.' }
$msbuild = Join-Path $vsPath 'MSBuild\Current\Bin\MSBuild.exe'
$inno = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (-not (Test-Path -LiteralPath $inno)) { throw 'Inno Setup 6 was not found.' }
$sdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$signTool = Get-ChildItem -LiteralPath $sdkBin -Filter signtool.exe -Recurse -File |
    Where-Object { $_.DirectoryName -match '\\x64$' } | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $signTool) { throw 'Windows SDK SignTool was not found.' }

# Build from an isolated copy. The release identity is separate from the
# original Store/development identity and cannot overwrite those installs.
$tag = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6)
$work = Join-Path $root "x64\installer-build\$tag"
$source = Join-Path $work 'source'
$payload = Join-Path $work 'payload'
$dist = Join-Path $root "dist\HDRImageViewer-$Version-test-$tag"
New-Item -ItemType Directory -Force -Path $source, $payload, $dist | Out-Null
foreach ($dir in @('DXRenderer', 'HDRImageViewerCS', '3rdparty', 'libheif-vcpkg', 'packages')) {
    New-Item -ItemType Directory -Force -Path (Join-Path $source $dir) | Out-Null
}
Get-ChildItem -LiteralPath (Join-Path $root 'DXRenderer') -File |
    Where-Object { $_.Extension -notin @('.pfx', '.user') } | Copy-Item -Destination (Join-Path $source 'DXRenderer')
foreach ($dir in @('Common', 'DirectXTex', 'RenderEffects')) {
    Copy-Item -LiteralPath (Join-Path $root "DXRenderer\$dir") -Destination (Join-Path $source 'DXRenderer') -Recurse
}
Get-ChildItem -LiteralPath (Join-Path $root 'HDRImageViewerCS') -File |
    Where-Object { $_.Extension -notin @('.pfx', '.user') } | Copy-Item -Destination (Join-Path $source 'HDRImageViewerCS')
foreach ($dir in @('Assets', 'Properties')) {
    Copy-Item -LiteralPath (Join-Path $root "HDRImageViewerCS\$dir") -Destination (Join-Path $source 'HDRImageViewerCS') -Recurse
}
Copy-Item -Path (Join-Path $root '3rdparty\*.txt') -Destination (Join-Path $source '3rdparty')
Copy-Item -LiteralPath (Join-Path $root 'NuGet.Config') -Destination $source
$codecName = 'vcpkg-export-20210528-221932.1.0.1'
$codecPackage = Join-Path $root "libheif-vcpkg\$codecName.nupkg"
Copy-Item -LiteralPath $codecPackage -Destination (Join-Path $source 'libheif-vcpkg')
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($codecPackage, (Join-Path $source "packages\$codecName"))
foreach ($name in @('openexr-msvc14-x64.2.2.0.7784', 'zlib-msvc-x64.1.2.11.8900', 'directxtex_uwp.2022.12.18.1')) {
    $existing = Join-Path $root "packages\$name"
    if (Test-Path -LiteralPath $existing) { Copy-Item -LiteralPath $existing -Destination (Join-Path $source 'packages') -Recurse }
}

$manifestPath = Join-Path $source 'HDRImageViewerCS\Package.appxmanifest'
$manifest = Get-Content -LiteralPath $manifestPath -Raw
$manifest = $manifest.Replace('Name="24700lepusmagnum.HDRandWCGImageViewer"', 'Name="HDRImageViewer.Community"')
$manifest = $manifest.Replace('Publisher="CN=DC282004-FA5B-46E0-8880-6E68BFA41465"', 'Publisher="CN=HDR Image Viewer Community"')
$manifest = $manifest.Replace('HDR + WCG Image Viewer', 'HDR Image Viewer')
$manifest = $manifest.Replace('<PublisherDisplayName>Simon Tao</PublisherDisplayName>', '<PublisherDisplayName>HDR Image Viewer Community</PublisherDisplayName>')
$manifest = $manifest.Replace('Alias="HDRImageViewer.exe"', 'Alias="HDRImageViewerCommunity.exe"')
$match = [regex]::Match($manifest, '<Identity\b[^>]*\bVersion="(?<version>[^"]+)"')
if (-not $match.Success -or $manifest -notmatch 'Name="HDRImageViewer\.Community"' -or
    $manifest -notmatch 'Publisher="CN=HDR Image Viewer Community"') { throw 'Could not prepare the release manifest.' }
$group = $match.Groups['version']
$manifest = $manifest.Substring(0, $group.Index) + $Version.ToString() + $manifest.Substring($group.Index + $group.Length)
[IO.File]::WriteAllText($manifestPath, $manifest, [Text.UTF8Encoding]::new($false))

$project = Join-Path $source 'HDRImageViewerCS\HDRImageViewerCS.csproj'
& $msbuild $project /restore /p:RestorePackagesConfig=true /p:Configuration=Release /p:Platform=x64 /p:AppxPackageSigningEnabled=false /p:AppxBundle=Never /p:AppxAutoIncrementPackageRevision=false /p:AppxSymbolPackageEnabled=false /p:AppxLogTelemetryFromSideloadingScript=false /m /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'The isolated Release build failed.' }
$testLayout = Get-ChildItem -LiteralPath (Join-Path $source 'HDRImageViewerCS\AppPackages') -Directory |
    Where-Object { $_.Name -like '*_Test' } | Select-Object -First 1
if (-not $testLayout) { throw 'The app package output directory was not found.' }
$package = Get-ChildItem -LiteralPath $testLayout.FullName -Filter '*.msix' -File | Select-Object -First 1
if (-not $package) { throw 'The x64 MSIX package was not produced.' }
Copy-Item -LiteralPath $package.FullName -Destination (Join-Path $payload 'HDRImageViewer.msix')
$dependencyDir = Join-Path $testLayout.FullName 'Dependencies\x64'
$dependencies = @('Microsoft.NET.Native.Framework.2.2.appx', 'Microsoft.NET.Native.Runtime.2.2.appx',
    'Microsoft.UI.Xaml.2.8.appx', 'Microsoft.VCLibs.x64.14.00.appx', 'Microsoft.VCLibs.x64.14.00.Desktop.appx')
foreach ($name in $dependencies) {
    $dependency = Join-Path $dependencyDir $name
    if (-not (Test-Path -LiteralPath $dependency)) { throw "Missing framework package: $name" }
    Copy-Item -LiteralPath $dependency -Destination $payload
}
Copy-Item -LiteralPath (Join-Path $root 'installer\Install-App.ps1') -Destination $payload

# Keep the private signing key in the current user's certificate store, never
# in the repository or installer. Reuse it so later test releases can update.
$subject = 'CN=HDR Image Viewer Community'
$friendly = 'HDR Image Viewer local test signing'
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object {
    $_.Subject -eq $subject -and $_.FriendlyName -eq $friendly -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30)
} | Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $subject -FriendlyName $friendly -CertStoreLocation 'Cert:\CurrentUser\My' `
        -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyUsage DigitalSignature -KeyExportPolicy Exportable `
        -NotAfter (Get-Date).AddYears(5) -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
}
Export-Certificate -Cert $cert -FilePath (Join-Path $payload 'HDRImageViewer.cer') -Type CERT | Out-Null
& $signTool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint (Join-Path $payload 'HDRImageViewer.msix')
if ($LASTEXITCODE -ne 0) { throw 'Signing the MSIX package failed.' }

& $inno "/DPayloadDir=$payload" "/DOutputDir=$dist" "/DAppVersion=$Version" "/DBuildTag=$tag" (Join-Path $root 'installer\HDRImageViewer.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }
$installer = Get-ChildItem -LiteralPath $dist -Filter '*.exe' -File | Select-Object -First 1
if (-not $installer) { throw 'The setup executable was not produced.' }
& $signTool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint $installer.FullName
if ($LASTEXITCODE -ne 0) { throw 'Signing the setup executable failed.' }
Copy-Item -LiteralPath (Join-Path $payload 'HDRImageViewer.cer') -Destination $dist
$hash = Get-FileHash -LiteralPath $installer.FullName -Algorithm SHA256
[IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS.txt'), $hash.Hash.ToLowerInvariant() + '  ' + $installer.Name + [Environment]::NewLine)
$readme = @'
HDR Image Viewer x64 测试版

运行同目录名称含 Setup 的安装程序。适用于 Windows 10 2004（19041）或更新版本的 x64 系统。
安装程序包含所需的 Microsoft 运行库，无需 Microsoft Store 或开发人员模式。

此测试包使用自签名证书。安装向导会说明并要求同意将公钥证书加入本机“受信任的人员”，
随后会出现 Windows 管理员授权提示。证书信任适用于本机所有用户。安装程序本身也不是
由公共 CA 签名，Windows 可能显示未知发布者或 SmartScreen 提示。

仅把安装程序、此说明、SHA256SUMS.txt 和可选的 .cer 公钥证书用于分发。
签名私钥保存在打包者的当前用户证书存储中，不在安装包中；不要上传或公开导出的 PFX。
保持同一签名证书及包身份，并提高版本号，才能让后续版本作为更新安装。
可以在 Windows 设置 > 应用中卸载 HDR Image Viewer；证书不会随卸载自动删除。

此构建用于测试。正式公开发布请替换为受信任的代码签名证书。
'@
[IO.File]::WriteAllText((Join-Path $dist '安装说明.txt'), $readme, [Text.UTF8Encoding]::new($true))
Write-Host "Installer: $($installer.FullName)"
Write-Host "SHA256: $($hash.Hash)"
Write-Host "Signing certificate thumbprint: $($cert.Thumbprint)"
Write-Host "Isolated build: $work"
