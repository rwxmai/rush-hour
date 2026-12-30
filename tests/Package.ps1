$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
$tmp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "rush hour $([guid]::NewGuid())")
try {
    Copy-Item "$root/build.ps1" $tmp
    New-Item "$tmp/tests" -ItemType Directory | Out-Null
    Set-Content "$tmp/tests/Run.ps1" '# simulation tests run separately'
    foreach ($file in 'Assembly-CSharp','ColossalManaged','ICities','UnityEngine') {
        Set-Content "$tmp/$file.dll" 'game'
    }

    # no compiler, game files or github credentials needed for this test
    function dotnet {
        if ('-p:Version=1.2.3' -notin $args) { throw 'Missing release version' }
        $out = $args[[array]::IndexOf($args, '-o') + 1]
        New-Item $out -ItemType Directory | Out-Null
        foreach ($file in 'RushHour.dll','SkyTools.Common.dll','SkyTools.Patching.dll','0Harmony.dll','Assembly-CSharp.dll','other.dll') {
            Set-Content "$out/$file" 'fixture'
        }
        Copy-Item "$root/LICENSE" $out
        Copy-Item "$root/LICENSE.*" $out
        Copy-Item "$root/src/Localization/Translations" "$out/Localization" -Recurse
        Copy-Item "$root/src/Events/Templates" "$out/Events" -Recurse
        $global:LASTEXITCODE = 0
    }
    & "$tmp/build.ps1" -Managed $tmp.FullName -Version 1.2.3
    $archive = [IO.Compression.ZipFile]::OpenRead("$tmp/dist/RushHour.zip")
    try {
        $names = $archive.Entries.FullName -replace '\\','/'
        foreach ($name in 'RushHour.dll','SkyTools.Common.dll','SkyTools.Patching.dll','0Harmony.dll','Events/Opera.xml','Localization/en.xml',
            'LICENSE','LICENSE.RealTime','LICENSE.TMPE','LICENSE.SkyTools','LICENSE.Harmony') {
            if ("RushHour/$name" -notin $names) { throw "Missing $name" }
        }
        if (($names -match '\.dll$').Count -ne 4) { throw 'Unexpected DLL in archive' }
        Write-Output 'Package layout and DLL exclusions passed'
    } finally { $archive.Dispose() }
} finally {
    Remove-Item -LiteralPath $tmp.FullName -Recurse -Force
}
