<#
.SYNOPSIS
  One-step run of the automated test suite.

.DESCRIPTION
  By default runs every test that does not need real hardware (synthetic signals and simulated telemetry only).
  Tests that touch a real microphone, real sensors or the local network are tagged Category=Hardware and are
  skipped unless -IncludeHardware is given.

.EXAMPLE
  .\test.ps1
  .\test.ps1 -IncludeHardware
  .\test.ps1 -Filter "FullyQualifiedName~Fft"
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$IncludeHardware,
    [string]$Filter
)

. "$PSScriptRoot\build\common.ps1"

$dotnet = Get-DotNet
$filters = @()
if (-not $IncludeHardware) { $filters += 'Category!=Hardware' }
if ($Filter) { $filters += "($Filter)" }

$arguments = @('test', 'NoiseTrace.slnx', '-c', $Configuration, '--nologo', '-v', 'minimal',
    '--logger', 'trx', '--results-directory', (Join-Path (Get-RepoRoot) 'artifacts\TestResults'))
if ($filters.Count -gt 0) { $arguments += @('--filter', ($filters -join '&')) }

Push-Location (Get-RepoRoot)
try {
    Invoke-Checked $dotnet @arguments
}
finally {
    Pop-Location
}
