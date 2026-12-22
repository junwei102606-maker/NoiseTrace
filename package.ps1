<#
.SYNOPSIS
  Builds the release files: self-contained app folder, portable ZIP, installer, Android app, tool for validation packages, source, documents and checksums.

.DESCRIPTION
  Output goes to .\release. A previous version found there is moved to release\archive\<version> first, so that it can be
  returned to. The Windows binaries are not code-signed. The installer step needs Inno Setup (6.5 or later) and the Android
  step a JDK and the Android SDK (android\README.md); without them the script stops unless the step is skipped.
  At the end all files are searched for traces of this PC (build\check-private.ps1).

.EXAMPLE
  .\package.ps1
  .\package.ps1 -SkipInstaller -SkipAndroid
#>
[CmdletBinding()]
param([switch]$SkipInstaller, [switch]$SkipAndroid)

. "$PSScriptRoot\build\common.ps1"

$root = Get-RepoRoot
$dotnet = Get-DotNet
$version = Get-ProductVersion
$release = Join-Path $root 'release'
$app = Join-Path $release 'NoiseTrace'
$zip = Join-Path $release 'NoiseTrace-Portable-win-x64.zip'
$setup = Join-Path $release 'NoiseTrace-Setup-win-x64.exe'
$source = Join-Path $release 'NoiseTrace-Source.zip'
$apk = Join-Path $release 'NoiseTrace-Android.apk'
$tool = Join-Path $release 'NoiseTrace-VerifyTool-win-x64.zip'
$samples = Join-Path $release 'sample-packages'
$documents = Join-Path $release 'documentation'

foreach ($required in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'licenses') {
    if (-not (Test-Path (Join-Path $root $required))) { throw "$required is missing; it must ship with every binary." }
}

New-Item -ItemType Directory -Force $release | Out-Null
# Another version is kept, not overwritten.
$built = Join-Path $app 'NoiseTrace.dll'
if (Test-Path $built) {
    $previous = ([Diagnostics.FileVersionInfo]::GetVersionInfo($built).ProductVersion -split '\+')[0]
    $kept = Join-Path $release "archive\$previous"
    if ($previous -ne $version -and -not (Test-Path $kept)) {
        Write-Host "Keeping version $previous in $kept ..."
        New-Item -ItemType Directory -Force $kept | Out-Null
        foreach ($old in $zip, $setup, $source, $apk, $tool, $samples, $documents, (Join-Path $release 'SHA256SUMS.txt')) { if (Test-Path $old) { Copy-Item $old $kept -Recurse } }
    }
}
foreach ($old in $app, $zip, $setup, $source, $apk, $tool, $samples, $documents) { if (Test-Path $old) { Remove-Item -Recurse -Force $old -Confirm:$false } }

