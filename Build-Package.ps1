[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ManifestUtil,
    [Parameter(Mandatory)][string] $ILRepack,
    [Parameter(Mandatory)][string] $BuildAutomation,
    [switch] $Restore
)
$ErrorActionPreference='Stop'
$name='FetchTVCrestronDriver'
$project=Join-Path $PSScriptRoot $name
$definition=Join-Path $project "$name.json"
$info=(Get-Content $definition -Raw | ConvertFrom-Json).GeneralInformation
if ([Reflection.AssemblyName]::GetAssemblyName($ManifestUtil).Version -notlike '30.*') { throw 'Use SDK 30 ManifestUtil.' }
$stage=Join-Path $PSScriptRoot "artifacts/$($info.DriverVersion)"
$bin=Join-Path $stage "build-$([Guid]::NewGuid().ToString('N'))"
[string[]]$extra=if ($Restore) {@()} else {@('--no-restore')}
dotnet build "$project/$name.csproj" -c Release --output $bin @extra
if($LASTEXITCODE){throw 'Driver build failed'}
$payload=Join-Path $stage "patched/$name.dll"
$merged=Join-Path $stage "merged/$name.dll"
$list=Join-Path $stage 'merge-inputs.txt'
New-Item -ItemType Directory -Path (Split-Path -Parent $payload) -Force | Out-Null
$dependencies=Get-ChildItem -LiteralPath $bin -Filter '*.dll' | Where-Object {
    $_.Name -ne "$name.dll" -and $_.Name -notmatch '^(Crestron\.|CrestronCertifiedDriverResourcesLibrary\.|RAD|SimplSharp|Ir)'
} | Select-Object -ExpandProperty FullName
@("$bin/$name.dll"; $dependencies) | Set-Content $list -Encoding utf8NoBOM
$fx='C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
& "$BuildAutomation/DriverPackaging/ILRepackMerge.ps1" -TargetPath "$bin/$name.dll" -OutputPath $merged -InputListFile $list -LibDir $bin -ToolDirectory $ILRepack -FxRefDir $fx -FxRuntimeDir "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$BuildAutomation/DriverPackaging/PatchMergedAssembly.ps1" -AssemblyPath $merged -OutputPath $payload -CecilPath "$ILRepack/Mono.Cecil.dll" -InputListFile $list -ManifestPath $definition
dotnet exec --roll-forward LatestMajor $ManifestUtil --file $payload --lib $bin --output $stage --output-format json
if($LASTEXITCODE){throw 'ManifestUtil failed'}
$zip=[IO.Compression.ZipFile]::OpenRead("$stage/$name.pkg")
try {
    $reader=[IO.StreamReader]::new($zip.GetEntry("$name.dat").Open())
    try { $data=$reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($data.deviceType -ne 'Cable Box' -or $data.driverVersion -ne $info.DriverVersion -or $data.extensionDeviceData.isExtensionDevice -ne $false) { throw 'Invalid package metadata.' }
    if (!$zip.GetEntry("$name.dll")) {throw 'Missing driver assembly'}
} finally { $zip.Dispose() }
Get-FileHash "$stage/$name.pkg"
$feed = Join-Path $stage 'feed'
& "$BuildAutomation/DriverPackaging/Pack-DriverNuGet.ps1" -Root $PSScriptRoot -Project "$name/$name.csproj" -PackagePath "$stage/$name.pkg" -Version '0.1.1' -PackageId 'CrestronHomeDriver.Fetch.MightyMini' -DisplayName $info.BaseModel -Vendor $info.Manufacturer -Category $info.DeviceType -IncludePayloadSha256 -OutputDirectory $feed
