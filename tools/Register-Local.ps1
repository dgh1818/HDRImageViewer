param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio Installer / vswhere was not found.' }
$vsPath = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
if (-not $vsPath) { throw 'A Visual Studio installation with MSBuild was not found.' }
$msbuild = Join-Path $vsPath 'MSBuild\Current\Bin\MSBuild.exe'
$project = Join-Path $projectRoot 'HDRImageViewerCS\HDRImageViewerCS.csproj'

# The native projects still use packages.config. Unpack the repository's
# self-contained codec package if a clean checkout has not restored it yet.
$codecDir = Join-Path $projectRoot 'packages\vcpkg-export-20210528-221932.1.0.1'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$codecPackage = Join-Path $projectRoot 'libheif-vcpkg\vcpkg-export-20210528-221932.1.0.1.nupkg'
if (-not (Test-Path -LiteralPath $codecDir)) {
    [System.IO.Compression.ZipFile]::ExtractToDirectory($codecPackage, $codecDir)
}
# Older checkouts may already have the same NuGet version extracted, before
# the AV1 decoder was added. Refresh its runtime DLLs from the tracked package.
$archive = [System.IO.Compression.ZipFile]::OpenRead($codecPackage)
try {
    foreach ($variant in @('bin', 'debug/bin')) {
        foreach ($name in @('heif.dll', 'libde265.dll', 'aom.dll')) {
            $relativePath = "installed/x64-windows/$variant/$name"
            $entry = $archive.GetEntry($relativePath)
            if (-not $entry) { throw "Codec package is missing $relativePath" }
            $target = Join-Path $codecDir ($relativePath.Replace('/', '\'))
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
        }
    }
} finally {
    $archive.Dispose()
}

& $msbuild $project /restore /p:RestorePackagesConfig=true /p:Configuration=$Configuration /p:Platform=x64 /p:AppxPackageSigningEnabled=false /m /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$layout = Join-Path $projectRoot "x64\LocalApp-$Configuration"
$running = Get-Process HDRImageViewerCS -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($layout, [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw 'Close HDR Viewer (Local), then run this script again.' }
New-Item -ItemType Directory -Force -Path $layout | Out-Null
$staging = Join-Path $projectRoot "HDRImageViewerCS\obj\x64\$Configuration\PackageLayout"
$output = Join-Path $projectRoot "HDRImageViewerCS\bin\x64\$Configuration"
Get-ChildItem -LiteralPath $staging -Force | Where-Object { $_.Name -ne 'Smoke' } |
    Copy-Item -Destination $layout -Recurse -Force
Copy-Item -LiteralPath (Join-Path $output 'resources.pri'), (Join-Path $output 'DXRenderer.pri') -Destination $layout -Force
$sourceManifest = Join-Path $output 'Core\AppxManifest.xml'
if (-not (Test-Path -LiteralPath $sourceManifest)) { $sourceManifest = Join-Path $output 'AppxManifest.xml' }
$manifest = Get-Content -LiteralPath $sourceManifest -Raw
$manifest = $manifest.Replace('Name="24700lepusmagnum.HDRandWCGImageViewer"', 'Name="24700lepusmagnum.HDRandWCGImageViewer.Local"')
$manifest = $manifest.Replace('Alias="HDRImageViewer.exe"', 'Alias="HDRImageViewerLocal.exe"')
$manifest = $manifest.Replace('DisplayName="HDR + WCG Image Viewer"', 'DisplayName="HDR Viewer (Local)"')
# Windows may reject registering a changed development package at the same
# version. Bump only the local package revision so updates retain its data.
$versionMatch = [regex]::Match($manifest, '<Identity\b[^>]*\bVersion="(?<version>[^"]+)"')
if (-not $versionMatch.Success) { throw 'Cannot find the package identity version.' }
$versionGroup = $versionMatch.Groups['version']
$version = [version]$versionGroup.Value
$installed = Get-AppxPackage -Name '24700lepusmagnum.HDRandWCGImageViewer.Local' | Select-Object -First 1
if ($installed -and [version]$installed.Version -ge $version) {
    $installedVersion = [version]$installed.Version
    if ($installedVersion.Revision -ge 65535) { throw 'The local package revision has reached its limit.' }
    $version = [version]::new($installedVersion.Major, $installedVersion.Minor, $installedVersion.Build, $installedVersion.Revision + 1)
}
$manifest = $manifest.Substring(0, $versionGroup.Index) + $version.ToString() + $manifest.Substring($versionGroup.Index + $versionGroup.Length)
$manifestPath = Join-Path $layout 'AppxManifest.xml'
Set-Content -LiteralPath $manifestPath -Value $manifest -Encoding UTF8
Add-AppxPackage -Register $manifestPath
Write-Host 'Registered HDR Viewer (Local). Launch it from Start or select it in Open with.'
