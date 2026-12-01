param(
    [string]$Configuration = 'Release',
    [string]$Python = 'python',
    [string]$DotNet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$projectDirectory = [IO.Path]::GetFullPath($PSScriptRoot)
$productVersion = (& $DotNet msbuild (Join-Path $projectDirectory 'ArtUro.Mac.csproj') -getProperty:Version -nologo).Trim()
if ($LASTEXITCODE -ne 0 -or $productVersion -notmatch '^[0-9A-Za-z.+-]+$') { throw 'Versione non disponibile.' }
$distributionRoot = [IO.Path]::GetFullPath((Join-Path $projectDirectory 'dist'))
if (!$distributionRoot.StartsWith($projectDirectory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'La cartella di pubblicazione non appartiene al progetto macOS.'
}
if (!(Test-Path -LiteralPath $distributionRoot)) {
    New-Item -ItemType Directory -Path $distributionRoot | Out-Null
}

foreach ($runtime in @('osx-arm64', 'osx-x64')) {
    $raw = Join-Path $distributionRoot ('raw-' + $runtime)
    if (Test-Path -LiteralPath $raw) { Remove-Item -LiteralPath $raw -Recurse -Force }

    Write-Host "Pubblicazione per $runtime..." -ForegroundColor Cyan
    & $DotNet publish (Join-Path $projectDirectory 'ArtUro.Mac.csproj') -c $Configuration -r $runtime --self-contained true -o $raw
    if ($LASTEXITCODE -ne 0) { throw "Pubblicazione non riuscita per $runtime" }

    $app = Join-Path $distributionRoot ("ArtUro-$runtime.app")
    if (Test-Path -LiteralPath $app) { Remove-Item -LiteralPath $app -Recurse -Force }

    $contents = Join-Path $app 'Contents'
    $macos = Join-Path $contents 'MacOS'
    $resources = Join-Path $contents 'Resources'

    New-Item -ItemType Directory -Path $macos -Force | Out-Null
    New-Item -ItemType Directory -Path $resources -Force | Out-Null

    Copy-Item -LiteralPath (Join-Path $projectDirectory 'Info.plist') -Destination $contents
    Copy-Item -Path (Join-Path $raw '*') -Destination $macos -Recurse -Force

    if (Test-Path (Join-Path $projectDirectory 'Assets')) {
        Copy-Item -Path (Join-Path $projectDirectory 'Assets\*') -Destination $resources -Force
    }

    if (Test-Path (Join-Path $raw 'Biblioteca')) {
        Copy-Item -Path (Join-Path $raw 'Biblioteca') -Destination $resources -Recurse -Force
    }

    $zip = Join-Path $distributionRoot ("ArtUro-$productVersion-$runtime-unsigned.zip")
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }

    Write-Host "Creazione pacchetto ZIP per $runtime..." -ForegroundColor Cyan
    & $Python (Join-Path $projectDirectory 'package_mac.py') $app $zip
    if ($LASTEXITCODE -ne 0) { throw "Creazione ZIP non riuscita per $runtime" }

    Write-Host "Pacchetto pronto: $zip" -ForegroundColor Green
}
