# Builds and tests the Android app (android/). Everything it needs lives below .tools, nothing is installed globally.
#
#   powershell -File build\android.ps1                 unit tests, lint, signed release APK in artifacts\android
#   powershell -File build\android.ps1 -EndToEnd       also runs the app's client against the real probe server of the PC side
#
# Needed once: a JDK 21 in .tools\jdk21 and the Android SDK (android\tools\install-sdk.ps1, which asks for Google's licence).
# Signing: .tools\android-signing\signing.properties is made on first use with a local development key. An app that is published
# must be signed with a key the owner of the project makes and keeps; Android accepts updates only with the same key.
param(
    [switch]$EndToEnd,
    [string]$Output,
    [string]$Tools  # folder with the JDK, the Android SDK and .NET; default .tools in this repository (a git worktree has none of its own)
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$tools = if ($Tools) { (Resolve-Path $Tools).Path } else { Join-Path $root '.tools' }
if (-not $Output) { $Output = Join-Path $root 'artifacts\android' }
$env:JAVA_HOME = Join-Path $tools 'jdk21'
$env:ANDROID_HOME = Join-Path $tools 'android-sdk'
$env:ANDROID_USER_HOME = Join-Path $tools 'android-home'
$env:GRADLE_USER_HOME = Join-Path $tools 'gradle-home'
$env:PATH = "$env:SystemRoot\System32;$env:SystemRoot" # for this script only: the test runner stumbles over unusual entries
foreach ($needed in $env:JAVA_HOME, (Join-Path $env:ANDROID_HOME 'platforms')) { if (-not (Test-Path $needed)) { throw "Missing: $needed" } }

$signing = Join-Path $tools 'android-signing'
$properties = Join-Path $signing 'signing.properties'
if (-not (Test-Path $properties)) {
    New-Item -ItemType Directory -Force $signing | Out-Null
    $bytes = New-Object byte[] 24
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $password = [Convert]::ToBase64String($bytes).Replace('+', 'A').Replace('/', 'B')
    $store = Join-Path $signing 'development.p12'
    & "$env:JAVA_HOME\bin\keytool.exe" -genkeypair -alias development -keystore $store -storetype PKCS12 -storepass $password -keyalg RSA -keysize 3072 -validity 10000 -dname 'CN=NoiseTrace local development'
    if ($LASTEXITCODE -ne 0) { throw 'keytool failed' }
    $text = "storeFile=$($store.Replace('\', '/'))`nstorePassword=$password`nkeyAlias=development`nkeyPassword=$password`n"
    [IO.File]::WriteAllText($properties, $text)
}

function Invoke-Gradle([string[]]$Arguments) {
    Push-Location (Join-Path $root 'android')
    try {
        # Without a daemon: it would outlive this script and keep the output of whoever called it open.
        & .\gradlew.bat @Arguments --console=plain --no-daemon
        if ($LASTEXITCODE -ne 0) { throw "Gradle failed: $Arguments" }
    }
    finally { Pop-Location }
}

$bench = $null
try {
    if ($EndToEnd) {
        $dotnet = Join-Path $tools 'dotnet\dotnet.exe'
        $work = Join-Path $root '.artifacts\android\bench-e2e'
        if (Test-Path $work) { Remove-Item $work -Recurse -Force }
        New-Item -ItemType Directory -Force $work | Out-Null
        & $dotnet build (Join-Path $root 'android\tools\ProbeBench\ProbeBench.csproj') --artifacts-path (Join-Path $root '.artifacts\android-net') -v q --nologo
        if ($LASTEXITCODE -ne 0) { throw 'ProbeBench does not build' }
        $env:DOTNET_ROOT = Join-Path $tools 'dotnet'
        $bench = Start-Process (Join-Path $root '.artifacts\android-net\bin\ProbeBench\debug\ProbeBench.exe') -ArgumentList "`"$work`"", 47801, 47800 -PassThru -WindowStyle Hidden
        $env:NOISETRACE_PROBE_BENCH = '47800'
        Start-Sleep 3
    }
    Invoke-Gradle ':core:test', ':app:testDebugUnitTest', ':app:lintRelease', ':app:assembleRelease', "-Pnoisetrace.signing=$properties"
}
finally {
    if ($bench -and -not $bench.HasExited) { Stop-Process -Id $bench.Id }
    $env:NOISETRACE_PROBE_BENCH = $null
}

$apk = Get-Item (Join-Path $root 'android\app\build\outputs\apk\release\app-release.apk')
$verify = & (Join-Path $env:ANDROID_HOME 'build-tools\37.0.0\apksigner.bat') verify --verbose $apk.FullName
if ($LASTEXITCODE -ne 0) { throw 'The APK is not signed correctly.' }
$version = [regex]::Match([IO.File]::ReadAllText((Join-Path $root 'Directory.Build.props')), '<VersionPrefix>([0-9.]+)<').Groups[1].Value
New-Item -ItemType Directory -Force $Output | Out-Null
$target = Join-Path $Output "NoiseTrace-Probe-$version-android.apk"
Copy-Item $apk.FullName $target -Force
$hash = (Get-FileHash $target -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$target.sha256", "$hash  $(Split-Path $target -Leaf)`n")
"{0}  {1:N0} bytes  SHA-256 {2}" -f $target, (Get-Item $target).Length, $hash
