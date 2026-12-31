# Copyright (c) 2026 Neil Colvin. MIT with Commons Clause; see LICENSE.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ManifestUtil,
    [Parameter(Mandatory)][string] $ILRepack,
    [Parameter(Mandatory)][string] $BuildAutomation,
    [Parameter(Mandatory)][string] $DevToolsConsole,
    [switch] $Restore,
    [string] $CompiledDirectory
)
$ErrorActionPreference='Stop'
$name='FetchTVCrestronDriver'
$project=Join-Path $PSScriptRoot $name
$definition=Join-Path $project "$name.json"
$info=(Get-Content $definition -Raw | ConvertFrom-Json).GeneralInformation
if ([Reflection.AssemblyName]::GetAssemblyName($ManifestUtil).Version -notlike '30.*') { throw 'Use SDK 30 ManifestUtil.' }
$stage=Join-Path $PSScriptRoot "artifacts/$($info.DriverVersion)"
if (Test-Path -LiteralPath $stage) { throw 'Use a new driver version or preserve the previous package before rebuilding.' }
if ($CompiledDirectory) {
    if ($Restore) { throw 'Use either the inspected compile output or a fresh restore/build.' }
    $bin = (Resolve-Path -LiteralPath $CompiledDirectory).Path
    if (!(Test-Path -LiteralPath (Join-Path $bin "$name.dll") -PathType Leaf)) { throw 'Missing inspected driver assembly.' }
} else {
    $bin=Join-Path $stage "build-$([Guid]::NewGuid().ToString('N'))"
    [string[]]$extra=if ($Restore) {@()} else {@('--no-restore')}
    Push-Location -LiteralPath $PSScriptRoot
    try {
        if ((dotnet --version) -notmatch '^10\.') { throw 'Build Fetch with the .NET 10 SDK selected by global.json.' }
        dotnet build "$project/$name.csproj" -c Release --output $bin @extra
        if($LASTEXITCODE){throw 'Driver build failed'}
    } finally { Pop-Location }
}
$driverAssembly=Join-Path $bin "$name.dll"
$payload=Join-Path $stage "patched/$name.dll"
$merged=Join-Path $stage "merged/$name.dll"
$list=Join-Path $stage 'merge-inputs.txt'
New-Item -ItemType Directory -Path (Split-Path -Parent $payload) -Force | Out-Null
$dependencies=Get-ChildItem -LiteralPath $bin -Filter '*.dll' | Where-Object {
    $_.Name -ne "$name.dll" -and $_.Name -notmatch '^(Crestron\.|CrestronCertifiedDriverResourcesLibrary\.|RAD|SimplSharp|Ir)'
} | Select-Object -ExpandProperty FullName
@($driverAssembly; $dependencies) | Set-Content $list -Encoding utf8NoBOM
$fx='C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
& "$BuildAutomation/DriverPackaging/ILRepackMerge.ps1" -TargetPath $driverAssembly -OutputPath $merged -InputListFile $list -LibDir $bin -ToolDirectory $ILRepack -FxRefDir $fx -FxRuntimeDir "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$BuildAutomation/DriverPackaging/PatchMergedAssembly.ps1" -AssemblyPath $merged -OutputPath $payload -CecilPath "$ILRepack/Mono.Cecil.dll" -InputListFile $list -ManifestPath $definition
$inventory = Join-Path $PSScriptRoot 'dependency-notices.json'
$include = Join-Path (Split-Path $payload -Parent) 'IncludeInPkg'
New-Item -ItemType Directory -Path $include | Out-Null
$receipt = Join-Path $stage 'notices-stage.json'
$report = Join-Path $stage 'packaged-notices.json'
& $DevToolsConsole submission dependency-notices stage --manifest $inventory --merge-inputs $list --driver-assembly $driverAssembly --include-directory $include --receipt $receipt
if ($LASTEXITCODE) { throw 'Merged dependency notice staging failed.' }
dotnet exec --roll-forward LatestMajor $ManifestUtil --file $payload --lib $bin --output $stage --output-format json
if($LASTEXITCODE){throw 'ManifestUtil failed'}
& $DevToolsConsole submission dependency-notices verify --manifest $inventory --merge-inputs $list --driver-assembly $driverAssembly --receipt $receipt --package "$stage/$name.pkg" --report $report
if ($LASTEXITCODE) { throw 'Packaged dependency notice verification failed.' }
$zip=[IO.Compression.ZipFile]::OpenRead("$stage/$name.pkg")
try {
    $reader=[IO.StreamReader]::new($zip.GetEntry("$name.dat").Open())
    try { $data=$reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($data.deviceType -ne 'Cable Box' -or $data.driverVersion -ne $info.DriverVersion -or $data.extensionDeviceData.isExtensionDevice -ne $false) { throw 'Invalid package metadata.' }
    if (!$zip.GetEntry("$name.dll")) {throw 'Missing driver assembly'}
} finally { $zip.Dispose() }
Get-FileHash "$stage/$name.pkg"

