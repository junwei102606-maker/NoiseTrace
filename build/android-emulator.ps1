# Runs the instrumented tests of the Android app on a running emulator or phone, against the real probe server on this PC.
#
#   powershell -File build\android-emulator.ps1 -Serial emulator-5580                    all tests
#   powershell -File build\android-emulator.ps1 -Serial emulator-5580 -Desktop           with the complete desktop application instead of the bench
#   powershell -File build\android-emulator.ps1 -Serial emulator-5580 -Pictures <folder> pictures of every page, 2 languages x 2 themes
#
# The app and the bench find each other through "adb reverse"; the server listens on 127.0.0.1 only. The sound is an artificial
# test signal of the debug build, which the PC marks as simulated data. No microphone of this PC is used.
param(
    [Parameter(Mandatory)][string]$Serial,
    [string]$Pictures,
    [string]$Class,
    [switch]$Full,  # the validation in full length with the microphone of the device; the result is in its log
    [switch]$SkipBuild,
    [switch]$Desktop,
    [string]$Tools  # as in android.ps1
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$tools = if ($Tools) { (Resolve-Path $Tools).Path } else { Join-Path $root '.tools' }
$env:JAVA_HOME = Join-Path $tools 'jdk21'
$env:ANDROID_HOME = Join-Path $tools 'android-sdk'
$env:ANDROID_USER_HOME = Join-Path $tools 'android-home'
$env:GRADLE_USER_HOME = Join-Path $tools 'gradle-home'
$env:PATH = "$env:SystemRoot\System32;$env:SystemRoot" # for this script only: the test runner stumbles over unusual entries
$env:DOTNET_ROOT = Join-Path $tools 'dotnet'
$adb = Join-Path $env:ANDROID_HOME 'platform-tools\adb.exe'
$package = 'io.github.noisetrace.probe'
$apks = Join-Path $root 'android\app\build\outputs\apk'

if (-not $SkipBuild) {
    Push-Location (Join-Path $root 'android')
    & .\gradlew.bat :app:assembleDebug :app:assembleDebugAndroidTest -q --console=plain --no-daemon # a daemon would keep the output of this script open
    $failed = $LASTEXITCODE
    Pop-Location
    if ($failed) { throw 'The build failed.' }
    & (Join-Path $tools 'dotnet\dotnet.exe') build (Join-Path $root 'android\tools\ProbeBench\ProbeBench.csproj') --artifacts-path (Join-Path $root '.artifacts\android-net') -v q --nologo
    if ($LASTEXITCODE) { throw 'ProbeBench does not build.' }
    & (Join-Path $tools 'dotnet\dotnet.exe') build (Join-Path $root 'android\tools\DesktopBench\DesktopBench.csproj') --artifacts-path (Join-Path $root '.artifacts\android-net') -v q --nologo
    if ($LASTEXITCODE) { throw 'DesktopBench does not build.' }
}

# An adb server of its own: the usual one (5037) is shared with every other Android tool on this PC, and versions that differ stop
# each other. Emulators must be started with the same variable, or connected with "adb connect 127.0.0.1:<port + 1>".
if (-not $env:ANDROID_ADB_SERVER_PORT) { $env:ANDROID_ADB_SERVER_PORT = '5137' }
# A server started by a plain call would keep the output of this script open.
if (-not (Get-NetTCPConnection -State Listen -LocalPort $env:ANDROID_ADB_SERVER_PORT -ErrorAction Ignore)) { Start-Process $adb -ArgumentList 'start-server' -WindowStyle Hidden; Start-Sleep 4 }
if ($Serial -match '^(127\.0\.0\.1|localhost):') { & $adb connect $Serial | Out-Null }
if ((& $adb -s $Serial get-state) -ne 'device') { throw "$Serial is not connected." }

$work = Join-Path $root '.artifacts\android\bench-emulator'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $work | Out-Null
$bench = if ($Desktop) { Start-Process (Join-Path $root '.artifacts\android-net\bin\DesktopBench\debug\DesktopBench.exe') -ArgumentList "`"$work`"", 47810 -PassThru -WindowStyle Hidden -RedirectStandardOutput "$work.log" -RedirectStandardError "$work.err" }
    else { Start-Process (Join-Path $root '.artifacts\android-net\bin\ProbeBench\debug\ProbeBench.exe') -ArgumentList "`"$work`"", 47811, 47810 -PassThru -WindowStyle Hidden }
try {
    Start-Sleep $(if ($Desktop) { 15 } else { 2 })
    foreach ($port in 47810, 47811) { & $adb -s $Serial reverse "tcp:$port" "tcp:$port" | Out-Null }
    $sdk = [int](& $adb -s $Serial shell getprop ro.build.version.sdk)

    function Install-App {
        & $adb -s $Serial uninstall $package | Out-Null
        & $adb -s $Serial install -r -t (Join-Path $apks 'debug\app-debug.apk') | Out-Null
        & $adb -s $Serial install -r -t (Join-Path $apks 'androidTest\debug\app-debug-androidTest.apk') | Out-Null
    }
    function Invoke-Test([string]$Test, [string]$PictureName) {
        $arguments = @('-s', $Serial, 'shell', 'am', 'instrument', '-w', '-r', '-e', $(if ($Desktop) { 'desktop' } else { 'bench' }), '47810')
        if ($Test) { $arguments += '-e', 'class', $Test }
        if ($PictureName) { $arguments += '-e', 'pictures', $PictureName }
        if ($Full) { $arguments += '-e', 'full', 'yes' }
        & $adb @arguments "$package.test/androidx.test.runner.AndroidJUnitRunner"
    }

    if ($Pictures) {
        New-Item -ItemType Directory -Force $Pictures | Out-Null
        foreach ($language in 'en', 'zh-Hans-CN') {
            foreach ($night in 'yes', 'no') {
                Install-App
                & $adb -s $Serial shell cmd uimode night $night | Out-Null
                if ($sdk -ge 33) { & $adb -s $Serial shell cmd locale set-app-locales $package --locales $language | Out-Null }
                $name = "$($language.Substring(0, 2))-$(if ($night -eq 'yes') { 'dark' } else { 'light' })"
                foreach ($test in 'pictures', 'validation_with_the_PC') { # one after the other, each in a new process
                    Invoke-Test "$package.AppTest#$test" $name | Select-String 'OK \(|FAILURES|AssertionError|not on the screen|timed out' | ForEach-Object { "$name  $test  $($_.Line.Trim())" }
                }
                & $adb -s $Serial pull "/sdcard/Android/data/$package/files/." $Pictures | Out-Null
            }
        }
    }
    else {
        Install-App
        $result = Invoke-Test $(if ($Desktop) { "$package.AppTest#with_the_desktop_application" } else { $Class })
        $result | Where-Object { $_ -match 'INSTRUMENTATION_STATUS: (test|stack)=|INSTRUMENTATION_STATUS_CODE: (0|-[0-9])|^OK|FAILURES|Tests run|AssertionError|Exception' }
        if (-not ($result -match '^OK \(')) {
            & $adb -s $Serial pull "/sdcard/Android/data/$package/files/failure.png" (Join-Path $work 'failure.png')
            exit 1
        }
    }
}
finally {
    if (-not $bench.HasExited) { Stop-Process -Id $bench.Id }
    & $adb -s $Serial shell settings delete global noisetrace_test_signal | Out-Null
    & $adb -s $Serial reverse --remove-all | Out-Null
}
