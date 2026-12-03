<#
.SYNOPSIS
    Construit une release ScreenPilot : exe self-contained, lanceur console screenpilot.com, paquets Velopack
    (installeur, version portable, mises à jour complètes et deltas), et la publie sur GitHub si demandé.

.EXAMPLE
    ./build/release.ps1 -Version 1.2.0                 # paquets locaux dans artifacts/releases
    ./build/release.ps1 -Version 1.2.0 -Publish        # + release GitHub v1.2.0 (jeton : GITHUB_TOKEN ou gh auth token)
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [switch]$Publish,
    [string]$Repository = 'https://github.com/lfpoulain/ScreenPilot'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts'
$publishDir = Join-Path $out 'publish'
$releasesDir = Join-Path $out 'releases'

Remove-Item $publishDir, $releasesDir, (Join-Path $out 'shim') -Recurse -Force -ErrorAction SilentlyContinue

# Le lien natif (NativeAOT) cherche vswhere dans le PATH.
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path $installer) { $env:PATH = "$installer;$env:PATH" }

Write-Host "== Tests"
dotnet test (Join-Path $root 'ScreenPilot.sln') -c Release --nologo
if ($LASTEXITCODE) { throw 'Tests en échec' }

Write-Host "== Publication $Version"
dotnet publish (Join-Path $root 'src/ScreenPilot.App') -c Release -r win-x64 -o $publishDir -p:Version=$Version --nologo
if ($LASTEXITCODE) { throw 'Publication de l''app en échec' }
dotnet publish (Join-Path $root 'src/ScreenPilot.Shim') -c Release -r win-x64 -o (Join-Path $out 'shim') -p:Version=$Version --nologo
if ($LASTEXITCODE) { throw 'Publication du lanceur console en échec' }
Copy-Item (Join-Path $out 'shim/screenpilot-shim.exe') (Join-Path $publishDir 'screenpilot.com')
Get-ChildItem $publishDir -Filter *.pdb | Remove-Item

$token = $env:GITHUB_TOKEN
if ($Publish -and -not $token) { $token = (gh auth token) }

if ($Publish) {
    Write-Host "== Release précédente (pour les deltas)"
    vpk download github --repoUrl $Repository --token $token --outputDir $releasesDir
}

Write-Host "== Paquets Velopack"
vpk pack --packId ScreenPilot --packVersion $Version --packDir $publishDir --mainExe screenpilot.exe `
    --packTitle ScreenPilot --packAuthors lfpoulain --icon (Join-Path $root 'src/ScreenPilot.App/Assets/app.ico') `
    --outputDir $releasesDir
if ($LASTEXITCODE) { throw 'vpk pack en échec' }

if ($Publish) {
    Write-Host "== Release GitHub v$Version"
    vpk upload github --repoUrl $Repository --token $token --outputDir $releasesDir `
        --publish --releaseName "ScreenPilot $Version" --tag "v$Version"
    if ($LASTEXITCODE) { throw 'vpk upload en échec' }
}

Get-ChildItem $releasesDir | Select-Object Name, @{ n = 'Mo'; e = { [math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
