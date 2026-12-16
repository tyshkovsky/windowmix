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
$windowsSdkVersion = (Select-Xml -LiteralPath $project -XPath '/Project/PropertyGroup/WindowsSdkPackageVersion').Node.InnerText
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

function Assert-SameFile($expected, $actual) {
    if ((Get-FileHash -LiteralPath $expected).Hash -cne (Get-FileHash -LiteralPath $actual).Hash) {
        throw "The published $([IO.Path]::GetFileName($actual)) does not match the reviewed input."
    }
}

function Assert-DesktopPublish($desktop, $webViewPackage, $windowsSdkPackage) {
    $loaderAsset = 'runtimes/win-x64/native/WebView2Loader.dll'
    $microsoftFiles = @{
        'Microsoft.Web.WebView2.Core.dll' = Join-Path $webViewPackage 'lib_manual/netcoreapp3.0/Microsoft.Web.WebView2.Core.dll'
        'Microsoft.Web.WebView2.Wpf.dll' = Join-Path $webViewPackage 'lib_manual/net5.0-windows10.0.17763.0/Microsoft.Web.WebView2.Wpf.dll'
        'Microsoft.Windows.SDK.NET.dll' = Join-Path $windowsSdkPackage 'lib/net8.0/Microsoft.Windows.SDK.NET.dll'
        'WinRT.Runtime.dll' = Join-Path $windowsSdkPackage 'lib/net8.0/WinRT.Runtime.dll'
        'WebView2Loader.dll' = Join-Path $webViewPackage $loaderAsset
    }
    foreach ($file in $microsoftFiles.Keys) {
        Assert-SameFile $microsoftFiles[$file] (Join-Path $desktop $file)
    }

    # RID-specific .NET publish resolves native assets in the app directory.
    # WebView2's additional Content copy has the same bytes and can be dropped.
    $duplicateLoader = Join-Path $desktop $loaderAsset
    if (Test-Path -LiteralPath $duplicateLoader) {
        Assert-SameFile (Join-Path $desktop 'WebView2Loader.dll') $duplicateLoader
        Remove-Item -LiteralPath $duplicateLoader
    }

    $deps = Get-Content -LiteralPath (Join-Path $desktop 'WindowMix.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $target = $deps.targets[$deps.runtimeTarget.name]
    if ($deps.runtimeTarget.name -ne '.NETCoreApp,Version=v10.0/win-x64' -or
        $deps.libraries.Keys -match '^Microsoft\.Web\.WebView2\.WinForms/' -or
        !$target["runtimepack.Microsoft.Windows.SDK.NET.Ref/$windowsSdkVersion"] -or
        !(($target.Keys -like 'Microsoft.Web.WebView2/*' | ForEach-Object { $target[$_].native.Keys }) -ccontains $loaderAsset)) {
        throw 'The .NET dependency manifest does not match the reviewed Windows x64 build.'
    }
    $runtime = Get-Content -LiteralPath (Join-Path $desktop 'WindowMix.runtimeconfig.json') -Raw | ConvertFrom-Json
    if ($runtime.runtimeOptions.includedFrameworks -or
        (Compare-Object @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') $runtime.runtimeOptions.frameworks.name)) {
        throw 'The Windows package must use the separately installed .NET Desktop Runtime.'
    }

    $expected = @($microsoftFiles.Keys) + @('WindowMix.exe', 'WindowMix.dll', 'WindowMix.deps.json',
        'WindowMix.runtimeconfig.json', 'funding.json', 'NAudio.Core.dll', 'NAudio.Midi.dll', 'NAudio.Wasapi.dll')
    $actual = @(Get-ChildItem -LiteralPath $desktop -Force -File -Recurse | ForEach-Object {
        [IO.Path]::GetRelativePath($desktop, $_.FullName).Replace('\', '/')
    })
    $difference = Compare-Object $expected $actual
    if ($difference) {
        throw "Unexpected Windows publish files: $($difference.InputObject -join ', '). Review new inputs before packaging."
    }
}

function Export-AppHostNotices($appHost, $licenses) {
    # Use the actual SDK template selected by MSBuild to identify the NuGet package.
    $normalized = $appHost.Replace('\', '/')
    if ($normalized -notmatch '/microsoft\.netcore\.app\.host\.win-x64/(10\.0\.\d+)/runtimes/win-x64/native/apphost\.exe$') {
        throw 'Could not identify the Microsoft .NET x64 app host package.'
    }
    $version = $Matches[1]
    $hostHash = (Get-FileHash -LiteralPath $appHost).Hash.ToLowerInvariant()
    $packageId = 'microsoft.netcore.app.host.win-x64'
    $packageUrl = "https://api.nuget.org/v3-flatcontainer/$packageId/$version/$packageId.$version.nupkg"
    $licensePath = Join-Path $licenses 'Dotnet-LICENSE.txt'
    $noticePath = Join-Path $licenses 'Dotnet-AppHost-NOTICES.txt'

    if ($version -eq '10.0.15') {
        if ($hostHash -cne '3d231148f2d1453f35b746c000d875c0938118a94482a19abd2e9ccb88b881c1' -or
            (Get-FileHash -LiteralPath $licensePath).Hash -ine 'd7a68596ab69b06f51ca278a6545148e4269a9381c26d597c13df5d88e08cf5b') {
            throw 'The .NET app host 10.0.15 or license differs from the reviewed Microsoft package.'
        }
        $reviewedNotice = Join-Path $repo 'licenses/Dotnet-AppHost-10.0.15-NOTICES.txt'
        if ((Get-FileHash -LiteralPath $reviewedNotice).Hash -ine '6d15e10a101c6bfff2ab4429ed061bf76c456fc4b23ad6b03e0d0f8377148a21') {
            throw 'The .NET app host 10.0.15 notice differs from the reviewed Microsoft package.'
        }
        Copy-Item -LiteralPath $reviewedNotice -Destination $noticePath
    } else {
        $packageFile = Join-Path $stage 'dotnet-apphost.nupkg'
        Invoke-WebRequest -Uri $packageUrl -OutFile $packageFile -MaximumRedirection 0 -TimeoutSec 120
        $archive = [IO.Compression.ZipFile]::OpenRead($packageFile)
        try {
            $template = $archive.GetEntry('runtimes/win-x64/native/apphost.exe').Open()
            try { $vendorHash = (Get-FileHash -InputStream $template).Hash } finally { $template.Dispose() }
            if ($hostHash -ine $vendorHash) { throw 'The .NET app host does not match its official NuGet package.' }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('LICENSE.TXT'), $licensePath, $true)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('THIRD-PARTY-NOTICES.TXT'), $noticePath)
        } finally { $archive.Dispose() }
    }
    @(
        "Package: Microsoft.NETCore.App.Host.win-x64 $version"
        "Unbound apphost.exe SHA-256: $hostHash"
        "Source: https://www.nuget.org/packages/Microsoft.NETCore.App.Host.win-x64/$version"
    ) | Set-Content -LiteralPath (Join-Path $licenses 'Dotnet-AppHost-PROVENANCE.txt') -Encoding utf8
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
        $appHostInfo = Join-Path $stage 'apphost-source.txt'
        $packages = Join-Path $repo '.packages'
        $arguments = @('publish', $project, '--configuration', 'Release', '--runtime', 'win-x64',
            '--no-self-contained', '--output', $desktop, "-p:RestorePackagesPath=$packages", '-p:WindowMixDistribution=true',
            "-p:IntermediateOutputPath=$(Join-Path $stage 'obj')/",
            "-p:WindowMixAppHostSourcePathFile=$appHostInfo",
            '-p:DebugType=none', '-p:DebugSymbols=false', '-p:PublishReferencesDocumentationFiles=false')
        if ($NoRestore) {
            $arguments += '--no-restore'
        } else {
            $arguments += @('-p:RestoreSources=https://api.nuget.org/v3/index.json', '-p:NuGetAudit=true',
                '-p:NuGetAuditMode=all', '-warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905')
        }
        & $Dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "Desktop publish failed (exit $LASTEXITCODE)." }
        $webViewVersion = (Select-Xml -LiteralPath $project -XPath "//PackageReference[@Include='Microsoft.Web.WebView2']/@Version").Node.Value
        $webViewPackage = Join-Path $packages "microsoft.web.webview2/$webViewVersion"
        $windowsSdkPackage = Join-Path $packages "microsoft.windows.sdk.net.ref/$windowsSdkVersion"
        Assert-DesktopPublish $desktop $webViewPackage $windowsSdkPackage

        $licenses = (New-Item -ItemType Directory -Path (Join-Path $desktop 'licenses')).FullName
        Get-ChildItem -LiteralPath (Join-Path $repo 'licenses') -File -Exclude 'Dotnet-AppHost-*-NOTICES.txt' | Copy-Item -Destination $licenses
        Export-AppHostNotices (Get-Content -LiteralPath $appHostInfo -Raw).Trim() $licenses
        if ((Get-FileHash -LiteralPath (Join-Path $licenses 'Windows-SDK-LICENSE.rtf')).Hash -ine
            'dd07eb178e00c6bba4148457fc00ff77cd4887eb521d504186fe59c9ec8bbe62') {
            throw 'The Windows SDK license differs from the reviewed license linked by the pinned NuGet package.'
        }
        Copy-Item -LiteralPath (Join-Path $webViewPackage 'LICENSE.txt') -Destination (Join-Path $licenses 'WebView2-LICENSE.txt')
        Copy-Item -LiteralPath (Join-Path $webViewPackage 'NOTICE.txt') -Destination (Join-Path $licenses 'WebView2-NOTICE.txt')
        Copy-Item -LiteralPath (Join-Path $repo 'LICENSE'), (Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $desktop
        $docs = (New-Item -ItemType Directory -Path (Join-Path $desktop 'docs')).FullName
        Copy-Item -LiteralPath (Join-Path $repo 'docs/LICENSING-REVIEW.md'), (Join-Path $repo 'docs/REDISTRIBUTION-COMPLIANCE.md'), (Join-Path $repo 'docs/STEMS.md') -Destination $docs
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'DISTRIBUTION-TERMS.txt') -Destination $desktop
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-WindowMix.ps1'), (Join-Path $PSScriptRoot 'Set-Up-Stems.ps1') -Destination $desktop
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
