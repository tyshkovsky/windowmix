#requires -Version 5.1
param(
    [string] $InstallDirectory = (Join-Path $env:LOCALAPPDATA 'WindowMix\StemTools')
)

$ErrorActionPreference = 'Stop'
$runtimePath = [IO.Path]::GetFullPath($InstallDirectory)
$environmentPath = Join-Path $runtimePath 'venv'
$python = Join-Path $environmentPath 'Scripts\python.exe'
$modelPath = Join-Path $runtimePath 'models\umxhq'
$weights = [ordered]@{
    'vocals-b62c91ce.pth' = 'b62c91cedbc7a066f1778ead5b5cecb377aa3a46a31af1cce7c5c8769339d083'
    'drums-9619578f.pth' = '9619578f885c54737cb0234f9f9a4a679ee4f31438fd77fd1dbe02bb16c2da0a'
    'bass-8d85a5bd.pth' = '8d85a5bd3f996a8867fca0e8442e077e5a3f5ec747a6112742452a8f347b39c8'
    'other-b52fbbf7.pth' = 'b52fbbf76479e752bd72e02304c602ac7802aa5bfbfb9cd12054b2695d5093ab'
}

if (!(Test-Path -LiteralPath $python -PathType Leaf)) {
    $launcher = Get-Command 'py.exe' -ErrorAction SilentlyContinue
    if ($null -eq $launcher) {
        throw 'Install 64-bit Python 3.10, 3.11 or 3.12 from python.org with the Windows Python launcher, then run setup again.'
    }

    $pythonVersion = $null
    foreach ($candidate in @('-3.10-64', '-3.11-64', '-3.12-64')) {
        # A launcher without this Python version prints its diagnostic to stderr.
        try { $found = & $launcher.Source $candidate -I -c 'import struct; print(struct.calcsize("P"))' 2>$null }
        catch { continue }
        if ($LASTEXITCODE -eq 0 -and $found -eq '8') {
            $pythonVersion = $candidate
            break
        }
    }
    if ($null -eq $pythonVersion) {
        throw 'Install 64-bit Python 3.10, 3.11 or 3.12 from python.org, then run setup again.'
    }

    $null = New-Item -ItemType Directory -Force -Path $runtimePath
    & $launcher.Source $pythonVersion -I -m venv $environmentPath
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the local Stem Engine environment.' }
}

Write-Host 'Installing the pinned Open-Unmix CPU runtime for WindowMix.'
$pipOptions = @('--isolated', '--disable-pip-version-check', '--no-cache-dir')
& $python -I -m pip @pipOptions install --only-binary=:all: --index-url https://download.pytorch.org/whl/cpu torch==2.11.0+cpu torchaudio==2.11.0+cpu
if ($LASTEXITCODE -ne 0) { throw 'Could not install the Windows CPU runtime. Check your internet connection and rerun setup.' }

$scratch = Join-Path $runtimePath ('setup-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$wheel = Join-Path $scratch 'openunmix-1.3.0-py3-none-any.whl'
try {
    & $python -I -m pip @pipOptions download --only-binary=:all: --no-deps --dest $scratch --index-url https://pypi.org/simple openunmix==1.3.0
    if ($LASTEXITCODE -ne 0) { throw 'Could not download Open-Unmix from PyPI.' }
    $wheelHash = 'e893ae22c5b8001a6107022499c2587b70d5c2e4777cc7c9ed6272b68a69534e'
    if ((Get-FileHash -LiteralPath $wheel -Algorithm SHA256).Hash -ine $wheelHash) {
        throw 'The downloaded Open-Unmix package failed verification.'
    }
    & $python -I -m pip @pipOptions install --only-binary=:all: --index-url https://pypi.org/simple numpy==2.2.6 $wheel
    if ($LASTEXITCODE -ne 0) { throw 'Could not install Open-Unmix. Check the setup prerequisites and retry.' }
} finally {
    if (Test-Path -LiteralPath $wheel -PathType Leaf) { Remove-Item -LiteralPath $wheel }
    if (@(Get-ChildItem -LiteralPath $scratch -Force).Count -eq 0) { Remove-Item -LiteralPath $scratch }
}

Write-Host 'Verifying the four UMX-HQ checkpoints from the official MIT-licensed Zenodo deposit.'
$null = New-Item -ItemType Directory -Force -Path $modelPath
foreach ($key in $weights.Keys) {
    $target = Join-Path $modelPath $key
    if ((Test-Path -LiteralPath $target -PathType Leaf) -and
        (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ieq $weights[$key]) { continue }

    $incoming = Join-Path $modelPath ($key + '.' + [Guid]::NewGuid().ToString('N') + '.download')
    try {
        $modelUri = 'https://zenodo.org/records/3370489/files/' + $key + '?download=1'
        & curl.exe --fail --location --silent --show-error --retry 2 --max-time 180 --output $incoming $modelUri
        if ($LASTEXITCODE -ne 0) { throw ('Could not download ' + $key + ' from the official model deposit.') }
        if ((Get-FileHash -LiteralPath $incoming -Algorithm SHA256).Hash -ine $weights[$key]) {
            throw ('The downloaded model failed verification: ' + $key)
        }
        Move-Item -LiteralPath $incoming -Destination $target -Force
    } finally {
        if (Test-Path -LiteralPath $incoming -PathType Leaf) { Remove-Item -LiteralPath $incoming }
    }
}

& $python -I -c 'import importlib.metadata, torch, torchaudio, openunmix; assert torch.__version__ == "2.11.0+cpu" and torchaudio.__version__ == "2.11.0+cpu" and importlib.metadata.version("openunmix") == "1.3.0"'
if ($LASTEXITCODE -ne 0) { throw 'Stem Engine was downloaded but could not be loaded on this PC.' }
Write-Host ('Stem Engine ready in ' + $runtimePath)
