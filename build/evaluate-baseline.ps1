<#
.SYNOPSIS
  Runs the evaluation with the diagnosis of an older version, to see what a change is worth on the same cases.

.EXAMPLE
  .\build\evaluate-baseline.ps1 -Tag v0.9.0 -Set stress -Out .artifacts\eval-out\v0.9.0
#>
[CmdletBinding()]
param([string]$Tag = 'v0.9.0', [Parameter(Mandatory)][string]$Set, [Parameter(Mandatory)][string]$Out, [string]$PerCase, [string]$Unlock, [string]$Log)
. "$PSScriptRoot\common.ps1"
$root = Get-RepoRoot
$old = Join-Path $root ".artifacts\baseline-$Tag"
$git = @((Join-Path $root '.tools\git\cmd\git.exe'), 'git') | Where-Object { Get-Command $_ -ErrorAction SilentlyContinue } | Select-Object -First 1
if (-not (Test-Path $old)) { Invoke-Checked $git -C $root worktree add --detach $old $Tag }
# The cases and the scoring of today with the analysis of then.
Remove-Item (Join-Path $old 'evaluation') -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root 'evaluation') $old -Recurse -Force -Exclude files
# The locked cases need a package that the oldest version does not know.
$versions = Join-Path $old 'Directory.Packages.props'
$concentus = Select-String -Path (Join-Path $root 'Directory.Packages.props') -Pattern 'Include="Concentus"' | Select-Object -First 1
if (-not (Select-String -Path $versions -Pattern 'Include="Concentus"' -Quiet)) {
    [IO.File]::WriteAllText($versions, [IO.File]::ReadAllText($versions).Replace('</Project>', "  <ItemGroup>$($concentus.Line.Trim())</ItemGroup>
</Project>"))
}
$project = Join-Path $old 'evaluation\NoiseTrace.Evaluation\NoiseTrace.Evaluation.csproj'
$env:NOISETRACE_REAL_AUDIO = Join-Path $root 'evaluation\real-audio'
$env:DOTNET_ROOT = Split-Path (Get-DotNet)
$arguments = @($Set, '--out', $Out)
if ($PerCase) { $arguments += '--per-case', $PerCase }
if ($Unlock) { $arguments += '--unlock', $Unlock }
if ($Log) { $arguments += '--log', $Log }
Invoke-Checked (Get-DotNet) build $project -c Release "-p:OlderVersion=$Tag" $(if ($Set -ne 'test') { '-p:WithoutLocked=true' } else { '-p:Locked=true' }) -v quiet --nologo
Invoke-Checked (Join-Path $old 'artifacts\bin\NoiseTrace.Evaluation\release\NoiseTrace.Evaluation.exe') @($arguments)