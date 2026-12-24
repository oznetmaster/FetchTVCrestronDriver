# Copyright (c) 2026 Neil Colvin. MIT with Commons Clause. See LICENSE.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$priorConfiguration = $env:Configuration
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $env:Configuration = 'Release'
    foreach ($name in 'FetchTVCrestronDriver', 'FetchTVCrestronDriver.Tests') {
        $project = "$name/$name.csproj"
        $files = @(Get-ChildItem $name -File -Filter '*.cs' | Where-Object Name -ne 'IsExternalInit.cs' | ForEach-Object { "$name/$($_.Name)" })
        if (!$files.Count) { throw "No source files found for $name" }
        dotnet format whitespace $project --verify-no-changes --no-restore --include $files
        if ($LASTEXITCODE) { throw "$name whitespace verification failed" }
        dotnet format style $project --verify-no-changes --no-restore --severity info --include $files
        if ($LASTEXITCODE) { throw "$name style verification failed" }
        Write-Output "$name passed whitespace and style checks."
    }
}
finally {
    $env:Configuration = $priorConfiguration
    Pop-Location
}
