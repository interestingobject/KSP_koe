param([string]$GamePath=$env:KSP_ROOT)
$ErrorActionPreference='Stop'
if(!$GamePath){throw 'Specify -GamePath or KSP_ROOT'}
$repo=Split-Path $PSScriptRoot
$output=Join-Path $repo 'artifacts\radiator-count-tests'
New-Item -ItemType Directory -Force $output | Out-Null
$game=$GamePath.Replace('/','\');$managed="$game\KSP_x64_Data\Managed"
$refs=@('/nologo','/optimize+',"/reference:$managed\Assembly-CSharp.dll","/reference:$game\GameData\000_Harmony\0Harmony.dll")
$refs+=Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' | ForEach-Object {"/reference:$($_.FullName)"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @refs "/out:$output\RadiatorCountTests.exe" "$PSScriptRoot\RadiatorCountTests.cs" "$PSScriptRoot\OptionTestSettings.cs" "$repo\stock\RadiatorCountFix\RadiatorCountFix.cs"
if($LASTEXITCODE -ne 0){throw 'Radiator count test compilation failed'}
& "$output\RadiatorCountTests.exe" $GamePath
if($LASTEXITCODE -ne 0){throw 'Radiator count tests failed'}
