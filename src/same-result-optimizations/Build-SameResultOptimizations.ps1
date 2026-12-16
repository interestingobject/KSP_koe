[CmdletBinding()]
param(
    [string] $GamePath = $env:KSP_ROOT,
    [switch] $RunTests
)

$ErrorActionPreference = 'Stop'
if (-not $GamePath) {
    $GamePath = 'C:\Users\k7884\Documents\000_nonRSS_ksp\KerbalSpaceProgram\English'
}

$GamePath = $GamePath.Replace('/', '\')
$managed = Join-Path $GamePath 'KSP_x64_Data\Managed'
$assemblyCSharp = Join-Path $managed 'Assembly-CSharp.dll'
$harmony = Join-Path $GamePath 'GameData\000_Harmony\0Harmony.dll'
if (-not (Test-Path -LiteralPath $assemblyCSharp)) {
    throw "KSP Assembly-CSharp.dll not found under $GamePath"
}
if (-not (Test-Path -LiteralPath $harmony)) {
    throw "0Harmony.dll not found under $GamePath"
}

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "C# compiler not found at $compiler"
}

$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$gameDataMod = Join-Path $repoRoot 'GameData\KerbalOverEngineering'
$runtimeDir = Join-Path $gameDataMod 'PluginData\Runtimes\1.12.5'
$pluginsDir = Join-Path $runtimeDir 'Plugins'
$manifestPath = Join-Path $repoRoot 'release-manifest.json'

$verifyRoot = Join-Path $env:TEMP 'koe-sro-verify'
$outDir = Join-Path $verifyRoot 'out'
$testOutDir = Join-Path $verifyRoot 'tests'
New-Item -ItemType Directory -Force $outDir, $testOutDir, $pluginsDir | Out-Null

$references = @(
    '/nologo',
    '/optimize+',
    "/reference:$assemblyCSharp",
    "/reference:$harmony"
)
$references += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' | ForEach-Object {
    "/reference:$($_.FullName)"
}

$modules = @(
    @{ Source = 'RadiatorCountFix.cs'; Assembly = 'KOE.RadiatorCountReuse.dll'; Test = 'RadiatorCountTests.cs'; TestExe = 'RadiatorCountTests.exe' },
    @{ Source = 'PqsAltitudeFix.cs'; Assembly = 'KOE.PqsAltitudeMemo.dll'; Test = 'PqsAltitudeTests.cs'; TestExe = 'PqsAltitudeTests.exe' },
    @{ Source = 'KvvShipBoundsGuard.cs'; Assembly = 'KOE.KvvShipBoundsGuard.dll'; Test = 'KvvShipBoundsTests.cs'; TestExe = 'KvvShipBoundsTests.exe' },
    @{ Source = 'PersistentThrustQueryAllocations.cs'; Assembly = 'KOE.PersistentThrustQueryAllocations.dll'; Test = 'PersistentThrustQueryTests.cs'; TestExe = 'PersistentThrustQueryTests.exe' },
    @{ Source = 'SpaceDustParticleListReuse.cs'; Assembly = 'KOE.SpaceDustParticleListReuse.dll'; Test = 'SpaceDustParticleTests.cs'; TestExe = 'SpaceDustParticleTests.exe' },
    @{ Source = 'CryoTanksStatusTextCache.cs'; Assembly = 'KOE.CryoTanksStatusTextCache.dll'; Test = 'CryoTanksStatusTests.cs'; TestExe = 'CryoTanksStatusTests.exe' }
)

foreach ($module in $modules) {
    $sourcePath = Join-Path $PSScriptRoot $module.Source
    $dllPath = Join-Path $outDir $module.Assembly
    $targetPath = Join-Path $pluginsDir ($module.Assembly + '.koefile')
    # Compile to a .dll filename first so the CLR assembly identity excludes .koefile.
    & $compiler @references /target:library "/out:$dllPath" $sourcePath
    if ($LASTEXITCODE -ne 0) {
        throw "Compilation failed for $($module.Source) ($LASTEXITCODE)"
    }
    Copy-Item -LiteralPath $dllPath -Destination $targetPath -Force
    Write-Output "Built $($module.Assembly).koefile"
}

$filesTsvPath = Join-Path $runtimeDir 'files.tsv'
$tsvRows = foreach ($file in (Get-ChildItem -LiteralPath $runtimeDir -File -Recurse | Where-Object { $_.Extension -eq '.koefile' } | Sort-Object FullName)) {
    $relative = $file.FullName.Substring($runtimeDir.Length + 1).Replace('\', '/')
    $relative = $relative.Substring(0, $relative.Length - '.koefile'.Length)
    $digest = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$digest`t$relative"
}
[System.IO.File]::WriteAllLines($filesTsvPath, [string[]] $tsvRows, [System.Text.UTF8Encoding]::new($false))
Write-Output "Updated files.tsv ($($tsvRows.Count) entries)"

$allFiles = Get-ChildItem -LiteralPath $gameDataMod -File -Recurse | ForEach-Object {
    $relative = $_.FullName.Substring($repoRoot.Length + 1).Replace('\', '/')
    $digest = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    [PSCustomObject]@{ Key = $relative; Digest = $digest }
}
$sortedFiles = [System.Linq.Enumerable]::OrderBy(
    [object[]]$allFiles,
    [Func[object, string]]{ param($item) $item.Key },
    [System.StringComparer]::OrdinalIgnoreCase
)
$sortedArray = [System.Linq.Enumerable]::ToArray($sortedFiles)
$fileEntries = for ($i = 0; $i -lt $sortedArray.Count; $i++) {
    $comma = if ($i -lt $sortedArray.Count - 1) { ',' } else { '' }
    "    `"$($sortedArray[$i].Key)`": `"$($sortedArray[$i].Digest)`"$comma"
}
$filesBlock = "  `"files`": {`r`n" + ($fileEntries -join "`r`n") + "`r`n  }"

$manifestText = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8)
$pattern = '(?s)  "files": \{.*?\r?\n  \}'
if ($manifestText -notmatch $pattern) {
    throw 'Could not locate files block in release-manifest.json'
}
$updatedManifest = [regex]::Replace($manifestText, $pattern, $filesBlock, 1)
[System.IO.File]::WriteAllText($manifestPath, $updatedManifest, [System.Text.UTF8Encoding]::new($false))
Write-Output "Updated release-manifest.json ($($sortedArray.Count) files)"

if ($RunTests) {
    foreach ($module in $modules) {
        $sourcePath = Join-Path $PSScriptRoot $module.Source
        $testPath = Join-Path $PSScriptRoot (Join-Path 'tests' $module.Test)
        $exePath = Join-Path $testOutDir $module.TestExe
        & $compiler @references "/out:$exePath" $testPath $sourcePath
        if ($LASTEXITCODE -ne 0) {
            throw "Test compilation failed for $($module.Test) ($LASTEXITCODE)"
        }
        & $exePath $GamePath
        if ($LASTEXITCODE -ne 0) {
            throw "Test execution failed for $($module.TestExe) ($LASTEXITCODE)"
        }
    }
}
