#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $InnoCompiler,
    [string] $CacheDirectory,
    [switch] $Web,
    [switch] $Fixture
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$bin=Join-Path $root out
if (Test-Path "$root/installer/voice-lock.psd1") {throw 'Build only inside the sanitised community export.'}
if (!(Test-Path "$root/.gitattributes") -or !(Select-String -SimpleMatch 'Ronin.Community' -Quiet -Path "$root/core/RoninIdentity.cs")) {throw 'Community profile isolation missing.'}
$compiler=Get-Item -LiteralPath $InnoCompiler
if($compiler.Name -ine 'ISCC.exe' -or ($compiler.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Choose the installed Inno Setup compiler.'}
$dst=Join-Path $root $(if($Fixture){if($Web){'local/fixture-web'}else{'local/fixture-setup'}}elseif($Web){'web-release'}else{'release'})
if(Test-Path -LiteralPath $dst){throw "Use a fresh release folder. Move aside $dst first."}
$allowed=@{}
foreach($line in Get-Content -LiteralPath "$root/installer/review-dependencies.sha256") {
    if($line -cnotmatch '^([A-F0-9]{64})  ([A-Za-z0-9_.-]+|speech/ronin-[A-Za-z0-9_.-]+)$'){continue}
    $allowed.Add($Matches[2],$Matches[1])
}
if ($allowed.Count -ne 16) {throw 'Reconcile the pinned redistributable inventory.'}
$generated=@('RONIN.exe','RONIN.exe.config','ronin-link.cjs','speech/hermes_rvc.py')
$items=@(Get-ChildItem -LiteralPath $bin -Recurse -Force)
if ($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {throw 'Linked build input'}
$inputFiles=@($items | Where-Object { !$_.PSIsContainer })
if ($inputFiles.Count -ne 20) {throw 'Build in a fresh community folder first. Expected 20 runtime files.'}
foreach($item in $inputFiles){
    $name=[IO.Path]::GetRelativePath($bin,$item.FullName).Replace('\','/')
    if($name -cin $generated){continue}
    if(!$allowed.ContainsKey($name) -or (Get-FileHash -LiteralPath $item.FullName).Hash -cne $allowed[$name]) {throw "Unexpected build input $name"}
}
if((Get-FileHash "$bin/speech/hermes_rvc.py").Hash -cne (Get-FileHash "$root/platform/windows/hermes_rvc.py").Hash -or
 !(Select-String -SimpleMatch 'PRIVATE_VOICE_NOT_DISTRIBUTED' -Quiet -Path "$bin/speech/hermes_rvc.py")) {throw 'Unexpected voice input'}
if((Get-Item -LiteralPath "$bin/RONIN.exe").VersionInfo.ProductName -cne 'RONIN'){throw 'Invalid executable'}
$payload=Join-Path $root ('local/community-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $payload
$null=New-Item -ItemType Directory -Path "$payload/Notices"
$null=New-Item -ItemType Directory -Path "$payload/speech"
foreach($item in $inputFiles){
    $name=[IO.Path]::GetRelativePath($bin,$item.FullName)
    [IO.File]::Copy($item.FullName,(Join-Path $payload $name))
}
$opts=@{Destination=$payload}
if($CacheDirectory){$opts.CacheDirectory=(Resolve-Path -LiteralPath $CacheDirectory).Path}
& "$PSScriptRoot/stage-dictation.ps1" @opts
$notices="$payload/Notices"
Copy-Item -LiteralPath "$root/apps/scene/node_modules/three/LICENSE" -Destination "$notices/Three.txt"
Copy-Item -LiteralPath "$root/apps/scene/node_modules/d3-hierarchy/LICENSE" -Destination "$notices/Hierarchy.txt"
Copy-Item -LiteralPath "$root/core/WORDNET-LICENSE.txt","$root/core/surface-library.tsv","$root/docs/OFFLINE-SOURCES.md" -Destination $notices
Copy-Item -LiteralPath "$root/docs/ATLAS.md","$root/installer/NOTICES.md" -Destination $notices
$atlas=[IO.Compression.ZipFile]::OpenRead("$root/apps/scene/atlas/places.zip")
try{
    foreach($name in 'Sources.txt','UNICODE-LICENSE.txt'){
        $part=$atlas.GetEntry($name)
        if(!$part -or $part.Length -gt 1MB){throw 'Missing atlas notice'}
        [IO.Compression.ZipFileExtensions]::ExtractToFile($part,"$notices/$name")
    }
}finally{$atlas.Dispose()}
foreach($line in Get-Content "$PSScriptRoot/notices.sha256"){
    if($line -cnotmatch '^([0-9A-F]{64}) ([A-Za-z0-9.-]+\.txt) (https://raw\.githubusercontent\.com/[\w./-]+)$'){throw 'Invalid notice pin'}
    $sha,$filename,$url=$Matches[1],$Matches[2],$Matches[3]
    $out="$notices/$filename"
    if($CacheDirectory) { [IO.File]::Copy("$CacheDirectory/Notices/$filename",$out) }
    else { Invoke-WebRequest -Uri $url -OutFile $out -TimeoutSec 40 -MaximumRetryCount 2 }
    if((Get-FileHash -LiteralPath $out).Hash -cne $sha){throw "Check $filename"}
}
Copy-Item -LiteralPath "$PSScriptRoot/START.txt" -Destination $payload
$fx="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319"
$src=@('Trust.cs','WebRuntime.cs','StudioTools.cs','LocalAI.cs','CommunitySetup.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
& "$fx/csc.exe" "@$root/scripts/compiler.rsp" /target:exe /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Management.dll "/out:$payload/CommunitySetup.exe" @src
if($LASTEXITCODE){throw 'Dependency helper compilation failed'}
Copy-Item -LiteralPath "$payload/RONIN.exe.config" -Destination "$payload/CommunitySetup.exe.config"
function Read-Manifest {
    foreach ($f in (Get-ChildItem -LiteralPath $payload -File -Force -Recurse|Sort-Object FullName)){
        $name=[IO.Path]::GetRelativePath($payload,$f.FullName).Replace('\','/')
        if($name -ceq 'RONIN.community.sha256'){continue}
        if($name -match '\.(pth|index|mp3|wav|db|sqlite3|log|pfx|key)$' -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Rejected $name"}
        (Get-FileHash -LiteralPath $f.FullName).Hash+'  '+$name
    }
}
$manifest=@(Read-Manifest)
if($manifest.Count -ne 49){throw "Check the staged file list: $($manifest.Count)"}
$manifest|Set-Content -Encoding ascii -LiteralPath "$payload/RONIN.community.sha256"
$null=New-Item -ItemType Directory -Path $dst
$opts=@('/Qp',"/O$dst")
if ($Fixture){ $opts+='/DCommunityFixture' }
if ($Web){
    $opts+='/DCommunityWeb'
    $pins = @(Get-Content "$PSScriptRoot/Recognition.iss")
    if ($pins.Count -ne 7) {throw 'Incomplete web installer'}
    $required = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($model in Get-ChildItem "$payload/speech" -File){
        if($model.Extension -in '.onnx','.bin'){[void]$required.Add($model.Name)}
    }
    foreach($pin in $pins){
        if ($pin -cnotmatch '^Source: "https://huggingface\.co/[^"]+"; DestName: "([\w.-]+)"; .*Hash: "([0-9a-f]{64})"; ExternalSize: (\d+);') {throw 'Unexpected voice download'}
        if(!$required.Remove($Matches[1])){throw 'Duplicate or unrecognised voice asset'}
        $file=Get-Item -LiteralPath "$payload/speech/$($Matches[1])"
        if ($file.Length -ne [int64]$Matches[3] -or (Get-FileHash $file.FullName).Hash -ne $Matches[2]) {throw 'Recognition digest mismatch'}
    }
    if($required.Count){throw 'Missing web installer download'}
}
$env:RONIN_COMMUNITY_PAYLOAD=$payload
try{
    & $compiler.FullName @opts "$PSScriptRoot/Community.iss"
    if($LASTEXITCODE){throw 'Setup compiler failed'}
}finally{Remove-Item Env:RONIN_COMMUNITY_PAYLOAD}
if(Compare-Object $manifest @(Read-Manifest)){throw 'Payload changed during compression.'}
$file=if($Fixture){'Test-Community.exe'}elseif($Web){'RONIN-Community-Web-Setup.exe'}else{'RONIN-Community-Setup.exe'}
$sum=(Get-FileHash -LiteralPath "$dst/$file").Hash+'  '+$file
$sum|Set-Content -Encoding ascii -LiteralPath "$dst/SHA256SUMS.txt"
Write-Output "Payload $payload"
Write-Output $sum
