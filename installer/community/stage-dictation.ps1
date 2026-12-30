#requires -Version 7.2
# Stage recognition only. Never discover files by recursively copying a speech folder.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Destination,
    [ValidateNotNullOrEmpty()][string]$CacheDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# These are the public whisper.cpp 1.8.2 Windows x64 release files and licences.
# Verify individual files even when a pre-populated build cache is used.
$archiveUrl = 'https://github.com/ggml-org/whisper.cpp/releases/download/v1.8.2/whisper-bin-x64.zip'
$archiveSha = 'B1514EBC099765E39FA37EB780B92A140A94C86BB0B3B3D98226B38825979732'
$pins = [ordered]@{
    'speech/whisper/ggml-base.dll'   = '3EEFA9A256A7EF4774EC07D553CCECB771498A92000D0DB7AB3443D79B795E86'
    'speech/whisper/ggml-cpu.dll'    = '91240F9A352783312430E3B5D816621675AFD2DFB9DF28161BEA235C4B7F1CE3'
    'speech/whisper/ggml.dll'        = '4F681CCA3014879E623B9B44F69B0864A9DDD530C32CE05C106105F4EEC0897A'
    'speech/whisper/SDL2.dll'        = 'DE23DB1694A3C7A4A735E7ECD3D214B2023CC2267922C6C35D30C7FC7370D677'
    'speech/whisper/whisper-cli.exe' = 'DC1648751878E91ACB5CFAA69BD85CFF64EDE44497A108844AD9D4F106CB14E8'
    'speech/whisper/whisper.dll'     = '4155EDB6868810B56423CB0089FEE85F4E8739FB86053B269F4E7C6350EC61FF'
    'speech/ggml-base-q5_1.bin'      = '422F1AE452ADE6F30A004D7E5C6A43195E4433BC370BF23FAC9CC591F01A8898'
    'speech/ggml-small.en-q5_1.bin'  = 'BFDFF4894DCB76BBF647D56263EA2A96645423F1669176F4844A1BF8E478AD30'
    'speech/ggml-silero-v5.1.2.bin'  = '29940D98D42B91FBD05CE489F3ECF7C72F0A42F027E4875919A28FB4C04EA2CF'
    'Notices/Whisper-cpp.txt'        = 'E562A2DDFAF8280537795AC5ECD34E3012B6582A147EF69BA6A6A5C08C84757D'
    'Notices/Whisper.txt'            = 'B5D65A59060E68C4FF940E1EDDFA6F94B2D68FDF58ED7F4DD57721C997E35E9D'
    'Notices/Silero.txt'             = '2E63E9A38B6E8FC0C7BC37CE174CACA1862870856C6DAF5697CFB785E925520B'
    'Notices/SDL.txt'                = '9928507F684C1965D07F2B6EF4B4723D5EFC2F6B4AB731F743A413C51C319927'
}
$sources = @{
    'speech/ggml-base-q5_1.bin'     = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base-q5_1.bin'
    'speech/ggml-small.en-q5_1.bin' = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.en-q5_1.bin'
    'speech/ggml-silero-v5.1.2.bin' = 'https://huggingface.co/ggml-org/whisper-vad/resolve/main/ggml-silero-v5.1.2.bin'
    'Notices/Whisper-cpp.txt'       = 'https://raw.githubusercontent.com/ggml-org/whisper.cpp/v1.8.2/LICENSE'
    'Notices/Whisper.txt'           = 'https://raw.githubusercontent.com/openai/whisper/v20250625/LICENSE'
    'Notices/Silero.txt'            = 'https://raw.githubusercontent.com/snakers4/silero-vad/v5.1.2/LICENSE'
    'Notices/SDL.txt'               = 'https://raw.githubusercontent.com/libsdl-org/SDL/release-2.28.5/LICENSE.txt'
}

function Assert-PlainFolder([string]$Path) {
    if ($Path -notmatch '^[A-Za-z]:[\\/]' -or $Path.Substring(2).Contains(':')) {
        throw 'Use an absolute local build directory.'
    }
    for ($dir = [IO.DirectoryInfo]::new($Path); $dir; $dir = $dir.Parent) {
        if ($dir.Exists -and ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Do not use linked speech or notice directories.'
        }
    }
}
function Assert-Asset([string]$Path,[string]$Digest) {
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -cne $Digest) {
        throw "Unverified dictation asset: $($file.Name)"
    }
}
function Get-DictationAsset([string]$Url,[string]$Target) {
    & "$env:SystemRoot\System32\curl.exe" --disable -fsSL --proto '=https' --proto-redir '=https' --connect-timeout 20 --max-time 600 --max-filesize 200000000 --retry 2 --output $Target $Url
    if ($LASTEXITCODE) { throw "Could not fetch $([IO.Path]::GetFileName($Target))." }
}

Assert-PlainFolder $Destination
if ($CacheDirectory) { Assert-PlainFolder $CacheDirectory }
foreach ($name in $pins.Keys) {
    $out = Join-Path $Destination $name
    Assert-PlainFolder ([IO.Path]::GetDirectoryName($out))
    if (Test-Path -LiteralPath $out) { Assert-Asset $out $pins[$name] }
    if ($CacheDirectory) {
        $cached = Join-Path $CacheDirectory $name
        Assert-PlainFolder ([IO.Path]::GetDirectoryName($cached))
        Assert-Asset $cached $pins[$name]
    }
}

# Validate all 13 files in a unique scratch folder before committing any of them.
$pending = Join-Path $Destination ('.dictation-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $pending
$zip = $null
try {
    foreach ($name in $pins.Keys) {
        $file = Join-Path $pending ([IO.Path]::GetFileName($name))
        if ($CacheDirectory) {
            [IO.File]::Copy((Join-Path $CacheDirectory $name),$file,$false)
        } elseif ($sources.ContainsKey($name)) {
            Get-DictationAsset $sources[$name] $file
        } else {
            if (!$zip) {
                $archive = Join-Path $pending 'whisper.zip'
                Get-DictationAsset $archiveUrl $archive
                Assert-Asset $archive $archiveSha
                $zip = [IO.Compression.ZipFile]::OpenRead($archive)
            }
            $entry = $zip.GetEntry('Release/' + [IO.Path]::GetFileName($name))
            if (!$entry -or $entry.Length -gt 16MB) { throw "Unexpected archive entry for $name." }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$file,$false)
        }
        Assert-Asset $file $pins[$name]
    }
    foreach ($name in $pins.Keys) {
        $out = Join-Path $Destination $name
        if (![IO.File]::Exists($out)) {
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))
            [IO.File]::Move((Join-Path $pending ([IO.Path]::GetFileName($name))),$out)
        }
        Assert-Asset $out $pins[$name]
    }
} finally {
    if ($zip) { $zip.Dispose() }
    foreach ($name in @($pins.Keys) + 'whisper.zip') {
        [IO.File]::Delete((Join-Path $pending ([IO.Path]::GetFileName($name))))
    }
    [IO.Directory]::Delete($pending,$false)
}
Write-Output 'Verified 9 local dictation assets and 4 notices.'
