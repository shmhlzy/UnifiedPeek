param([switch]$Tests)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$release = Join-Path $PSScriptRoot 'release'
$folder = Join-Path $release '0.6.0'
$archiveTools = Join-Path $PSScriptRoot 'tools\7-Zip'
$digests = @{}
foreach ($line in (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'assets\7zip-26.06.sha256'))) {
    if ($line -match '^([A-Fa-f0-9]{64})  (.+)$') { $digests[$Matches[2]] = $Matches[1] }
}
$digests['LGPL-2.1.txt'] = '1E7E6BAE5A5BDE32F1AE5A7C37A082D1AB03CF89354F7F936AC40BE9E39A6531'
$zipFiles = @('7z.exe','7z.dll','License.txt','LGPL-2.1.txt','7z2606-src.7z')
foreach ($file in $zipFiles) {
    if ((Get-FileHash -LiteralPath (Join-Path $archiveTools $file)).Hash -ne $digests[$file]) {
        throw "Bad or missing 7-Zip dependency: $file"
    }
}

& (Join-Path $PSScriptRoot 'build.ps1') -Tests:$Tests
$exe = Join-Path $folder 'UnifiedPeek.exe'
$version = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
$artifacts = Join-Path $release "packages\$version"
$null = New-Item -ItemType Directory -Force -Path $artifacts
$destination = Join-Path $artifacts 'UnifiedPeek_Windows_Portable.zip'
$runtime = @('UnifiedPeek.exe','ACadSharp.dll','System.Buffers.dll','System.Memory.dll',
    'System.Numerics.Vectors.dll','System.Runtime.CompilerServices.Unsafe.dll','CAD-DEPENDENCIES.txt')
$documentation = @('README.md','THIRD-PARTY-NOTICES.txt','LICENSE')
foreach ($file in $documentation) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $folder -Force }
$tools = Join-Path $folder 'tools\7-Zip'
$null = New-Item -ItemType Directory -Force -Path $tools
foreach ($file in $zipFiles) { Copy-Item -LiteralPath (Join-Path $archiveTools $file) -Destination $tools -Force }

# Only package listed runtime files. Never include user settings, source files or checks.
$entries = $runtime + $documentation + @($zipFiles | ForEach-Object { "tools/7-Zip/$_" })
$pending = Join-Path $PSScriptRoot ('obj\' + [Guid]::NewGuid().ToString('N') + '.zip')
$archive = [IO.Compression.ZipFile]::Open($pending, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $entries) {
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $folder $entry), $entry)
    }
} finally { $archive.Dispose() }
$verify = [IO.Compression.ZipFile]::OpenRead($pending)
try {
    if ($verify.Entries.Count -ne $entries.Count) { throw 'Unexpected ZIP entries.' }
    foreach ($entry in $entries) {
        $stream = $verify.GetEntry($entry).Open()
        try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash } finally { $stream.Dispose() }
        if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $folder $entry)).Hash) { throw "ZIP mismatch: $entry" }
    }
} finally { $verify.Dispose() }
Move-Item -LiteralPath $pending -Destination $destination -Force
Write-Output "Verified $($entries.Count) files: $destination"
Get-FileHash -LiteralPath $destination -Algorithm SHA256 | Format-List

if ($version -notmatch '-') {
    Copy-Item -LiteralPath $destination -Destination (Join-Path $release 'UnifiedPeek_Windows_Portable.zip') -Force
}
