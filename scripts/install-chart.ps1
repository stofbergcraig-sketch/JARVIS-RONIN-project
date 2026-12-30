[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$package = Join-Path $root 'local/scottplot.4.1.71.nupkg'
$expected = '1504A6A40897317A08EAA9E5913CE02B522D7303CAB93748775DE8BE8E4A6433'
if (!(Test-Path -LiteralPath $package)) {
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $package))
    Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/scottplot/4.1.71/scottplot.4.1.71.nupkg' -OutFile $package -TimeoutSec 45
}
if ((Get-FileHash -LiteralPath $package).Hash -ne $expected) { throw 'ScottPlot checksum mismatch.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $entry = $archive.GetEntry('lib/net462/ScottPlot.dll')
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $OutputDirectory 'ScottPlot.dll'),$true)
} finally { $archive.Dispose() }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ScottPlot-LICENSE.txt') -Destination $OutputDirectory -Force
