<#
.SYNOPSIS
  Fetches a repo-local .NET 10 SDK into .tools\dotnet for machines that do not have one installed.

.DESCRIPTION
  Uses Microsoft's official dotnet-install script (https://dot.net/v1/dotnet-install.ps1), verifies its Authenticode
  signature before running it, and installs into the repository's .tools folder. Nothing is installed system-wide,
  PATH is not modified, and deleting .tools undoes everything.

  You do not need this script if `dotnet --list-sdks` already shows a 10.0.x SDK.
#>
[CmdletBinding()]
param(
    [string]$Channel = '10.0'
)

. "$PSScriptRoot\common.ps1"

$target = Join-Path (Get-RepoRoot) '.tools\dotnet'
if (Test-Path (Join-Path $target 'dotnet.exe')) {
    Write-Host "Repo-local SDK already present: $target"
    & (Join-Path $target 'dotnet.exe') --list-sdks
    return
}

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$ProgressPreference = 'SilentlyContinue'
$temp = Join-Path ([IO.Path]::GetTempPath()) ("noisetrace-bootstrap-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $temp | Out-Null
try {
    $script = Join-Path $temp 'dotnet-install.ps1'
    Invoke-WebRequest -UseBasicParsing 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script
    $sig = Get-AuthenticodeSignature $script
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
        throw "dotnet-install.ps1 does not carry a valid Microsoft signature (status: $($sig.Status)). Aborting."
    }
    New-Item -ItemType Directory -Force $target | Out-Null
    & ([scriptblock]::Create((Get-Content -Raw $script))) -Channel $Channel -InstallDir $target -NoPath
    & (Join-Path $target 'dotnet.exe') --list-sdks
}
finally {
    Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
}
