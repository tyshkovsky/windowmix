# Optional per-user setup for an extracted, framework-dependent WindowMix ZIP.
# No elevation or automatic acceptance of Microsoft package agreements.
[CmdletBinding(SupportsShouldProcess)]
param([switch] $CheckOnly)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitOperatingSystem) { throw 'WindowMix requires Windows x64.' }
$source = $PSScriptRoot
$exe = Join-Path $source 'WindowMix.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Run this script from the extracted WindowMix release folder.' }
$dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe'
$hasDesktop = (Test-Path -LiteralPath $dotnet) -and (@(& $dotnet --list-runtimes) -match '^Microsoft.WindowsDesktop.App 10\.')
$webview = $false
foreach ($key in @('HKCU:\Software\Microsoft\EdgeUpdate\Clients\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\*', 'HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\*')) {
    foreach ($entry in @(Get-ItemProperty $key -ErrorAction SilentlyContinue)) {
        if ($entry.name -like '*WebView2*' -and $entry.pv -and $entry.pv -ne '0.0.0.0') { $webview = $true }
    }
}
Write-Output "Windows Desktop Runtime 10 x64 present: $([bool]$hasDesktop)"
Write-Output "WebView2 Evergreen registration present: $webview"
if ($CheckOnly) { return }
if (!$hasDesktop -or !$webview) {
    Write-Output 'Missing prerequisites. Microsoft installers may request approval and show their own terms.'
    if (!(Get-Command winget -ErrorAction SilentlyContinue)) {
        throw 'Install .NET 10 Desktop Runtime x64 and WebView2 Evergreen from the Microsoft links in INSTALL.txt, then retry.'
    }
    if ((Read-Host 'Install missing prerequisites using Windows Package Manager? Type INSTALL') -cne 'INSTALL') { return }
    $ids = @()
    if (!$hasDesktop) { $ids += 'Microsoft.DotNet.DesktopRuntime.10' }
    if (!$webview) { $ids += 'Microsoft.EdgeWebView2Runtime' }
    foreach ($id in $ids) {
        if ($PSCmdlet.ShouldProcess($id, 'Install Microsoft prerequisite')) {
            & winget install --id $id --exact --source winget --interactive
            if ($LASTEXITCODE -notin @(0,3010)) { throw "Prerequisite installation failed ($LASTEXITCODE)." }
        }
    }
}
$destination = Join-Path $env:LOCALAPPDATA 'Programs/WindowMix/0.1.0'
if ([IO.Path]::GetFullPath($source).TrimEnd('\') -eq [IO.Path]::GetFullPath($destination).TrimEnd('\')) { throw 'Already running from the installation directory.' }
if (Test-Path -LiteralPath $destination) { throw 'This version already exists. Keep using it or choose the portable ZIP; setup will not overwrite an existing installation.' }
if ($PSCmdlet.ShouldProcess($destination, 'Install WindowMix and create Start menu shortcut')) {
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Get-ChildItem -LiteralPath $source | Copy-Item -Destination $destination -Recurse
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'WindowMix.lnk'))
    $shortcut.TargetPath = Join-Path $destination 'WindowMix.exe'
    $shortcut.WorkingDirectory = $destination
    $shortcut.Save()
    Write-Output 'Installed. Open WindowMix from Start. To remove it, delete this version folder and the Start menu shortcut; settings remain in LocalAppData/WindowMix.'
}
