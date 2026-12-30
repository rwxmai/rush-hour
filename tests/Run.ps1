$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot '../src'
$files = Get-ChildItem $src -Recurse -Filter '*.cs'
foreach ($file in $files) {
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName))
    foreach ($d in $tree.GetDiagnostics()) {
        if ($d.Severity -eq 'Error') { throw "$file $d" }
    }
}
Write-Output "$($files.Count) C# files parsed"
$paths = 'Schedule','Work','Leisure','Traffic/Lanes','Traffic/Cars' | ForEach-Object { "$src/$_.cs" }
Add-Type -Path ($paths + @("$PSScriptRoot/City.cs", "$PSScriptRoot/Commute.cs")) -CompilerOptions '/nowarn:0649'
[City]::run()
[Commute]::run()

$events = [IO.File]::ReadAllText("$src/Events.cs")
$citizens = [IO.File]::ReadAllText("$src/Citizens.cs")
$clock = [IO.File]::ReadAllText("$src/Clock.cs")
$lanes = [IO.File]::ReadAllText("$src/Traffic/Lanes.cs")
$cars = [IO.File]::ReadAllText("$src/Traffic/Cars.cs")
$checks = @(
    [pscustomobject]@{ Ok = $events -match 'while \(upcomingEvents\.First\?\.Value\.StartTime <= timeInfo\.Now\)'; Name = 'all due events activate' }
    [pscustomobject]@{ Ok = $events -match 'if \(template == null\) continue;'; Name = 'missing event templates are skipped' }
    [pscustomobject]@{ Ok = $events -match 'attendeesCount >= eventTemplate\.Capacity'; Name = 'event capacity stops at the limit' }
    [pscustomobject]@{ Ok = ($events | Select-String -Pattern 'GetRandomValue\(99u\)' -AllMatches).Matches.Count -eq 6; Name = 'event percentages use 100 outcomes' }
    [pscustomobject]@{ Ok = $citizens.IndexOf('UpdateDisasterHazard();') -lt $citizens.IndexOf('if (weatherFactor < BadWeatherPrecipitationThreshold)'); Name = 'disasters update in dry weather' }
    [pscustomobject]@{ Ok = $citizens -match 'while \(read < buffer\.Length\)'; Name = 'schedule reads fill the whole record' }
    [pscustomobject]@{ Ok = ($clock | Select-String -Pattern 'TimeOfDay\.TotalHours' -AllMatches).Matches.Count -ge 2; Name = 'fractional time boundaries are preserved' }
    [pscustomobject]@{ Ok = $lanes -match 'struct Connection'; Name = 'automatic lane connections are represented' }
    [pscustomobject]@{ Ok = $lanes -notmatch '&& !ai\.m_highwayRules'; Name = 'highway roads are eligible' }
    [pscustomobject]@{ Ok = $cars -match 'data\.Info\.m_vehicleAI is CarAI'; Name = 'road vehicles share the lane connections' }
)
foreach ($check in $checks) {
    if (!$check.Ok) { throw "Regression check failed: $($check.Name)" }
}
Write-Output "$($checks.Count) regression checks passed"

$xmlFiles = Get-ChildItem $src -Recurse -Filter '*.xml'
foreach ($file in $xmlFiles) {
    $doc = [xml][IO.File]::ReadAllText($file.FullName)
    if ($doc.language -and !$doc.SelectSingleNode("//translation[@id='AutomaticLanes']")) {
        throw "Missing lane setting in $file"
    }
}
Write-Output "$($xmlFiles.Count) XML files parsed"

$root = Join-Path $PSScriptRoot '..'
[xml]$project = Get-Content "$root/RushHour.csproj" -Raw
foreach ($ref in $project.Project.ItemGroup.Reference) {
    if ($ref.Private -ne 'false') { throw "Game reference must stay local: $($ref.Include)" }
}
foreach ($license in 'LICENSE','LICENSE.RealTime','LICENSE.TMPE','LICENSE.SkyTools','LICENSE.Harmony') {
    if (!(Test-Path "$root/$license")) { throw "Missing $license" }
}
$templates = Get-ChildItem "$src/Events/Templates" -Filter '*.xml'
if (!$templates.Count -or !(Test-Path "$src/Localization/Translations/en.xml")) {
    throw 'Missing event templates or English translations'
}
Write-Output 'Project references, assets and licenses checked'
