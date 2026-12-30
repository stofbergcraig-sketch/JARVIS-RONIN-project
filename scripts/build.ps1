#requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf) -or !(Test-Path -LiteralPath (Join-Path $env:WINDIR 'System32\winsqlite3.dll') -PathType Leaf)) {
    throw 'RONIN needs Windows 11 x64 with its .NET Framework compiler and WinSQLite3 component.'
}

& python -I -B "$root/scripts/restore-offline.py"
if ($LASTEXITCODE -ne 0) { throw 'Offline data preparation failed.' }

$out = Join-Path $root 'out'
if (Test-Path -LiteralPath $out) { throw 'Build in a fresh folder. Move the previous out folder aside first.' }
[void][IO.Directory]::CreateDirectory($out)
$desktop = Join-Path $root 'apps\desktop'
$package = Join-Path $root 'local\webview2.nupkg'
$expected = '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
if (!(Test-Path -LiteralPath $package)) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($package))
    Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.4370.26/microsoft.web.webview2.1.0.4370.26.nupkg' -OutFile $package
}
if ((Get-FileHash -LiteralPath $package).Hash -ne $expected) { throw 'WebView2 SDK checksum mismatch.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($entry in 'lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.WinForms.dll','runtimes/win-x64/native/WebView2Loader.dll','LICENSE.txt') {
        $name = if ($entry -eq 'LICENSE.txt') { 'WebView2-LICENSE.txt' } else { [IO.Path]::GetFileName($entry) }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($entry), (Join-Path $out $name), $true)
    }
} finally { $archive.Dispose() }
# The .NET Framework compiler otherwise reaches the Windows argument
# length limit on a long checkout path. Keep only quoted inputs in a
# build-local response file. Never let that private path list into a package.
function Invoke-RoninCompiler([string[]]$Options,[string[]]$Inputs) {
    $rsp = Join-Path $out ([guid]::NewGuid().ToString('N') + '.rsp')
    $writer = [IO.StreamWriter]::new([IO.File]::Open($rsp,[IO.FileMode]::CreateNew),[Text.UTF8Encoding]::new($true))
    try {
        try {
            foreach ($entry in $Inputs) {
                if (!$entry -or $entry -match '[\r\n"]') { throw 'Invalid source path.' }
                $writer.WriteLine('"' + $entry + '"')
            }
        } finally { $writer.Dispose() }
        & $compiler @flags @Options "@$rsp"
        if ($LASTEXITCODE -ne 0) { throw "RONIN compilation failed ($LASTEXITCODE)." }
    } finally { Remove-Item -LiteralPath $rsp -ErrorAction SilentlyContinue }
}
$sourceRelative = @('apps\desktop', 'core', 'platform\windows', 'policy', 'skills', 'storage')
$source = foreach ($folder in $sourceRelative) {
    Get-ChildItem -LiteralPath (Join-Path $root $folder) -Filter '*.cs' -File |
        Sort-Object Name | Select-Object -ExpandProperty FullName
}
$flags = @("@$(Join-Path $PSScriptRoot 'compiler.rsp')",
    "/reference:$(Join-Path $framework 'System.Windows.Forms.dll')",
    "/reference:$(Join-Path $framework 'System.Drawing.dll')",
    "/reference:$(Join-Path $framework 'System.Numerics.dll')",
    "/reference:$(Join-Path $framework 'System.Web.Extensions.dll')")
