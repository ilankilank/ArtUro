param([string]$Configuration = 'Release', [string]$DotNet = 'dotnet')
$ErrorActionPreference = 'Stop'
if ($Configuration -ne 'Release') { throw 'La beta Windows usa la configurazione Release.' }
& (Join-Path $PSScriptRoot '..\tools\Publish-WindowsBeta.ps1') -DotNet $DotNet
