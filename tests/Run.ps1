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
