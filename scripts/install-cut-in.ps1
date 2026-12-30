# Stage the verified CPU recogniser. No installer or code from a package runs here.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Restore)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$cache=Join-Path $root 'local/speech-downloads/ctc-small'
$target=[IO.Path]::GetFullPath($OutputDirectory)
foreach ($dir in @("$root/local","$root/local/speech-downloads",$cache,$target,"$target/speech")) {
    $folder=[IO.Directory]::CreateDirectory($dir)
    if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'No linked cut-in directories.'}
}
$hash=@{}
foreach($pin in Get-Content -LiteralPath "$root/installer/review-dependencies.sha256") {
    if ($pin -cnotmatch '^([A-F0-9]{64})  ([a-zA-Z0-9_./-]+)$') {throw 'Malformed release pin.'}
    $hash.Add($Matches[2],$Matches[1])
}
function Test-CutInAsset([string]$file,[string]$digest) {
    if (!$digest) {throw "No checksum for $file"}
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {return $false}
    if ((Get-Item -Force -LiteralPath $file).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Linked speech file.'}
    return ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ceq $digest)
}
function Get-CutInAsset([string]$name,[string]$digest,[string]$url) {
    $file=Join-Path $cache $name
    if (!(Test-Path -LiteralPath $file)) {
        if (!$Restore) {throw "Missing $name. Use -Restore to download the pinned dependency."}
        $temp=Join-Path $cache ([guid]::NewGuid().ToString('N')+'.part')
        & curl.exe -fsSL --max-time 180 --max-filesize 85000000 --proto '=https' --proto-redir '=https' $url -o $temp
        if ($LASTEXITCODE -or !(Test-CutInAsset $temp $digest)) {throw "Cannot verify $name"}
        Move-Item -LiteralPath $temp -Destination $file
    }
    if (!(Test-CutInAsset $file $digest)) {throw "Unexpected contents of $name"}
    return $file
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Copy-CutInPackage([string]$id,[string]$digest,[string]$prefix,[string[]]$names) {
    $archive="$id.1.12.23.nupkg"
    $file=Get-CutInAsset $archive $digest "https://api.nuget.org/v3-flatcontainer/$id/1.12.23/$archive"
    $zip=[IO.Compression.ZipFile]::OpenRead($file)
    try {
        foreach($name in $names) {
            $dest=Join-Path $target $name
            if (Test-CutInAsset $dest $hash[$name]) {continue}
            $entry=$zip.GetEntry($prefix+$name)
            if (!$entry -or $entry.Length -gt 16MB) {throw "Invalid $name"}
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dest,$true)
            if (!(Test-CutInAsset $dest $hash[$name])) {throw "Unexpected library $name"}
        }
    } finally {$zip.Dispose()}
}
Copy-CutInPackage 'org.k2fsa.sherpa.onnx' '24BCD3DC91B6A442D32AB9951EE15A0EDBF76695FF0F209D3505FA481130D121' 'lib/net45/' @('sherpa-onnx.dll')
Copy-CutInPackage 'org.k2fsa.sherpa.onnx.runtime.win-x64' '54839AFCEF3F8540BD2ED09CBF2D3546405F479CB66D427284296E8F5170635D' 'runtimes/win-x64/native/' @('sherpa-onnx-c-api.dll','onnxruntime.dll')
$base='https://huggingface.co/csukuangfj/sherpa-onnx-nemo-ctc-en-conformer-small/resolve/808a1d9d688b060b008b4fb50817e0b1cb51e572/'
$models=@(
    @('model.int8.onnx','speech/ronin-cut-in.onnx'),
    @('tokens.txt','speech/ronin-cut-in.txt')
)
$verify='https://huggingface.co/k2-fsa/sherpa-onnx-zipformer-gigaspeech-2023-12-12/resolve/747909e3f40846af7c487eb4ea7c9954e4979da1/'
$checks=@(
    @('decoder-epoch-30-avg-1.onnx','speech/ronin-check-decoder.onnx'),
    @('encoder-epoch-30-avg-1.int8.onnx','speech/ronin-check-encoder.onnx'),
    @('joiner-epoch-30-avg-1.int8.onnx','speech/ronin-check-joiner.onnx'),
    @('tokens.txt','speech/ronin-check-tokens.txt')
)
$checkFolder=[IO.Directory]::CreateDirectory((Join-Path $cache 'giga'))
if ($checkFolder.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Linked verifier cache.'}
foreach ($pair in ($models + $checks)) {
    $name,$rel=$pair
    $secondary=$rel.StartsWith('speech/ronin-check-')
    $source=if($secondary){'giga/'+$name}else{$name}
    $url=if($secondary){$verify+$name}else{$base+$name}
    $asset=Get-CutInAsset $source $hash[$rel] $url
    $dest=Join-Path $target $rel
    if (!(Test-CutInAsset $dest $hash[$rel])) {
        [IO.File]::Copy($asset,$dest,$true)
        if (!(Test-CutInAsset $dest $hash[$rel])) {throw "Invalid staged $name"}
    }
}
