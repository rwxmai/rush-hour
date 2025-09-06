param([string]$Managed = $env:CITIES_MANAGED)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/tests/Run.ps1"
if (!$Managed) { throw 'Pass -Managed with the path to the Cities Skylines 1 Managed folder.' }
$Managed = (Resolve-Path -LiteralPath $Managed).Path
foreach ($name in 'Assembly-CSharp','ColossalManaged','ICities','UnityEngine') {
    if (!(Test-Path -LiteralPath "$Managed/$name.dll" -PathType Leaf)) { throw "Missing $name.dll in $Managed" }
}

# use a fresh directory so stale dlls can't end up in the zip
$out = Join-Path $PSScriptRoot "dist/$([guid]::NewGuid())/RushHour"
dotnet build "$PSScriptRoot/RushHour.csproj" -c Release "-p:CitiesSkylinesBinaries=$Managed" -o $out
if ($LASTEXITCODE) { throw "Build failed with exit code $LASTEXITCODE" }
foreach ($item in 'RushHour.dll','Localization/en.xml','Events','LICENSE.RealTime','LICENSE.TMPE') {
    if (!(Test-Path -LiteralPath "$out/$item")) { throw "Build output lacks $item" }
}
$blocked = Get-ChildItem $out -Recurse -Filter '*.dll' | Where-Object {
    $_.BaseName -match '^(Assembly-CSharp|ColossalManaged|ICities|UnityEngine)'
}
if ($blocked) { throw 'Game assemblies found in build output. Packaging stopped.' }
$zip = Join-Path $PSScriptRoot 'dist/RushHour.zip'
Compress-Archive -LiteralPath $out -DestinationPath $zip -Force
Write-Output "Built $zip"
