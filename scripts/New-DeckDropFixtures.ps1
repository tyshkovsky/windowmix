param([Parameter(Mandatory)][string]$FFmpeg, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $Output | Out-Null
function Write-DeckFixture([string]$Name, [string[]]$Options) {
    & $FFmpeg -nostdin -loglevel error -y @Options -t 2 (Join-Path $Output $Name)
    if ($LASTEXITCODE) { throw "Cannot generate $Name" }
}
$silence = @('-f','lavfi','-i','anullsrc=r=44100:cl=stereo')
$black = @('-f','lavfi','-i','color=black:s=64x64:r=10')
foreach ($ext in 'wav','mp3','flac','m4a','aac','ogg','opus') {
    Write-DeckFixture "silent.$ext" $silence
}
Write-DeckFixture 'sound.mp4' ($silence + @('-c:a','aac'))
Write-DeckFixture 'movie.mp4' ($black + $silence + @('-c:v','libx264','-c:a','aac'))
Write-DeckFixture 'video.mp4' ($black + @('-c:v','libx264'))
