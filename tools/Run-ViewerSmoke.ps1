param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
if (-not $vs) { throw 'Visual Studio with MSBuild was not found.' }
$msbuild = Join-Path $vs 'MSBuild\Current\Bin\MSBuild.exe'
& $msbuild (Join-Path $root 'HDRImageViewerCS\HDRImageViewerCS.csproj') /restore /p:RestorePackagesConfig=true /p:Configuration=$Configuration /p:Platform=x64 /p:AppxPackageSigningEnabled=false /p:EnableViewerSmoke=true /m /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Smoke-test build failed.' }

$suffix = if ($Configuration -eq 'Release') { 'SmokeRelease' } else { 'Smoke' }
$identity = "24700lepusmagnum.HDRandWCGImageViewer.$suffix"
$family = "${identity}_35x0ett40cyc6"
$layout = Join-Path $root "x64\Viewer${suffix}App"
$running = Get-Process HDRImageViewerCS -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($layout, [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw 'The previous smoke-test app is still running.' }
New-Item -ItemType Directory -Force -Path $layout | Out-Null
$output = Join-Path $root "HDRImageViewerCS\bin\x64\$Configuration"
Copy-Item -Path (Join-Path $root "HDRImageViewerCS\obj\x64\$Configuration\PackageLayout\*") -Destination $layout -Recurse -Force
Copy-Item -LiteralPath (Join-Path $output 'resources.pri'), (Join-Path $output 'DXRenderer.pri') -Destination $layout -Force
$sourceManifest = Join-Path $output 'Core\AppxManifest.xml'
if (-not (Test-Path -LiteralPath $sourceManifest)) { $sourceManifest = Join-Path $output 'AppxManifest.xml' }
$manifest = Get-Content -LiteralPath $sourceManifest -Raw
$manifest = $manifest.Replace('Name="24700lepusmagnum.HDRandWCGImageViewer"', "Name=`"$identity`"")
$manifest = $manifest.Replace('Alias="HDRImageViewer.exe"', "Alias=`"HDRImageViewer$suffix.exe`"")
$versionMatch = [regex]::Match($manifest, '<Identity\b[^>]*\bVersion="(?<version>[^"]+)"')
if (-not $versionMatch.Success) { throw 'Cannot find the package identity version.' }
$versionGroup = $versionMatch.Groups['version']
$version = [version]$versionGroup.Value
$installed = Get-AppxPackage -Name $identity | Select-Object -First 1
if ($installed -and [version]$installed.Version -ge $version) {
    $installedVersion = [version]$installed.Version
    if ($installedVersion.Revision -ge 65535) { throw 'The smoke-test package revision has reached its limit.' }
    $version = [version]::new($installedVersion.Major, $installedVersion.Minor, $installedVersion.Build, $installedVersion.Revision + 1)
}
$manifest = $manifest.Substring(0, $versionGroup.Index) + $version.ToString() + $manifest.Substring($versionGroup.Index + $versionGroup.Length)
$manifestPath = Join-Path $layout 'AppxManifest.xml'
Set-Content -LiteralPath $manifestPath -Value $manifest -Encoding UTF8
Add-AppxPackage -Register $manifestPath

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
[ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivationManager {
    [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string app,
        [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
    [PreserveSig] int ActivateForFile([MarshalAs(UnmanagedType.LPWStr)] string app,
        IntPtr files, [MarshalAs(UnmanagedType.LPWStr)] string verb, out uint processId);
}
[ComImport, Guid("45ba127d-10a8-46ea-8ab7-56ea9078943c")]
class ApplicationActivationManager { }
public static class SmokeActivation {
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);
    [DllImport("shell32.dll")]
    static extern int SHCreateShellItemArrayFromShellItem(IntPtr item, ref Guid iid, out IntPtr items);
    public static uint Run(string app) {
        uint pid;
        int hr = ((IActivationManager)new ApplicationActivationManager()).ActivateApplication(app, "--viewer-smoke", 0, out pid);
        Marshal.ThrowExceptionForHR(hr);
        return pid;
    }
    public static uint OpenFile(string app, string path) {
        Guid itemId = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        Guid arrayId = new Guid("b63ea76d-1f85-456f-a19c-48159efa858b");
        IntPtr item = IntPtr.Zero, items = IntPtr.Zero;
        try {
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out item));
            Marshal.ThrowExceptionForHR(SHCreateShellItemArrayFromShellItem(item, ref arrayId, out items));
            uint pid;
            Marshal.ThrowExceptionForHR(((IActivationManager)new ApplicationActivationManager()).ActivateForFile(app, items, "open", out pid));
            return pid;
        } finally {
            if (items != IntPtr.Zero) Marshal.Release(items);
            if (item != IntPtr.Zero) Marshal.Release(item);
        }
    }
}
'@
$result = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\viewer-smoke.txt"
$stages = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\viewer-stages.txt"
$started = Get-Date
$pidValue = [SmokeActivation]::Run("$family!App")
$fileActivated = $false
$activationPid = $null
for ($i = 0; $i -lt 300; $i++) {
    Start-Sleep -Milliseconds 100
    if (-not $fileActivated -and (Test-Path -LiteralPath $stages) -and
        (Get-Item -LiteralPath $stages).LastWriteTime -ge $started.AddSeconds(-1) -and
        (Get-Content -LiteralPath $stages -Raw) -match 'Waiting for file activation') {
        $activationPid = [SmokeActivation]::OpenFile("$family!App", (Join-Path $root 'tests\fixtures\metadata-exif.jpg'))
        $fileActivated = $true
    }
    if ((Test-Path -LiteralPath $result) -and (Get-Item -LiteralPath $result).Length -gt 0 -and (Get-Item -LiteralPath $result).LastWriteTime -ge $started.AddSeconds(-1)) {
        $text = Get-Content -LiteralPath $result -Raw
        Write-Host $text
        if ($text -match '(?m)^FAIL') { throw 'Viewer smoke test failed.' }
        if ($activationPid -and $activationPid -ne $pidValue) {
            $extra = Get-Process -Id $activationPid -ErrorAction SilentlyContinue
            if ($extra -and $extra.Path -eq (Join-Path $layout 'HDRImageViewerCS.exe')) { Stop-Process -Id $activationPid }
        }
        if (($text | Select-String -Pattern '(?m)^PASS ' -AllMatches).Matches.Count -lt 11) { throw 'Incomplete smoke-test report.' }
        exit 0
    }
    if (-not (Get-Process -Id $pidValue -ErrorAction SilentlyContinue)) { throw 'Smoke-test app exited before writing its result.' }
}
throw 'Smoke-test app timed out.'
