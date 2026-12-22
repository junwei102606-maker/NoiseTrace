<#
.SYNOPSIS
  One-step local build of the whole NoiseTrace solution.

.EXAMPLE
  .\build.ps1                 # Release build
  .\build.ps1 -Configuration Debug
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release'
)

. "$PSScriptRoot\build\common.ps1"

$dotnet = Get-DotNet
Push-Location (Get-RepoRoot)
try {
    Invoke-Checked $dotnet build NoiseTrace.slnx -c $Configuration --nologo -v minimal
    Write-Host ""
    Write-Host "Build succeeded. Run the app with:" -ForegroundColor Green
    Write-Host "  $dotnet run --project src\NoiseTrace.App -c $Configuration"
}
finally {
    Pop-Location
}