Write-Host "Publishing NoiseTrace $version ..."
# An untrimmed folder rather than one file: LibreHardwareMonitor and Avalonia use reflection, and separate files
# keep the MPL-licensed library replaceable.
Invoke-Checked $dotnet publish (Join-Path $root 'src\NoiseTrace.App\NoiseTrace.App.csproj') -c Release -r win-x64 `
    --self-contained true -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false -o $app --nologo -v minimal

Copy-Item (Join-Path $root 'LICENSE') (Join-Path $app 'LICENSE.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $app
Copy-Item (Join-Path $root 'licenses') $app -Recurse

# NoiseTrace must never ship a kernel driver.
$drivers = @(Get-ChildItem $app -Recurse -File | Where-Object { $_.Extension -eq '.sys' -or $_.Name -match 'WinRing0' })
if ($drivers.Count -gt 0) { throw "Driver files found in the publish output: $($drivers.Name -join ', ')" }

Write-Host 'Creating the portable ZIP ...'
# portable.txt makes the app keep its data next to the executable; the installed version must not contain it.
$staging = Join-Path ([IO.Path]::GetTempPath()) ('noisetrace-portable-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Force $staging | Out-Null
    Copy-Item $app (Join-Path $staging 'NoiseTrace') -Recurse
    'Portable mode: NoiseTrace stores its data in the Data folder next to this file. Delete this file to use your user profile instead.' |
        Out-File (Join-Path $staging 'NoiseTrace\portable.txt') -Encoding ascii
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($staging, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
}
finally {
    if (Test-Path $staging) { Remove-Item -Recurse -Force $staging -Confirm:$false }
}

if (-not $SkipInstaller) {
    $iscc = Get-InnoCompiler
    if (-not $iscc) { throw 'Inno Setup was not found. Install it from https://jrsoftware.org/isdl.php or pass -SkipInstaller.' }
    Write-Host 'Building the installer ...'
    Invoke-Checked $iscc /Qp "/DAppVersion=$version" "/DSourceDir=$app" "/DOutputDir=$release" (Join-Path $root 'installer\NoiseTrace.iss')
}

if (-not $SkipAndroid) {
    Write-Host 'Building the Android app ...'
    $output = Join-Path ([IO.Path]::GetTempPath()) ('noisetrace-android-' + [Guid]::NewGuid().ToString('N'))
    try {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build\android.ps1') -Output $output
        if ($LASTEXITCODE -ne 0) { throw 'The Android app could not be built. Pass -SkipAndroid to leave it out.' }
        Copy-Item (Get-ChildItem $output -Filter *.apk | Select-Object -First 1).FullName $apk
    }
    finally {
        if (Test-Path $output) { Remove-Item -Recurse -Force $output -Confirm:$false }
    }
}

Write-Host 'Publishing the tool for validation packages ...'
# One file that needs nothing installed: whoever collects packages need not be a developer. The samples come from simulated devices and say so.
$staging = Join-Path ([IO.Path]::GetTempPath()) ('noisetrace-tool-' + [Guid]::NewGuid().ToString('N'))
try {
    $folder = Join-Path $staging 'NoiseTrace-VerifyTool'
    Invoke-Checked $dotnet publish (Join-Path $root 'tools\NoiseTrace.VerifyTool\NoiseTrace.VerifyTool.csproj') -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o $folder --nologo -v minimal
    Copy-Item (Join-Path $root 'LICENSE') (Join-Path $folder 'LICENSE.txt')
    Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md'), (Join-Path $root 'tools\NoiseTrace.VerifyTool\README.md') $folder
    Copy-Item (Join-Path $root 'licenses') $folder -Recurse
    Copy-Item (Join-Path $root 'samples\verification') (Join-Path $folder 'sample-packages') -Recurse
    Copy-Item (Join-Path $root 'samples\verification') $samples -Recurse
    [IO.Compression.ZipFile]::CreateFromDirectory($staging, $tool, [IO.Compression.CompressionLevel]::Optimal, $false)
}
finally {
    if (Test-Path $staging) { Remove-Item -Recurse -Force $staging -Confirm:$false }
}

# The documents keep their folders, so that the links between them work.
Write-Host 'Copying documents ...'
New-Item -ItemType Directory -Force $documents, (Join-Path $documents 'assets\brand') | Out-Null
foreach ($name in 'README.md', 'README.zh-CN.md', 'TEST_REPORT.md', 'KNOWN_ISSUES.md', 'HANDOFF.md', 'CHANGELOG.md', 'ROADMAP.md', 'PROJECT.md', 'PROGRESS.md',
    'ARCHITECTURE.md', 'CONTRIBUTING.md', 'SECURITY.md', 'THIRD-PARTY-NOTICES.md', 'LICENSE') { Copy-Item (Join-Path $root $name) $documents }
Copy-Item (Join-Path $root 'docs'), (Join-Path $root 'licenses') $documents -Recurse
# The test report refers to the results of every version and to how they were measured.
New-Item -ItemType Directory -Force (Join-Path $documents 'evaluation') | Out-Null
Copy-Item (Join-Path $root 'evaluation\README.md'), (Join-Path $root 'evaluation\results') (Join-Path $documents 'evaluation') -Recurse
Copy-Item (Join-Path $root 'assets\brand\logo-mark.svg') (Join-Path $documents 'assets\brand')

# The source of exactly the last commit; anything not committed is not part of a release.
$git = @((Join-Path $root '.tools\git\cmd\git.exe'), 'git') | Where-Object { Get-Command $_ -ErrorAction SilentlyContinue } | Select-Object -First 1
if ($git -and (Test-Path (Join-Path $root '.git'))) {
    if (& $git -C $root status --porcelain) { Write-Warning 'There are uncommitted changes. The source archive contains the last commit only.' }
    Invoke-Checked $git -C $root archive --format=zip "--prefix=NoiseTrace-$version/" -o $source HEAD
}
else { Write-Warning 'Git was not found; the source archive was not created.' }

$files = @($zip, $setup, $apk, $tool, $source) | Where-Object { Test-Path $_ }
$files | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_ -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $_ -Leaf) } |
    Out-File (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii

Write-Host 'Searching for traces of this PC ...'
& (Join-Path $root 'build\check-private.ps1') -Path (@($app, $documents, $samples) + $files)

Write-Host ''
Get-Item $files | ForEach-Object { '{0,-40} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
Write-Host 'The Windows files are not code-signed; SmartScreen may warn. The Android app carries a local development key.'
