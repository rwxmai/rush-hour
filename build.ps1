param(
    [string]$Managed = $env:CITIES_MANAGED,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Draft,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = $Draft
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/tests/Run.ps1"
if (!$Managed) { throw 'Pass -Managed with the path to the Cities Skylines 1 Managed folder.' }
$Managed = (Resolve-Path -LiteralPath $Managed).Path
foreach ($name in 'Assembly-CSharp','ColossalManaged','ICities','UnityEngine') {
    if (!(Test-Path -LiteralPath "$Managed/$name.dll" -PathType Leaf)) { throw "Missing $name.dll in $Managed" }
}

if ($Draft) {
    if ($Version -ne $Draft) { throw 'Version and draft must match.' }
    $dirty = git -C $PSScriptRoot status --porcelain
    if ($LASTEXITCODE -or $dirty) { throw 'Commit your changes before drafting a release.' }
    $sha = git -C $PSScriptRoot rev-parse HEAD
    if ($LASTEXITCODE) { throw 'Cannot identify the release commit.' }
    $remote = gh api repos/rwxmai/rush-hour/commits/main --jq .sha
    if ($LASTEXITCODE -or $remote -ne $sha) { throw 'Build the current GitHub main commit to draft a release.' }
}

# build in a fresh folder so old dlls can't sneak into the zip
$dir = Join-Path $PSScriptRoot "dist/$([guid]::NewGuid())"
$out = "$dir/build"
$mod = "$dir/RushHour"
$opts = @("-p:CitiesSkylinesBinaries=$Managed")
if ($Version) { $opts += "-p:Version=$Version" }
dotnet build "$PSScriptRoot/RushHour.csproj" -c Release -o $out @opts
if ($LASTEXITCODE) { throw "Build failed with exit code $LASTEXITCODE" }

# only ship our code, its dependencies and the files the game reads
New-Item $mod -ItemType Directory | Out-Null
foreach ($file in 'RushHour.dll','SkyTools.Common.dll','SkyTools.Patching.dll','0Harmony.dll',
    'LICENSE','LICENSE.RealTime','LICENSE.TMPE','LICENSE.SkyTools','LICENSE.Harmony') {
    Copy-Item -LiteralPath "$out/$file" -Destination $mod
}
foreach ($folder in 'Localization','Events') {
    New-Item "$mod/$folder" -ItemType Directory | Out-Null
    $files = Get-ChildItem "$out/$folder" -File -Filter '*.xml'
    if (!$files) { throw "Missing $folder XML" }
    $files | Copy-Item -Destination "$mod/$folder"
}
if (!(Test-Path "$mod/Localization/en.xml")) { throw 'Missing English translations' }

$zip = Join-Path $PSScriptRoot 'dist/RushHour.zip'
Compress-Archive -LiteralPath $mod -DestinationPath $zip -Force
Write-Output "Built $zip"
if ($Draft) {
    gh release create "v$Draft" $zip --repo rwxmai/rush-hour --target $sha --draft --title "Rush Hour v$Draft" --generate-notes
    if ($LASTEXITCODE) { throw 'Could not create the draft. The local ZIP is still available.' }
}
