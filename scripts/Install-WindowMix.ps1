# Optional per-user setup for an extracted, framework-dependent WindowMix ZIP.
# No elevation or automatic acceptance of Microsoft package agreements.
[CmdletBinding(SupportsShouldProcess)]
param([switch] $CheckOnly)

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or
    [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'WindowMix requires Windows on an x64 processor.'
}

$source = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\', '/')
$requiredFiles = @(
    'WindowMix.exe', 'WindowMix.dll', 'WindowMix.deps.json', 'WindowMix.runtimeconfig.json',
    'Microsoft.Windows.SDK.NET.dll', 'WinRT.Runtime.dll', 'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll',
    'DISTRIBUTION-TERMS.txt', 'licenses/Windows-SDK-LICENSE.rtf'
)

function Assert-ReleaseFiles([string] $Folder) {
    foreach ($file in $requiredFiles) {
        if (!(Test-Path -LiteralPath (Join-Path $Folder $file) -PathType Leaf)) {
            throw "Release file '$file' is missing. Extract the complete WindowMix ZIP into its own folder."
        }
    }
}

function Test-DesktopRuntime {
    $programFiles = $env:ProgramW6432
    if (!$programFiles) { $programFiles = $env:ProgramFiles }
    $runtimeRoot = @($env:DOTNET_ROOT_X64, $env:DOTNET_ROOT, (Join-Path $programFiles 'dotnet')) |
        Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Container) } |
        Select-Object -First 1
    if (!$runtimeRoot -or !(Test-Path -LiteralPath (Join-Path $runtimeRoot 'dotnet.exe') -PathType Leaf)) { return $false }

    foreach ($framework in @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App')) {
        $frameworkRoot = Join-Path $runtimeRoot "shared/$framework"
        $available = Get-ChildItem -LiteralPath $frameworkRoot -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^10\.0\.\d+$' -and (Test-Path -LiteralPath (Join-Path $_.FullName "$framework.deps.json") -PathType Leaf) } |
            Select-Object -First 1
        if (!$available) { return $false }
    }
    return $true
}

function Test-WebViewRuntime {
    $runtimeKey = 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'
    foreach ($hive in @([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryHive]::LocalMachine)) {
        $registry = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, [Microsoft.Win32.RegistryView]::Registry32)
        try {
            $entry = $registry.OpenSubKey($runtimeKey)
            if ($null -eq $entry) { continue }
            try {
                $version = $null
                if ([version]::TryParse([string]$entry.GetValue('pv'), [ref]$version) -and $version.Major -gt 0) {
                    return $true
                }
            } finally { $entry.Dispose() }
        } finally { $registry.Dispose() }
    }
    return $false
}

Assert-ReleaseFiles $source
$productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $source 'WindowMix.dll')).ProductVersion
$versionPattern = '^(?<release>\d+\.\d+\.\d+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?)(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$'
if ($productVersion -notmatch $versionPattern) { throw 'Could not read the WindowMix version from the package.' }
$releaseVersion = $Matches.release
$hasDesktop = Test-DesktopRuntime
$hasWebView = Test-WebViewRuntime
Write-Output "WindowMix version: $releaseVersion"
Write-Output "Windows Desktop Runtime 10 x64 present: $hasDesktop"
Write-Output "WebView2 Evergreen registration present: $hasWebView"
if ($CheckOnly) { return }

$installRoot = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'Programs/WindowMix'))
$destination = Join-Path $installRoot $releaseVersion
if ($source -ieq $destination -or $destination.StartsWith("$source\", [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Extract the ZIP into a separate folder outside the installation path before running setup.'
}
if (Test-Path -LiteralPath $destination) {
    throw 'This version already exists. Keep using it or choose the portable ZIP. Setup leaves existing installs in place.'
}
if (!$PSCmdlet.ShouldProcess($destination, 'Install WindowMix for the current user')) { return }

if (!$hasDesktop -or !$hasWebView) {
    Write-Output 'Missing prerequisites. Microsoft installers may request approval and show their own terms.'
    $winget = Get-Command winget -CommandType Application -ErrorAction SilentlyContinue
    if (!$winget) {
        throw 'Install .NET 10 Desktop Runtime x64 and WebView2 Evergreen from the Microsoft links in INSTALL.txt, then retry.'
    }
    if ((Read-Host 'Install missing prerequisites using Windows Package Manager? Type INSTALL') -cne 'INSTALL') { return }

    $ids = @()
    if (!$hasDesktop) { $ids += 'Microsoft.DotNet.DesktopRuntime.10' }
    if (!$hasWebView) { $ids += 'Microsoft.EdgeWebView2Runtime' }
    foreach ($id in $ids) {
        & $winget.Source install --id $id --exact --source winget --interactive --architecture x64
        if ($LASTEXITCODE -notin @(0, 3010)) { throw "Microsoft prerequisite '$id' could not be installed (exit $LASTEXITCODE)." }
    }
    $hasDesktop = Test-DesktopRuntime
    $hasWebView = Test-WebViewRuntime
    if (!$hasDesktop -or !$hasWebView) {
        throw 'The prerequisites are still unavailable. Restart Windows if Microsoft setup requested it, then use INSTALL.txt to verify both prerequisites.'
    }
}

$review = Start-Process -FilePath (Join-Path $source 'WindowMix.exe') -ArgumentList '--review-distribution-terms' -WorkingDirectory $source -Wait -PassThru
if ($review.ExitCode -eq 2) {
    Write-Output 'WindowMix setup ended before installation.'
    return
}
if ($review.ExitCode -ne 0) {
    throw "WindowMix could not complete its licence review (exit $($review.ExitCode)). Setup ended before installation."
}

[void][IO.Directory]::CreateDirectory($installRoot)
$staging = Join-Path $installRoot ('.setup-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    Get-ChildItem -LiteralPath $source | Copy-Item -Destination $staging -Recurse
    Assert-ReleaseFiles $staging
    [IO.Directory]::Move($staging, $destination)
} finally {
    if (Test-Path -LiteralPath $staging -PathType Container) {
        $actualStaging = (Resolve-Path -LiteralPath $staging).ProviderPath
        if ($actualStaging -eq $staging -and [IO.Path]::GetDirectoryName($actualStaging) -eq $installRoot) {
            try { [IO.Directory]::Delete($actualStaging, $true) }
            catch { Write-Warning "Could not remove temporary setup files at '$actualStaging'." }
        }
    }
}

$shortcutName = "WindowMix $releaseVersion.lnk"
try {
    $startMenu = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
    if (!$startMenu) { throw 'Could not find the Start menu folder.' }
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut((Join-Path $startMenu $shortcutName))
    $shortcut.TargetPath = Join-Path $destination 'WindowMix.exe'
    $shortcut.WorkingDirectory = $destination
    $shortcut.Save()
    Write-Output "Installed. Open WindowMix $releaseVersion from Start."
} catch {
    Write-Warning "WindowMix is installed at '$destination'. Open WindowMix.exe from that folder if the Start menu shortcut is unavailable."
}
Write-Output "To remove this version, delete '$destination' and '$shortcutName' from the Start menu. Your settings stay in LocalAppData/WindowMix."
