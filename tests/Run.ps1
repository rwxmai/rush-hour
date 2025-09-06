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
foreach ($license in 'LICENSE.RealTime','LICENSE.TMPE') {
    if (!(Test-Path "$root/$license")) { throw "Missing $license" }
}
$templates = Get-ChildItem "$src/Events/Templates" -Filter '*.xml'
if (!$templates.Count -or !(Test-Path "$src/Localization/Translations/en.xml")) {
    throw 'Missing event templates or English translations'
}
Write-Output 'Project references, assets and licenses checked'
