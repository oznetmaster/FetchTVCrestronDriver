# Copyright (c) 2026 Neil Colvin. MIT with Commons Clause; see LICENSE.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory, [Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
$id = 'CrestronHomeDriver.Fetch.MightyMini'
$payloadName = 'FetchTVCrestronDriver.pkg'
$manifestFile = 'crestron-driver-package.json'
$wrapper = Join-Path $Directory "$id.$Version.nupkg"
$packageHash = (Get-FileHash -LiteralPath (Join-Path $Directory $payloadName)).Hash.ToLowerInvariant()
$archive = [IO.Compression.ZipFile]::OpenRead($wrapper)
try {
    foreach ($file in $manifestFile,'README.md','HELP.md','LICENSE','THIRD-PARTY-NOTICES.txt',$payloadName,"$id.nuspec") {
        if (@($archive.Entries | Where-Object FullName -CEQ $file).Count -ne 1) { throw "Missing unique root entry $file." }
    }
    if (@($archive.Entries | Where-Object FullName -match '^lib/|\.pkg$').Count -ne 1) { throw 'Unexpected runtime payloads.' }
    $reader = [IO.StreamReader]::new($archive.GetEntry($manifestFile).Open())
    try {
        $embedded = $reader.ReadToEnd()
        $delivery = $embedded | ConvertFrom-Json
    } finally { $reader.Dispose() }
    if (Test-Path -LiteralPath (Join-Path $Directory $manifestFile)) {
        if ($embedded -cne (Get-Content -LiteralPath (Join-Path $Directory $manifestFile) -Raw)) {
            throw 'Release and wrapper metadata differ.'
        }
    }
    $reader = [IO.StreamReader]::new($archive.GetEntry("$id.nuspec").Open())
    try { [xml]$nuspec = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $tags = [string]$nuspec.package.metadata.tags -split '[\s;,]+'
    foreach ($tag in 'crestron','crestron-home','driver','pkg') {
        if ($tag -notin $tags) { throw "Missing Driver Feed Installer tag '$tag'." }
    }
    $payload = $archive.GetEntry($payloadName).Open()
    try { $hash = (Get-FileHash -InputStream $payload).Hash.ToLowerInvariant() } finally { $payload.Dispose() }
    if ($delivery.packageId -cne $id -or $delivery.packageVersion -cne $Version -or $delivery.releaseChannel -cne 'beta' -or
        $delivery.payloadFile -cne $payloadName -or $delivery.payloadSha256 -cne $hash -or
        $packageHash -cne $hash -or $nuspec.package.metadata.id -cne $id -or $nuspec.package.metadata.version -cne $Version -or
        $nuspec.SelectNodes("//*[local-name()='dependency']").Count -ne 0) {
        throw 'The beta wrapper does not match its manifest and standalone payload.'
    }
    $embeddedPackage = [IO.Compression.ZipFile]::OpenRead((Join-Path $Directory $payloadName))
    try {
        $entries = @($embeddedPackage.Entries | Where-Object FullName -CEQ 'THIRD-PARTY-NOTICES.txt')
        if ($entries.Count -ne 1) { throw 'The standalone driver package must contain exactly one root dependency notice.' }
        $inside = $entries[0].Open()
        $outside = $archive.GetEntry('THIRD-PARTY-NOTICES.txt').Open()
        try {
            $noticeHash = (Get-FileHash -InputStream $inside).Hash.ToLowerInvariant()
            if ($noticeHash -cne $delivery.noticesSha256 -or (Get-FileHash -InputStream $outside).Hash.ToLowerInvariant() -cne $noticeHash) {
                throw 'Driver and wrapper dependency notices differ.'
            }
        } finally { $inside.Dispose(); $outside.Dispose() }
    } finally { $embeddedPackage.Dispose() }
} finally { $archive.Dispose() }
Write-Host "Verified $id $Version and frozen SHA-256 $packageHash"

