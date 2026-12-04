[CmdletBinding()]
param([Parameter(Mandatory)][string]$PublisherReceipt,[Parameter(Mandatory)][string]$OutputReceipt)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $OutputReceipt){throw 'Verification receipt exists; do not overwrite'}
$receipt=Get-Content -LiteralPath $PublisherReceipt -Raw|ConvertFrom-Json
if($receipt.Repository -ne 'trangtanduoc/uninet-dp-rehearsal' -or $receipt.Tool -ne 'DpSignedRehearsal' -or $receipt.Tag -notmatch '^signed-v1-' -or $receipt.Status -ne 'PUBLISHED_REQUIRES_REGISTRY_VERIFICATION'){throw 'Unexpected signed publisher receipt'}
$client=[Net.Http.HttpClient]::new();$client.Timeout=[TimeSpan]::FromSeconds(45)
function Read-Public([string]$Path){
    $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,('https://registry-1.docker.io/v2/'+$receipt.Repository+'/'+$Path))
    $request.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$script:publicPull)
    $request.Headers.Accept.ParseAdd('application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json')
    $r=$client.Send($request);if(!$r.IsSuccessStatusCode){throw ('Anonymous pull HTTP '+[int]$r.StatusCode)}
    $bytes=$r.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();$digest=$null
    if($r.Headers.Contains('Docker-Content-Digest')){$digest=@($r.Headers.GetValues('Docker-Content-Digest'))[0]}
    return [pscustomobject]@{Bytes=$bytes;Digest=$digest}
}
function Digest($Bytes){'sha256:'+([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes))).ToLowerInvariant()}
try{
    $r=$client.GetAsync('https://auth.docker.io/token?service=registry.docker.io&scope=repository:'+ $receipt.Repository+':pull').GetAwaiter().GetResult()
    if(!$r.IsSuccessStatusCode){throw 'Anonymous pull auth unavailable'}
    $script:publicPull=($r.Content.ReadAsStringAsync().GetAwaiter().GetResult()|ConvertFrom-Json).token
    $manifest=Read-Public ('manifests/'+$receipt.Tag);$digest=Digest $manifest.Bytes
    if($digest -cne $manifest.Digest){throw 'Manifest digest mismatch'}
    $m=[Text.Encoding]::UTF8.GetString($manifest.Bytes)|ConvertFrom-Json
    if($m.manifests){throw 'Unexpected multiplatform index'}
    $config=Read-Public ('blobs/'+$m.config.digest)
    if((Digest $config.Bytes) -cne $m.config.digest){throw 'Config digest mismatch'}
    $c=[Text.Encoding]::UTF8.GetString($config.Bytes)|ConvertFrom-Json
    if($c.os -ne 'linux' -or $c.architecture -ne 'amd64' -or $c.config.User -ne '1654:1654' -or ($c.config.Entrypoint -join ' ') -notmatch 'DpSignedRehearsal.dll'){throw 'Image config mismatch'}
    if(@($c.config.Env|Where-Object {($_ -split '=',2)[0] -match '(?i)ConnectionStrings|Jwt|GitHub|Password|Secret|Token|SYNTHETIC_|Neon'}).Count){throw 'Unexpected image environment'}
    $app=Read-Public ('blobs/'+$m.layers[-1].digest)
    if($app.Bytes.Length -gt 10485760 -or (Digest $app.Bytes) -cne $m.layers[-1].digest){throw 'App layer mismatch'}
    Add-Type -AssemblyName System.Formats.Tar
    $memory=[IO.MemoryStream]::new($app.Bytes,$false);$gzip=[IO.Compression.GZipStream]::new($memory,[IO.Compression.CompressionMode]::Decompress);$tar=[System.Formats.Tar.TarReader]::new($gzip)
    $found=$false;$count=0
    try{while($entry=$tar.GetNextEntry()){
        if($entry.Name -match '(?i)(^|/)\.env|key-.*\.xml|\.(pfx|pem|dpapi)$|backup|synthetic-state|receipt\.json|UniNet\.API\.dll|appsettings'){throw 'Disallowed app-layer content'}
        if($entry.Name.EndsWith('/DpSignedRehearsal.dll')){
            $stream=[IO.MemoryStream]::new();$entry.DataStream.CopyTo($stream)
            if((Digest $stream.ToArray()) -cne ('sha256:'+$receipt.AssemblySha256)){throw 'Actual registry assembly differs from published source build'}
            $stream.Dispose();$found=$true
        };$count++
    }}finally{$tar.Dispose();$gzip.Dispose();$memory.Dispose()}
    if(!$found){throw 'Signed tool assembly not found'}
    $result=[ordered]@{Status='REGISTRY_VERIFIED';Repository=$receipt.Repository;Tag=$receipt.Tag;Digest=$digest;FullImage=('docker.io/'+$receipt.Repository+'@'+$digest);AnonymousPull=$true;User='1654:1654';LinuxAmd64=$true;AssemblyMatched=$true;SourceHash=$receipt.SourceHash;ApplicationLayerEntries=$count;AzureWrites=0}
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputReceipt),($result|ConvertTo-Json))
    [pscustomobject]$result
}finally{$script:publicPull=$null;$client.Dispose()}
