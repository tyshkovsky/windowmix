#requires -Version 7.0
param(
    [string] $OutputDirectory,
    [string] $Dotnet = 'dotnet',
    [string] $Tag,
    [switch] $ExtensionOnly,
    [switch] $NoRestore
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/release' }
$output = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$workRoot = (New-Item -ItemType Directory -Force -Path (Join-Path $repo 'artifacts/release-build')).FullName
$stage = (New-Item -ItemType Directory -Path (Join-Path $workRoot ([guid]::NewGuid().ToString('N')))).FullName
$project = Join-Path $repo 'src/WindowMix.csproj'
$desktopVersion = (Select-Xml -LiteralPath $project -XPath '/Project/PropertyGroup/Version').Node.InnerText
$extension = Join-Path $repo 'extension'
$extensionVersion = (Get-Content -LiteralPath (Join-Path $extension 'manifest.json') -Raw | ConvertFrom-Json).version

function Export-ReleaseZip($name, $sourceDirectory) {
    $stagedZip = Join-Path $stage $name
    [System.IO.Compression.ZipFile]::CreateFromDirectory($sourceDirectory, $stagedZip)
    $hash = (Get-FileHash -LiteralPath $stagedZip -Algorithm SHA256).Hash.ToLowerInvariant()
    $zip = Join-Path $output $name
    [System.IO.File]::Move($stagedZip, $zip, $true)
    Set-Content -LiteralPath "$zip.sha256" -Value "$hash  $name" -Encoding ascii
    Write-Output $zip
}

Push-Location $repo
try {
    if ($Tag -and $Tag -cne "v$desktopVersion") {
        throw "Release tag '$Tag' must match the project version 'v$desktopVersion'."
    }

    $extensionStage = (New-Item -ItemType Directory -Path (Join-Path $stage 'extension')).FullName
    $extensionFiles = @('manifest.json', 'background.js', 'offscreen.js', 'offscreen.html', 'popup.js',
        'popup.html', 'popup.css', 'mixer.mjs', 'control-updates.mjs', 'README.md', 'PRIVACY.md')
    $extensionFiles | ForEach-Object { Copy-Item -LiteralPath (Join-Path $extension $_) -Destination $extensionStage }
    Copy-Item -LiteralPath (Join-Path $extension 'icons') -Destination $extensionStage -Recurse
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $extensionStage

    if (!$ExtensionOnly) {
        $desktop = Join-Path $stage 'desktop'
        $packages = Join-Path $repo '.packages'
        $arguments = @('publish', $project, '--configuration', 'Release', '--runtime', 'win-x64',
            '--no-self-contained', '--output', $desktop, "-p:RestorePackagesPath=$packages", '-p:WindowMixDistribution=true',
            '-p:DebugType=none', '-p:DebugSymbols=false', '-p:PublishReferencesDocumentationFiles=false')
        if ($NoRestore) {
            $arguments += '--no-restore'
        } else {
            $arguments += @('-p:RestoreSources=https://api.nuget.org/v3/index.json', '-p:NuGetAudit=true',
                '-p:NuGetAuditMode=all', '-warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905')
        }
        & $Dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "Desktop publish failed (exit $LASTEXITCODE)." }
        if (!(Test-Path -LiteralPath (Join-Path $desktop 'WindowMix.exe') -PathType Leaf)) {
            throw 'Desktop publish did not produce WindowMix.exe.'
        }

        $licenses = (New-Item -ItemType Directory -Path (Join-Path $desktop 'licenses')).FullName
        Get-ChildItem -LiteralPath (Join-Path $repo 'licenses') -File | Copy-Item -Destination $licenses
        $webViewVersion = (Select-Xml -LiteralPath $project -XPath "//PackageReference[@Include='Microsoft.Web.WebView2']/@Version").Node.Value
        $webViewPackage = Join-Path $packages "microsoft.web.webview2/$webViewVersion"
        Copy-Item -LiteralPath (Join-Path $webViewPackage 'LICENSE.txt') -Destination (Join-Path $licenses 'WebView2-LICENSE.txt')
        Copy-Item -LiteralPath (Join-Path $webViewPackage 'NOTICE.txt') -Destination (Join-Path $licenses 'WebView2-NOTICE.txt')
        Copy-Item -LiteralPath (Join-Path $repo 'LICENSE'), (Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $desktop
        Copy-Item -LiteralPath (Join-Path $repo 'docs/LICENSING-REVIEW.md') -Destination $desktop
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'DISTRIBUTION-TERMS.txt') -Destination $desktop
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-WindowMix.ps1') -Destination $desktop
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Windows-install.txt') -Destination (Join-Path $desktop 'INSTALL.txt')
        Copy-Item -LiteralPath $extensionStage -Destination (Join-Path $desktop 'TabCrossfader') -Recurse
        Export-ReleaseZip "WindowMix-$desktopVersion-win-x64.zip" $desktop
    }

    Export-ReleaseZip "WindowMix-Tab-Crossfader-$extensionVersion.zip" $extensionStage
} finally {
    $actualStage = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path -Parent $actualStage) -eq $workRoot) {
        Remove-Item -LiteralPath $actualStage -Recurse -Force
    }
    Pop-Location
}
