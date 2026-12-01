param(
    [Parameter(Mandatory=$true)][string]$Executable,
    [Parameter(Mandatory=$true)][string]$ReportPath
)
$ErrorActionPreference = 'Stop'
$taskExe = [IO.Path]::GetFullPath($Executable)
$taskReport = [IO.Path]::GetFullPath($ReportPath)
$taskBase = Split-Path -Parent $taskExe
$taskConfig = Get-Content -LiteralPath (Join-Path $taskBase 'ArtUro.runtimeconfig.json') -Raw | ConvertFrom-Json
$taskRuntime = $taskConfig.runtimeOptions.includedFrameworks | Where-Object name -eq Microsoft.NETCore.App | Select-Object -First 1
$taskDeps = Get-Content -LiteralPath (Join-Path $taskBase 'ArtUro.deps.json') -Raw | ConvertFrom-Json
if (!$taskRuntime -or !$taskDeps.libraries.PSObject.Properties[('runtimepack.Microsoft.NETCore.App.Runtime.win-x64/' + $taskRuntime.version)]) {
    throw 'Cartella non autonoma o incoerente: runtimeconfig e dipendenze devono provenire dalla stessa pubblicazione Windows.'
}
foreach ($taskNative in @('coreclr.dll','hostfxr.dll','hostpolicy.dll','System.Private.CoreLib.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $taskBase $taskNative))) { throw "Runtime incompleto: manca $taskNative" }
}
$taskPreviousProfile = $env:ARTURO_TEST_DATA_DIRECTORY
$taskPreviousGui = $env:DOTNET_DISABLE_GUI_ERRORS
$taskProcess = $null
try {
    $env:ARTURO_TEST_DATA_DIRECTORY = Join-Path ([IO.Path]::GetTempPath()) ('ArtUro-startup-' + [guid]::NewGuid().ToString('N'))
    $env:DOTNET_DISABLE_GUI_ERRORS = '1'
    $taskProcess = Start-Process -FilePath $taskExe -ArgumentList ('"--startup-smoke=' + $taskReport + '"') -WindowStyle Hidden -PassThru
    if (!$taskProcess.WaitForExit(45000)) { $taskProcess.Kill(); $taskProcess.WaitForExit(); throw 'La prova di avvio non termina entro 45 secondi.' }
    if ($taskProcess.ExitCode -ne 0 -or !(Test-Path -LiteralPath $taskReport)) { throw "Avvio non riuscito (codice $($taskProcess.ExitCode))." }
    $taskResult = Get-Content -LiteralPath $taskReport -Raw | ConvertFrom-Json
    if (!$taskResult.ok -or !$taskResult.nativeWindow -or !$taskResult.versionMatches -or $taskResult.windowType -ne 'MainWindow') { throw 'La finestra principale non è stata aperta correttamente o la versione visualizzata non coincide con la build.' }
    $taskResult
} finally {
    if ($taskProcess) { $taskProcess.Dispose() }
    $env:ARTURO_TEST_DATA_DIRECTORY = $taskPreviousProfile
    $env:DOTNET_DISABLE_GUI_ERRORS = $taskPreviousGui
}
