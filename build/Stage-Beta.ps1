# Copyright (c) 2026 Neil Colvin. MIT with Commons Clause; see LICENSE.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$FrozenPackagePath,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/release')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$config = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release.json') -Raw | ConvertFrom-Json
[xml]$versionFile = Get-Content -LiteralPath (Join-Path $root $config.versionFile) -Raw
$version = $versionFile.SelectSingleNode($config.versionXPath).InnerText
$deliveryFile = Join-Path $root 'crestron-driver-package.json'
$delivery = Get-Content -LiteralPath $deliveryFile -Raw | ConvertFrom-Json
$spec = $config.packages[0]
$payload = Get-Item -LiteralPath $FrozenPackagePath
if ($version -cnotmatch '^\d+\.\d+\.\d+-beta\.[1-9]\d*$' -or $delivery.packageVersion -cne $version -or
    $delivery.packageId -cne $spec.id -or $delivery.releaseChannel -cne 'beta' -or
    $payload.Name -cne $delivery.payloadFile -or (Get-FileHash -LiteralPath $payload.FullName).Hash -ine $delivery.payloadSha256) {
    throw 'The reviewed package and beta delivery manifest must match.'
}
& (Join-Path $root 'tools/Assert-PublicDistributionVersion.ps1') -RegisterPath (Join-Path $root 'driver-distributions.json') -DriverVersion $delivery.driverVersion
$archive = [IO.Compression.ZipFile]::OpenRead($payload.FullName)
try {
    $entry = $archive.GetEntry("$($spec.assembly).dat")
    if (!$entry -or !$archive.GetEntry("$($spec.assembly).dll")) { throw 'Missing driver payload entries.' }
    $notices = @($archive.Entries | Where-Object FullName -CEQ 'THIRD-PARTY-NOTICES.txt')
    if ($notices.Count -ne 1) { throw 'The frozen package is missing its reviewed dependency notices.' }
    $stream = $notices[0].Open()
    try { $noticeHash = (Get-FileHash -InputStream $stream).Hash.ToLowerInvariant() } finally { $stream.Dispose() }
    if ($noticeHash -cne $delivery.noticesSha256 -or (Get-FileHash (Join-Path $root 'THIRD-PARTY-NOTICES.txt')).Hash.ToLowerInvariant() -cne $noticeHash) {
        throw 'The reviewed notices differ between the root package and release documents.'
    }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { $driver = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($driver.driverVersion -cne $delivery.driverVersion -or $driver.driverId -ine $delivery.driverId -or
        $driver.baseModel -cne $delivery.driverModel -or $driver.deviceType -cne $delivery.driverCategory -or
        $driver.sdkVersion -cne '30.0000.0000') { throw 'The frozen Crestron package identity differs from the manifest.' }
} finally { $archive.Dispose() }

$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use an unused output directory to preserve frozen artifacts.' }
New-Item -ItemType Directory -Path $output | Out-Null
Copy-Item -LiteralPath $payload.FullName,$deliveryFile -Destination $output
foreach ($doc in $config.documents) { Copy-Item -LiteralPath (Join-Path $root $doc) -Destination $output }
$project = Join-Path $root $spec.project
dotnet pack $project -c Release --no-build --output $output "-p:PackageVersion=$version" "-p:PackageDriverPkgPath=$($payload.FullName)" "-p:PackageDriverManifestPath=$deliveryFile"
if ($LASTEXITCODE) { throw 'Could not stage the beta wrapper.' }
$requirement = 'An active internet connection is required for playback control, navigation and feedback through the Fetch Mobi cloud service.'
$notes = Get-Content -LiteralPath (Join-Path $output 'RELEASE-NOTES.md') -Raw
$wrapper = [IO.Compression.ZipFile]::OpenRead((Join-Path $output "$($spec.id).$version.nupkg"))
try {
    $reader = [IO.StreamReader]::new($wrapper.GetEntry("$($spec.id).nuspec").Open())
    try { [xml]$specification = $reader.ReadToEnd() } finally { $reader.Dispose() }
    if (!$notes.Contains($requirement) -or !([string]$specification.package.metadata.description).Contains($requirement)) {
        throw 'Keep the Fetch Mobi internet requirement in the release notes and NuGet description.'
    }
} finally { $wrapper.Dispose() }
& (Join-Path $PSScriptRoot 'Assert-BetaWrapper.ps1') -Directory $output -Version $version
& (Join-Path $root 'tools/Assert-PublicDriverArtifacts.ps1') -Path @($output)
Get-ChildItem -LiteralPath $output -File | Sort-Object Name | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant())  $($_.Name)"
} | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding utf8NoBOM
