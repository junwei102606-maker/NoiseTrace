<#
.SYNOPSIS
  Fails when release files contain traces of the PC they were built on.

.DESCRIPTION
  Searches every file, also inside ZIP and APK archives, for the user name, computer name, home and repository folder, and
  the names of the main board, graphics card, processor and disks of this PC. Both UTF-8 and UTF-16 text is found, so
  compiled files are covered. Nothing found is printed in full, only where it was found and what kind of name it is.

.EXAMPLE
  .\build\check-private.ps1 -Path release
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string[]]$Path, [string[]]$Also = @())

. "$PSScriptRoot\common.ps1"
$words = [ordered]@{ 'user name' = @($env:USERNAME); 'computer name' = @($env:COMPUTERNAME); 'home folder' = @($env:USERPROFILE); 'repository folder' = @((Get-RepoRoot) + '\', ((Get-RepoRoot) + '\').Replace('\', '/')); 'other' = $Also }
$cim = { param($class, $property) @(Get-CimInstance $class -ErrorAction SilentlyContinue | ForEach-Object { $_.$property }) }
$words['main board'] = & $cim Win32_BaseBoard Product
$words['processor'] = & $cim Win32_Processor Name | ForEach-Object { if ($_ -match 'i\d-\d{4,5}\w*|Ryzen \d \d{4}\w*') { $Matches[0] } }
$words['graphics card'] = & $cim Win32_VideoController Name | ForEach-Object { if ($_ -match '(RTX|GTX|RX|Arc) ?\w?\d{3,4}( ?(Ti|SUPER|XT))*') { $Matches[0] } }
$words['disk'] = & $cim Win32_DiskDrive Model
if (-not ('PrivateText' -as [type])) {
    Add-Type -TypeDefinition @"
using System; using System.Text;
public static class PrivateText {
    // Compares without regard to the case of ASCII letters.
    public static bool Contains(byte[] data, string word, bool wide) {
        byte[] p = (wide ? Encoding.Unicode : Encoding.UTF8).GetBytes(word.ToLowerInvariant());
        for (int i = 0; i + p.Length <= data.Length; i++) {
            int k = 0;
            while (k < p.Length) { byte b = data[i + k]; if (b >= 65 && b <= 90) b += 32; if (b != p[k]) break; k++; }
            if (k == p.Length && (wide || word.Length > 6 || Free(data, i - 1) && Free(data, i + p.Length))) return true;
        }
        return false;
    }
    // Short names must stand alone, or they would be found in random data.
    static bool Free(byte[] d, int i) { return i < 0 || i >= d.Length || !(d[i] >= 48 && d[i] <= 57 || d[i] >= 65 && d[i] <= 90 || d[i] >= 97 && d[i] <= 122); }
}
"@
}
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$script:found = 0
$script:files = 0
function Test-Bytes([byte[]]$bytes, [string]$name) {
    $script:files++
    foreach ($kind in $words.Keys) {
        foreach ($word in $words[$kind]) {
            if (-not $word -or "$word".Trim().Length -lt 4) { continue }
            if ([PrivateText]::Contains($bytes, "$word".Trim(), $false) -or [PrivateText]::Contains($bytes, "$word".Trim(), $true)) { Write-Host "  $kind in $name" -ForegroundColor Red; $script:found++ }
        }
    }
}
function Test-Archive([IO.Stream]$stream, [string]$name) {
    $zip = New-Object IO.Compression.ZipArchive $stream
    foreach ($entry in $zip.Entries) {
        if ($entry.Length -eq 0) { continue }
        $memory = New-Object IO.MemoryStream
        $open = $entry.Open(); $open.CopyTo($memory); $open.Dispose()
        if ($entry.FullName -match '\.(zip|apk|jar)$') { $memory.Position = 0; Test-Archive $memory "$name/$($entry.FullName)" }
        else { Test-Bytes $memory.ToArray() "$name/$($entry.FullName)" }
    }
}
# -Recurse with the path of a file would also find files of the same name in the folders below.
foreach ($file in $Path | ForEach-Object { if (Test-Path $_ -PathType Leaf) { Get-Item $_ } else { Get-ChildItem $_ -Recurse -File } }) {
    if ($file.Extension -in '.zip', '.apk') { $s = [IO.File]::OpenRead($file.FullName); try { Test-Archive $s $file.Name } finally { $s.Dispose() } }
    else { Test-Bytes ([IO.File]::ReadAllBytes($file.FullName)) $file.FullName }
}
if ($script:found -gt 0) { throw "$($script:found) traces of this PC were found in $($script:files) files." }
Write-Host "No traces of this PC in $($script:files) files."