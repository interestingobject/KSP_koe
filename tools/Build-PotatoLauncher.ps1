param([Parameter(Mandatory)][string]$Output)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$outputPath = [IO.Path]::GetFullPath($Output)
[IO.Directory]::CreateDirectory($outputPath) | Out-Null
$source = Join-Path $root 'src/distribution/potato-launcher'
$minhook = Join-Path $root 'src/legacy-components/third_party/minhook'

& cl.exe /nologo /O2 /EHsc /std:c++17 /MT "/I$minhook/include" "/Fo$outputPath/" "/Fe$outputPath/Player.exe" `
    "$source/Player.cpp" "$minhook/src/hook.c" "$minhook/src/buffer.c" "$minhook/src/trampoline.c" `
    "$minhook/src/hde/hde64.c" /link /SUBSYSTEM:WINDOWS user32.lib
if ($LASTEXITCODE) { throw 'Potato player compilation failed' }

$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'A local .NET SDK is required' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2'
$references = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.IO.Compression.dll',
    'System.Windows.Forms.dll', 'System.Drawing.dll') | ForEach-Object { "/r:$framework/$_" }
$sources = Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | Select-Object -ExpandProperty FullName
& dotnet $compiler /nologo /noconfig /nostdlib+ /target:winexe /optimize+ /deterministic+ /langversion:7.3 `
    "/out:$outputPath/KoePotatoLaunch.exe" @references @sources "$root/src/potato/StockDormantAtlasArchive.cs"
if ($LASTEXITCODE) { throw 'Potato launcher compilation failed' }
