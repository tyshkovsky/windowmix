#requires -Version 7.0
param(
    [string] $Dotnet = 'dotnet',
    [switch] $NoRestore
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$packages = Join-Path $repo '.packages'

Push-Location $repo
try {
    foreach ($project in @('tests/MixMath.Tests.csproj', 'tests/tempo/Tempo.Tests.csproj')) {
        $assembly = [System.IO.Path]::GetFileNameWithoutExtension($project)
        $output = Join-Path $repo "artifacts/test-build/$assembly"
        $arguments = @('build', $project, '--configuration', 'Release', '--output', $output,
            "-p:RestorePackagesPath=$packages")
        if ($NoRestore) {
            $arguments += '--no-restore'
        } else {
            $arguments += @('-p:RestoreSources=https://api.nuget.org/v3/index.json', '-p:NuGetAudit=true',
                '-p:NuGetAuditMode=all', '-warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905')
        }
        & $Dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "Test build failed for $project (exit $LASTEXITCODE)." }

        & $Dotnet (Join-Path $output "$assembly.dll")
        if ($LASTEXITCODE -ne 0) { throw "$project failed (exit $LASTEXITCODE)." }
    }

    $scriptTests = Get-ChildItem -Path 'tests', 'extension/tests' -File -Filter '*.test.mjs'
    if (!$scriptTests) { throw 'JavaScript tests are missing.' }
    foreach ($test in $scriptTests) {
        & node $test.FullName
        if ($LASTEXITCODE -ne 0) { throw "$($test.Name) failed (exit $LASTEXITCODE)." }
    }
} finally {
    Pop-Location
}
