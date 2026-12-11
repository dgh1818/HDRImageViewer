param([string] $PayloadDirectory = $PSScriptRoot)

$ErrorActionPreference = 'Stop'
$log = Join-Path ([IO.Path]::GetTempPath()) 'HDRImageViewer-Install.log'
try {
    $package = Join-Path $PayloadDirectory 'HDRImageViewer.msix'
    $names = @(
        'Microsoft.NET.Native.Framework.2.2.appx',
        'Microsoft.NET.Native.Runtime.2.2.appx',
        'Microsoft.UI.Xaml.2.8.appx',
        'Microsoft.VCLibs.x64.14.00.appx',
        'Microsoft.VCLibs.x64.14.00.Desktop.appx'
    )
    $dependencies = @($names | ForEach-Object { Join-Path $PayloadDirectory $_ })
    foreach ($path in @($package) + $dependencies) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing package: $path" }
    }
    Add-AppxPackage -Path $package -DependencyPath $dependencies -ErrorAction Stop
    [IO.File]::WriteAllText($log, 'HDR Image Viewer installation succeeded.')
    exit 0
} catch {
    [IO.File]::WriteAllText($log, $_.ToString() + [Environment]::NewLine + $_.ScriptStackTrace)
    exit 1
}
