# Downloads the recordings listed in catalogue.json into the folder "files" and checks their SHA-256.
# Works with Windows PowerShell 5.1 and later. Files that are already there and intact are not downloaded again.
#
#   powershell -ExecutionPolicy Bypass -File fetch.ps1            download, check, make mono WAV copies
#   powershell -ExecutionPolicy Bypass -File fetch.ps1 -NoConvert only download and check
#   powershell -ExecutionPolicy Bypass -File fetch.ps1 -CheckOnly only check what is there
#
# The mono WAV copies (files\wav) are what the evaluation reads. They are made by convert.py, which needs Python 3 with
# the packages numpy and soundfile (pip install numpy soundfile).
param(
    [switch]$CheckOnly,
    [switch]$NoConvert,
    [string]$Python = 'python',
    [int]$PauseSeconds = 2
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$agent = 'Mozilla/5.0 (compatible; audio-research)'
$files = Join-Path $PSScriptRoot 'files'
if (-not (Test-Path -LiteralPath $files)) { New-Item -ItemType Directory -Path $files | Out-Null }

$json = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'catalogue.json'), [Text.Encoding]::UTF8)
$recordings = (ConvertFrom-Json $json).recordings

function Test-Recording($entry, $path) {
    if (-not (Test-Path -LiteralPath $path)) { return $false }
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $entry.sha256
}

# Did the site answer "too many requests"?
function Test-Busy($failure) {
    $web = $failure.Exception.GetBaseException() -as [Net.WebException]
    return [bool]($web -and $web.Response -and [int]$web.Response.StatusCode -eq 429)
}

# Downloads a file, or the bytes $first to $last of one, and goes on where a broken connection stopped.
function Save-Bytes($url, $path, [long]$first, [long]$last, [bool]$part) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    $failures = 0
    while ($true) {
        $have = 0
        if (Test-Path -LiteralPath $path) { $have = (Get-Item -LiteralPath $path).Length }
        if ($have -ge $last - $first + 1) { return }
        $response = $null; $output = $null
        try {
            $request = [Net.HttpWebRequest]::Create($url)
            $request.UserAgent = $agent
            $request.Timeout = 100000
            $request.ReadWriteTimeout = 60000
            $ranged = $part -or $have -gt 0
            if ($ranged) { $request.AddRange($first + $have, $last) }
            $response = $request.GetResponse()
            $partial = [int]$response.StatusCode -eq 206
            if ($part -and -not $partial) { throw 'the server does not send parts of files' }
            $mode = if ($partial) { [IO.FileMode]::Append } else { [IO.FileMode]::Create }
            $output = New-Object IO.FileStream($path, $mode)
            $response.GetResponseStream().CopyTo($output)
            $start = if ($partial) { $have } else { 0 }
            if ($response.ContentLength -gt $output.Length - $start) { throw 'the connection was closed too early' }
            return
        }
        catch {
            $now = if ($output) { $output.Length } else { $have }
            # Slow connections break often. That only counts as a failure when nothing arrived at all.
            if ($now -le $have) { $failures++ }
            Write-Host "  $($_.Exception.Message) ($now bytes so far)"
            if ($failures -ge 4) { throw }
            Start-Sleep -Seconds ($(if (Test-Busy $_) { 60 } else { 15 }) * [Math]::Max(1, $failures))
        }
        finally {
            if ($output) { $output.Dispose() }
            if ($response) { $response.Dispose() }
        }
    }
}

# Some data sets are single ZIP files of many gigabytes. The catalogue says where in the ZIP the recording begins, so only
# that part is requested. The checksum of the unpacked file is compared like that of every other recording.
function Save-ZipEntry($entry, $path) {
    $zip = $entry.zipEntry
    $packed = "$path.zip"
    # Before the data: 30 bytes, the name and some extra fields whose length is only known from these 30 bytes.
    Save-Bytes $entry.downloadUrl $packed $zip.offset ($zip.offset + 30 + $zip.name.Length + 600 + $zip.compressedBytes) $true
    $source = [IO.File]::OpenRead($packed)
    try {
        $reader = New-Object IO.BinaryReader($source)
        $head = $reader.ReadBytes(30)
        if ([BitConverter]::ToUInt32($head, 0) -ne 0x04034b50) { throw 'the ZIP file at the source has changed' }
        [void]$source.Seek([BitConverter]::ToUInt16($head, 26) + [BitConverter]::ToUInt16($head, 28), [IO.SeekOrigin]::Current)
        $output = [IO.File]::Create($path)
        try {
            if ($zip.method -eq 8) { (New-Object IO.Compression.DeflateStream($source, [IO.Compression.CompressionMode]::Decompress)).CopyTo($output) }
            else {
                $data = $reader.ReadBytes([int]$zip.compressedBytes)
                $output.Write($data, 0, $data.Length)
            }
        }
        finally { $output.Dispose() }
    }
    finally { $source.Dispose() }
    Remove-Item -LiteralPath $packed -Force
}

# What the sites ask for in robots.txt or enforce with "too many requests".
function Get-Pause($entry) {
    switch -Wildcard ($entry.downloadUrl) {
        'https://zenodo.org/*' { return [Math]::Max(10, $PauseSeconds) }
        'https://upload.wikimedia.org/*' { return [Math]::Max(30, $PauseSeconds) }
        default { return $PauseSeconds }
    }
}

$bad = @()
$refused = @()
$fetched = 0
foreach ($entry in $recordings) {
    $path = Join-Path $files $entry.file
    if (Test-Recording $entry $path) { continue }
    if ($CheckOnly) { $bad += "$($entry.id): missing or changed"; continue }

    $site = ([uri]$entry.downloadUrl).Host
    if ($refused -contains $site) { $bad += "$($entry.id): not tried, $site wants fewer requests; run the script again later"; continue }

    Write-Host "Fetching $($entry.id) ..."
    $part = "$path.part"
    try {
        if ($entry.zipEntry) { Save-ZipEntry $entry $part }
        else { Save-Bytes $entry.downloadUrl $part 0 ($entry.bytes - 1) $false }
    }
    catch {
        $bad += "$($entry.id): download failed"
        if (Test-Busy $_) { $refused += $site }
        continue
    }
    if (Test-Recording $entry $part) {
        Move-Item -LiteralPath $part -Destination $path -Force
        $fetched++
    }
    else {
        # Never use a file whose content is not the one that was examined.
        Remove-Item -LiteralPath $part -Force
        $bad += "$($entry.id): the file at the source has changed (checksum differs)"
    }
    Start-Sleep -Seconds (Get-Pause $entry)
}

Write-Host "$($recordings.Count) recordings listed, $fetched downloaded, $($bad.Count) problem(s)."
$bad | ForEach-Object { Write-Host "  $_" }

if (-not $CheckOnly -and -not $NoConvert) {
    & $Python -I (Join-Path $PSScriptRoot 'convert.py') $PSScriptRoot
    if ($LASTEXITCODE -ne 0) { $bad += 'conversion failed' }
}
if ($bad.Count -gt 0) { exit 1 }