$audioPackage = Join-Path $root 'local\speech-downloads\NAudio.nupkg'
if (!(Test-Path -LiteralPath $audioPackage)) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($audioPackage))
    Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/naudio/1.10.0/naudio.1.10.0.nupkg' -OutFile $audioPackage
}
if ((Get-FileHash -LiteralPath $audioPackage).Hash -ne 'E4A80EED41DAD794695F9C114432DE4667D20BDFA80825AA94D159708CF29217') { throw 'NAudio checksum mismatch.' }
$archive = [IO.Compression.ZipFile]::OpenRead($audioPackage)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('lib/net35/NAudio.dll'), (Join-Path $out 'NAudio.dll'), $true)
} finally { $archive.Dispose() }
$flags += "/reference:$(Join-Path $out 'NAudio.dll')"
& (Join-Path $PSScriptRoot 'install-cut-in.ps1') -OutputDirectory $out -Restore
$flags += "/reference:$(Join-Path $out 'sherpa-onnx.dll')"
& (Join-Path $PSScriptRoot 'install-chart.ps1') -OutputDirectory $out
$flags += "/reference:$(Join-Path $out 'ScottPlot.dll')"
$gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
foreach ($name in 'System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','System.Speech','System.IO.Compression','UIAutomationClient','UIAutomationTypes','WindowsBase') {
    $dll = Get-ChildItem -LiteralPath (Join-Path $gac $name) -File -Recurse -Filter "$name.dll" |
        Select-Object -First 1 -ExpandProperty FullName
    if (!$dll) { throw "Missing inbox Windows speech assembly: $name" }
    $flags += "/reference:$dll"
}
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$flags += "/reference:$(Join-Path $out 'Microsoft.Web.WebView2.Core.dll')", "/reference:$(Join-Path $out 'Microsoft.Web.WebView2.WinForms.dll')", "/reference:$(Join-Path $framework 'System.Net.Http.dll')"
$flags += "/resource:$(Join-Path $root 'platform/windows/ronin_cad.py'),Ronin.Cad.py"
$flags += "/resource:$(Join-Path $root 'platform/windows/ronin_film.py'),Ronin.Film.py"
$flags += "/resource:$(Join-Path $root 'platform/windows/ronin-caption.cjs'),Ronin.Translate.cjs"
$companion = Join-Path $out 'ronin-link.cjs'
$wing = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $desktop 'ronin-wing.png')))
$worker = [IO.File]::ReadAllText((Join-Path $root 'platform/windows/ronin-link.cjs'))
[IO.File]::WriteAllText($companion,$worker.Replace('__EMBLEM_PNG__',$wing),[Text.UTF8Encoding]::new($false))
$flags += "/resource:$companion,Ronin.Link.cjs"
$flags += "/resource:$(Join-Path $root 'platform/windows/hermes_session.py'),Hermes.Session.py"
$flags += "/resource:$(Join-Path $root 'platform/windows/hermes_public.py'),Ronin.Public.py"
$flags += "/resource:$(Join-Path $root 'apps/desktop/reading-tour.js'),Ronin.ReadingTour.js"
# No module or runtime fetch in a release. Rebuild when sources or the lock change.
$scene = Join-Path $root 'apps/scene'
$script = Join-Path $scene 'build/scene.js'
$inputs = Get-ChildItem -LiteralPath $scene -File | Where-Object { $_.Extension -in '.mjs','.js','.json' }
if (!(Test-Path -LiteralPath $script) -or ($inputs | Where-Object LastWriteTimeUtc -gt (Get-Item -LiteralPath $script).LastWriteTimeUtc)) {
    if (!(Test-Path -LiteralPath "$scene/node_modules/three/LICENSE")) {throw "Restore the pinned renderer first with npm ci --ignore-scripts in apps/scene."}
    & node "$scene/build.mjs"
    if ($LASTEXITCODE -ne 0) {throw 'Local scene bundling failed.'}
}
$flags += "/resource:$script,Ronin.Stage.js","/resource:$scene/index.html,Ronin.Stage.html","/resource:$scene/scene.css,Ronin.Stage.css"
$flags += "/resource:$scene/atlas/places.zip,Ronin.Atlas","/resource:$scene/atlas/relief-4096.jpg,Ronin.Earth","/resource:$scene/atlas/relief-1536.jpg,Ronin.SmallEarth"
$flags += "/resource:$scene/node_modules/three/LICENSE,Ronin.Three.License","/resource:$scene/node_modules/d3-hierarchy/LICENSE,Ronin.Hierarchy.License"
$flags += "/resource:$(Join-Path $desktop 'settings.png'),Hermes.Settings.png"
$flags += "/resource:$(Join-Path $desktop 'ronin-wing.png'),Ronin.Wings.png"
$flags += "/resource:$(Join-Path $desktop 'ronin.ico'),Ronin.Launcher.ico"
$flags += "/resource:$(Join-Path $desktop 'hermes-pointer.cur'),Hermes.Pointer.cur"
$flags += "/resource:$(Join-Path $root 'core/everyday-answers.tsv'),Hermes.Everyday"
$flags += "/resource:$(Join-Path $root 'core/wordnet.pack'),Ronin.Words", "/resource:$(Join-Path $root 'core/WORDNET-LICENSE.txt'),Ronin.WordNetLicense"
$flags += "/resource:$(Join-Path $root 'core/lexical-quiz.tsv'),Ronin.LexicalQuiz", "/resource:$(Join-Path $root 'core/colloquial.tsv'),Ronin.Colloquial"
$flags += "/resource:$(Join-Path $root 'core/reference.tsv'),Ronin.Reference", "/resource:$(Join-Path $root 'docs/OFFLINE-SOURCES.md'),Ronin.ReferenceCredits"
$flags += "/resource:$(Join-Path $root 'core/surfaces.pack'),Ronin.Surfaces"
$trivia=Join-Path $root 'core/trivia.tsv'
if ((Test-Path -LiteralPath $trivia)) {$flags += "/resource:$trivia,Ronin.Trivia"}
$flags += "/resource:$(Join-Path $root 'core/personal-checks.tsv'),Ronin.PersonalChecks"
$flags += "/resource:$(Join-Path $root 'core/personal-trials.tsv'),Ronin.PersonalTrials"
$acoustic = Join-Path $root 'platform/windows/stop-acoustics.txt'
if ((Get-FileHash -LiteralPath $acoustic -Algorithm SHA256).Hash -ne 'C38615FC4D03F4440E372A95190EFEECCA2B0903716E7046C5CC91194E3E84C3') { throw 'Stop acoustic coefficient checksum mismatch.' }
$flags += "/resource:$acoustic,Ronin.Stop"
foreach ($name in 'Windows.Foundation','Windows.Media','Windows.Storage','Windows.Globalization','Windows.Data','Windows.Graphics') {
    $winmd = Join-Path $metadata "$name.winmd"
    if (!(Test-Path -LiteralPath $winmd -PathType Leaf)) { throw "Missing inbox Windows metadata: $name" }
    $flags += "/reference:$winmd"
}

$speechDir = [IO.Directory]::CreateDirectory((Join-Path $out 'speech')).FullName
Copy-Item -LiteralPath (Join-Path $root 'platform/windows/hermes_rvc.py') -Destination $speechDir -Force
$exe = Join-Path $out 'RONIN.exe'
Invoke-RoninCompiler -Inputs $source -Options @('/target:winexe',"/win32manifest:$(Join-Path $desktop 'app.manifest')","/win32icon:$(Join-Path $desktop 'ronin.ico')","/out:$exe")
if ($LASTEXITCODE -ne 0) { throw "RONIN build failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $desktop 'HERMES.exe.config') -Destination (Join-Path $out 'RONIN.exe.config') -Force
Write-Output "Built $exe"
