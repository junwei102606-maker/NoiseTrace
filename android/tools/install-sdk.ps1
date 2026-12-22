# Installs the Android SDK packages needed to build and test the NoiseTrace phone app, into one folder and nothing global.
#
# The packages are Google's and come under the "Android Software Development Kit License Agreement"
# (licence id android-sdk-license, https://developer.android.com/studio/terms). Whoever runs this script with
# -AcceptAndroidSdkLicense accepts that agreement. The script refuses to install a package that is under any other licence.
param(
    [Parameter(Mandatory)][string]$JavaHome,
    [string]$SdkRoot,
    [string]$UserHome,
    [switch]$WithoutEmulator,
    [switch]$AcceptAndroidSdkLicense
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (-not $SdkRoot) { $SdkRoot = Join-Path $PSScriptRoot '..\..\.tools\android-sdk' }
if (-not $UserHome) { $UserHome = Join-Path $PSScriptRoot '..\..\.tools\android-home' }
$repository = 'https://dl.google.com/android/repository'
$licence = 'android-sdk-license'

$packages = @('platform-tools', 'platforms;android-37.0', 'build-tools;37.0.0')
if (-not $WithoutEmulator) {
    $packages += 'emulator', 'system-images;android-37.0;default;x86_64', 'system-images;android-26;default;x86_64'
}
if (-not $AcceptAndroidSdkLicense) {
    "Would install: $($packages -join ', ')"
    "All of them are under $licence. Read https://developer.android.com/studio/terms, then run again with -AcceptAndroidSdkLicense."
    exit 1
}

New-Item -ItemType Directory -Force $SdkRoot, $UserHome | Out-Null
$SdkRoot = (Resolve-Path $SdkRoot).Path
$env:JAVA_HOME = (Resolve-Path $JavaHome).Path
$env:ANDROID_USER_HOME = (Resolve-Path $UserHome).Path
$env:ANDROID_HOME = $SdkRoot

# Every package must name exactly the accepted licence in Google's own catalogue.
$catalogue = @{}
foreach ($url in "$repository/repository2-3.xml", "$repository/sys-img/android/sys-img2-3.xml") {
    [xml]$xml = (New-Object Net.WebClient).DownloadString($url)
    foreach ($p in $xml.DocumentElement.remotePackage) { if ($p.channelRef.ref -eq 'channel-0') { $catalogue[$p.path] = $p } }
}
foreach ($name in $packages + 'cmdline-tools;latest') {
    if (-not $catalogue.ContainsKey($name)) { throw "$name is not in the catalogue." }
    if ($catalogue[$name].'uses-license'.ref -ne $licence) { throw "$name needs another licence: $($catalogue[$name].'uses-license'.ref)" }
}

$sdkmanager = Join-Path $SdkRoot 'cmdline-tools\latest\bin\sdkmanager.bat'
if (-not (Test-Path $sdkmanager)) {
    $archive = $catalogue['cmdline-tools;latest'].archives.archive | Where-Object { $_.'host-os' -eq 'windows' } | Select-Object -First 1
    $zip = Join-Path $SdkRoot 'cmdline-tools.zip'
    Invoke-WebRequest -UseBasicParsing "$repository/$($archive.complete.url)" -OutFile $zip
    $expected = $archive.complete.checksum
    if ($expected -isnot [string]) { $expected = $expected.'#text' }
    if ((Get-FileHash $zip -Algorithm SHA1).Hash -ne $expected) { Remove-Item $zip; throw 'Checksum of the command line tools does not match.' }
    $unpacked = Join-Path $SdkRoot 'cmdline-tools-unpacked'
    New-Item -ItemType Directory -Force $unpacked, (Join-Path $SdkRoot 'cmdline-tools') | Out-Null
    & "$env:SystemRoot\System32\tar.exe" -xf $zip -C $unpacked
    Move-Item (Join-Path $unpacked 'cmdline-tools') (Join-Path $SdkRoot 'cmdline-tools\latest')
    Remove-Item $unpacked, $zip -Recurse
}

# One answer for the one licence checked above; anything else sdkmanager might ask gets no answer and is not installed.
# The names contain semicolons, which a batch file would take for separators.
$list = Join-Path $SdkRoot 'packages.txt'
[IO.File]::WriteAllLines($list, $packages)
'y' | & $sdkmanager "--sdk_root=$SdkRoot" "--package_file=$list"
if ($LASTEXITCODE -ne 0) { throw "sdkmanager failed ($LASTEXITCODE)." }
& $sdkmanager "--sdk_root=$SdkRoot" --list_installed
