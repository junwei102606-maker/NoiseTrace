# Shared helpers for the NoiseTrace build scripts. Dot-source this file: . "$PSScriptRoot\common.ps1"
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:RepoRoot = Split-Path -Parent $PSScriptRoot
$script:ToolsDir = Join-Path $RepoRoot '.tools'

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
# Avalonia's build package reports anonymous build statistics unless this is set (compile time only, never in the app).
$env:AVALONIA_TELEMETRY_OPTOUT = '1'

function Get-RepoRoot { $script:RepoRoot }

# Returns the dotnet executable to use: a repo-local SDK in .tools (created by bootstrap.ps1) wins,
# otherwise whatever is on PATH. Fails with instructions when neither exists.
function Get-DotNet {
    $local = Join-Path $script:ToolsDir 'dotnet\dotnet.exe'
    if (Test-Path $local) { return $local }
    $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    throw "The .NET SDK was not found. Install the .NET 10 SDK (https://dotnet.microsoft.com/download) or run build\bootstrap.ps1 to fetch a repo-local copy."
}

# Returns the Inno Setup command-line compiler, or $null when it is not installed.
function Get-InnoCompiler {
    $candidates = @(
        (Join-Path $script:ToolsDir 'innosetup\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    $onPath = Get-Command iscc -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    return $null
}

# Reads <VersionPrefix> from Directory.Build.props (the single source of truth for the product version).
function Get-ProductVersion {
    $props = Get-Content (Join-Path $script:RepoRoot 'Directory.Build.props') -Raw
    $m = [regex]::Match($props, '<VersionPrefix>([^<]+)</VersionPrefix>')
    if (-not $m.Success) { throw 'VersionPrefix not found in Directory.Build.props' }
    $m.Groups[1].Value.Trim()
}

# Usage: Invoke-Checked <exe> <arguments...>. A plain function without param(), so that PowerShell does not try to bind
# arguments such as -o or -v to its own common parameters.
function Invoke-Checked {
    $file, $rest = $args
    & $file @rest
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code ${LASTEXITCODE}: $file $($rest -join ' ')" }
}
