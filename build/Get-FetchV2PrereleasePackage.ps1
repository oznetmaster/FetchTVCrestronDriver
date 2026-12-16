# Copyright (c) 2026 Neil Colvin. MIT with Commons Clause; see LICENSE.
[CmdletBinding()]
param([string]$Version = $env:RELEASE_VERSION, [string]$SourceCommit = $env:RELEASE_SOURCE_COMMIT)
$ErrorActionPreference = 'Stop'
if ($Version -cnotmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-beta\.[1-9][0-9]*$') {
    throw 'Specify the version of a published Fetch V2 beta.'
}
$tag = "native-v2-v$Version"
if ($SourceCommit -cnotmatch '^[0-9a-f]{40}$' -or $env:GITHUB_REF -cne "refs/heads/$env:RELEASE_DEFAULT_BRANCH") {
    throw 'Run from the default branch with the full reviewed prerelease source commit.'
}
$remote = @(git ls-remote "https://github.com/$env:GITHUB_REPOSITORY.git" "refs/tags/$tag" "refs/tags/$tag^{}")
if ($LASTEXITCODE -ne 0 -or $remote.Count -notin 1,2) { throw 'The public prerelease tag could not be resolved.' }
$tagSha = if ($remote.Count -eq 2) { ($remote | Where-Object { $_.EndsWith("refs/tags/$tag^{}") }).Split()[0] } else { $remote[0].Split()[0] }
if ($tagSha -cne $SourceCommit) { throw 'The public tag does not match the reviewed source commit.' }
$id = 'CrestronHomeDriver.Fetch.MightyMini'
$payloadName = 'FetchTVCrestronDriver.pkg'
$packageName = "$id.$Version.nupkg"
$releaseJson = gh api "repos/$env:GITHUB_REPOSITORY/releases/tags/$tag"
if ($LASTEXITCODE -ne 0) { throw 'The public Fetch V2 prerelease could not be read.' }
$release = $releaseJson | ConvertFrom-Json
if ($release.tag_name -cne $tag -or $release.target_commitish -cne $SourceCommit -or $release.draft -or !$release.prerelease) {
    throw 'The requested GitHub release is not a published prerelease.'
}
$output = Join-Path $env:RUNNER_TEMP 'fetch-v2-nuget-prerelease'
$null = New-Item -Path $output -ItemType Directory
gh release download $tag --repo $env:GITHUB_REPOSITORY --dir $output --pattern $packageName --pattern $payloadName
if ($LASTEXITCODE -ne 0) { throw 'The frozen prerequisite assets could not be downloaded.' }
foreach ($file in $packageName, $payloadName) {
    $asset = @($release.assets | Where-Object name -CEQ $file)
    $hash = (Get-FileHash -LiteralPath (Join-Path $output $file)).Hash.ToLowerInvariant()
    if ($asset.Count -ne 1 -or $asset[0].digest -cne "sha256:$hash") { throw "The published asset differs for $file." }
}
& (Join-Path $PSScriptRoot 'Assert-BetaWrapper.ps1') -Directory $output -Version $Version
$packagePath = Join-Path $output $packageName
& (Join-Path $PSScriptRoot '../tools/Assert-PublicDriverArtifacts.ps1') -Path @($output)
"path=$packagePath" | Add-Content -LiteralPath $env:GITHUB_OUTPUT -Encoding utf8NoBOM
