param(
    [string]$DotNet = 'dotnet',
    [string]$SigningCertificateThumbprint = '',
    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
Push-Location $taskRoot
try {
    $taskDirty = @(git status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0 -or $taskDirty.Count -gt 0) { throw 'Per il pacchetto servono sorgenti salvati in un commit e una cartella Git senza modifiche.' }
    $taskCommit = (git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Revisione Git non disponibile.' }
    $taskVersion = (& $DotNet msbuild ArtUro.Mac/ArtUro.Mac.csproj -getProperty:Version -nologo).Trim()
    if ($LASTEXITCODE -ne 0 -or $taskVersion -notmatch '^[0-9A-Za-z.+-]+$') { throw 'Versione del prodotto non valida.' }
    $taskDist = Join-Path $taskRoot 'dist\windows-beta'
    $taskName = "ArtUro-$taskVersion-win-x64-$($taskCommit.Substring(0,7))"
    $taskStage = [IO.Path]::GetFullPath((Join-Path $taskDist $taskName))
    if (!$taskStage.StartsWith($taskDist + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Destinazione non valida.' }
    if (Test-Path -LiteralPath $taskStage) { throw 'Questa revisione è già stata confezionata. Scegli una cartella di lavoro pulita per ripetere la pubblicazione.' }
    New-Item -ItemType Directory -Path $taskStage -Force | Out-Null
    & $DotNet publish ArtUro.Mac/ArtUro.Mac.csproj -c Release -r win-x64 --self-contained true -p:ContinuousIntegrationBuild=true -o $taskStage
    if ($LASTEXITCODE -ne 0) { throw 'Pubblicazione Windows non riuscita.' }
    foreach ($taskRequired in @('Legal\LICENSE','Legal\BIBLIOTECA_LICENSE.md','Legal\PRIVACY.md','Biblioteca\LICENSE.txt')) {
        if (!(Test-Path -LiteralPath (Join-Path $taskStage $taskRequired))) { throw "Documento mancante: $taskRequired" }
    }
    $taskPrivate = @(Get-ChildItem -LiteralPath $taskStage -Recurse -File | Where-Object { $_.Name -in @('settings.json','.protect_key','arturo-collection.db','download-queue.json','.env') })
    if ($taskPrivate.Count -gt 0) { throw 'Il pacchetto contiene configurazioni o dati personali e non sarà distribuito.' }
    Copy-Item -LiteralPath (Join-Path $taskRoot 'SCHOOLS.md') -Destination $taskStage
    Copy-Item -LiteralPath (Join-Path $taskRoot 'RELEASE_NOTES.md') -Destination $taskStage
    $taskPilot = Join-Path $taskStage 'Pilot'
    New-Item -ItemType Directory -Path $taskPilot -Force | Out-Null
    foreach ($taskDocument in @('PILOT_GUIDE.md','PILOT_CHECKLIST.md')) {
        Copy-Item -LiteralPath (Join-Path $taskRoot ('docs\' + $taskDocument)) -Destination $taskPilot
    }
    $taskExe = Join-Path $taskStage 'ArtUro.exe'
    if ($SigningCertificateThumbprint) {
        $taskSigner = Get-Command signtool.exe -ErrorAction Stop
        & $taskSigner.Source sign /sha1 $SigningCertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $taskExe
        if ($LASTEXITCODE -ne 0) { throw 'Firma del pacchetto non riuscita.' }
    }
    $taskSignature = (Get-AuthenticodeSignature -LiteralPath $taskExe).Status.ToString()
    if ($SigningCertificateThumbprint -and $taskSignature -ne 'Valid') { throw 'La firma richiesta non risulta valida.' }
    $taskSourceName = "$taskName-source.zip"
    $taskSource = Join-Path $taskDist $taskSourceName
    git archive --format=zip --output=$taskSource HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Archivio dei sorgenti non riuscito.' }
    $taskManifest = [ordered]@{
        product = 'ArtUro'; version = $taskVersion; platform = 'win-x64'; sourceCommit = $taskCommit
        sourceArchive = $taskSourceName; sourceSha256 = (Get-FileHash -LiteralPath $taskSource).Hash.ToLowerInvariant()
        createdAtUtc = [DateTimeOffset]::UtcNow.ToString('o'); softwareLicense = 'GPL-3.0-only'; originalLibraryTextsLicense = 'CC-BY-SA-4.0'
        windowsSignature = $taskSignature; executableSha256 = (Get-FileHash -LiteralPath $taskExe).Hash.ToLowerInvariant()
        status = 'beta'; pendingReviews = @('Meisterdrucke e Invaluable','Revisione editoriale completa della Biblioteca')
    }
    $taskManifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskStage 'release-manifest.json') -Encoding utf8
    $taskReport = Join-Path $taskStage 'self-test.json'
    $taskPrevious = $env:ARTURO_TEST_DATA_DIRECTORY
    $taskFixture = Join-Path ([IO.Path]::GetTempPath()) ('ArtUro-package-' + [guid]::NewGuid().ToString('N'))
    try {
        $env:ARTURO_TEST_DATA_DIRECTORY = $taskFixture
        $taskProcess = Start-Process -FilePath $taskExe -ArgumentList ('"--self-test=' + $taskReport + '"') -Wait -PassThru -WindowStyle Hidden
        if ($taskProcess.ExitCode -ne 0) { throw 'Il pacchetto non supera il self-test.' }
        if (!(Test-Path -LiteralPath $taskReport) -or !(Get-Content -LiteralPath $taskReport -Raw | ConvertFrom-Json).ok) { throw 'Rapporto del self-test mancante o non valido.' }
        $taskProcess.Dispose()
    } finally { $env:ARTURO_TEST_DATA_DIRECTORY = $taskPrevious }
    $taskStartup = & (Join-Path $PSScriptRoot 'Test-DesktopStartup.ps1') -Executable $taskExe -ReportPath (Join-Path $taskStage 'startup-smoke.json')
    if ($taskStartup.version -ne $taskVersion) { throw 'La versione visualizzata non coincide con quella del pacchetto.' }
    $taskArchive = Join-Path $taskDist ($taskName + '.zip')
    Compress-Archive -Path (Join-Path $taskStage '*') -DestinationPath $taskArchive -CompressionLevel Optimal
    @($taskArchive,$taskSource) | ForEach-Object { $taskHash = Get-FileHash -LiteralPath $_; $taskHash.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($_) } | Set-Content -LiteralPath (Join-Path $taskDist 'SHA256SUMS.txt') -Encoding ascii
    [pscustomobject]@{ Archive=$taskArchive; Sources=$taskSource; Signature=$taskSignature; Commit=$taskCommit } | ConvertTo-Json
} finally { Pop-Location }
