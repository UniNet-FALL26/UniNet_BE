[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$ops=Get-Content -Raw (Join-Path $env:LOCALAPPDATA 'UniNetDpAzureRehearsal/current-operation.txt')
$receipt=Get-Content -Raw (Join-Path $ops 'synthetic-image-published.json')|ConvertFrom-Json
if($receipt.Repository -ne 'trangtanduoc/uninet-dp-rehearsal' -or $receipt.Status -ne 'PUBLISHED_REQUIRES_REGISTRY_VERIFICATION'){throw 'Unexpected publisher receipt.'}
$handler=[Net.Http.HttpClientHandler]::new();$handler.AllowAutoRedirect=$true
$client=[Net.Http.HttpClient]::new($handler);$client.Timeout=[TimeSpan]::FromSeconds(40)
function Read-Registry([string]$Path){
    $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,('https://registry-1.docker.io/v2/'+$receipt.Repository+'/'+$Path))
    $request.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$script:pullToken)
    $request.Headers.Accept.ParseAdd('application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json, application/vnd.oci.image.index.v1+json')
    $response=$client.Send($request)
    if(!$response.IsSuccessStatusCode){throw ('Anonymous registry pull rejected: HTTP '+[int]$response.StatusCode)}
    $bytes=$response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();$digest=$null
    if($response.Headers.Contains('Docker-Content-Digest')){$digest=@($response.Headers.GetValues('Docker-Content-Digest'))[0]}
    $request.Dispose();$response.Dispose()
    [pscustomobject]@{Bytes=$bytes;Digest=$digest}
}
try{
    $tokenResponse=$client.GetAsync('https://auth.docker.io/token?service=registry.docker.io&scope=repository:'+ $receipt.Repository+':pull').GetAwaiter().GetResult()
    if(!$tokenResponse.IsSuccessStatusCode){throw 'Anonymous registry token request failed.'}
    $script:pullToken=($tokenResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()|ConvertFrom-Json).token
    $manifest=Read-Registry ('manifests/'+$receipt.Tag)
    $calculated='sha256:'+([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($manifest.Bytes))).ToLowerInvariant()
    if($manifest.Digest -cne $calculated){throw 'Registry manifest digest mismatch.'}
    $content=[Text.Encoding]::UTF8.GetString($manifest.Bytes)|ConvertFrom-Json
    if($content.manifests){throw 'Unexpected image index; review platform selection before job creation.'}
    $configBytes=Read-Registry ('blobs/'+$content.config.digest)
    if(('sha256:'+([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($configBytes.Bytes))).ToLowerInvariant()) -cne $content.config.digest){throw 'Image config digest mismatch.'}
    $config=[Text.Encoding]::UTF8.GetString($configBytes.Bytes)|ConvertFrom-Json
    if($config.os -ne 'linux' -or $config.architecture -ne 'amd64' -or $config.config.User -ne '1654:1654' -or
        ($config.config.Entrypoint -join ' ') -notmatch 'DpPersistenceRehearsal'){throw 'Image platform/user/entrypoint differs from reviewed tool.'}
    $names=@($config.config.Env|ForEach-Object {($_ -split '=',2)[0]})
    if(@($names|Where-Object {$_ -match '(?i)ConnectionStrings|Jwt|GitHub|Cloudinary|Password|Secret|Token|Neon|Brevo|PayOS'}).Count){throw 'Unexpected application credential environment in image.'}
    Add-Type -AssemblyName System.Formats.Tar
    $layer=Read-Registry ('blobs/'+$content.layers[-1].digest)
    if($layer.Bytes.Length -gt 10485760 -or ('sha256:'+([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($layer.Bytes))).ToLowerInvariant()) -cne $content.layers[-1].digest){throw 'Application layer invalid or oversized.'}
    $memory=[IO.MemoryStream]::new($layer.Bytes,$false);$gzip=[IO.Compression.GZipStream]::new($memory,[IO.Compression.CompressionMode]::Decompress)
    $tar=[System.Formats.Tar.TarReader]::new($gzip);$fileCount=0;$toolFound=$false
    try{while($entry=$tar.GetNextEntry()){
        if($entry.Name -match '(?i)(^|/)\.env|key-.*\.xml|\.(pfx|pem|dpapi)$|backup|UniNet\.API\.dll|appsettings'){throw 'Disallowed file in synthetic application layer.'}
        if($entry.Name.EndsWith('/DpPersistenceRehearsal.dll')){$toolFound=$true};$fileCount++
    }}finally{$tar.Dispose();$gzip.Dispose();$memory.Dispose()}
    if(!$toolFound){throw 'Synthetic executable not found in application layer.'}
    $verified=[ordered]@{Status='REGISTRY_VERIFIED';Repository=$receipt.Repository;Tag=$receipt.Tag;Digest=$calculated;
        Image=($receipt.Repository+'@'+$calculated);FullImage=('docker.io/'+$receipt.Repository+'@'+$calculated);
        AnonymousPull=$true;LinuxAmd64=$true;User='1654:1654';ApplicationLayerChecked=$true;ApplicationLayerEntries=$fileCount;ProductionCredentialsIncluded=$false}
    [IO.File]::WriteAllText((Join-Path $ops 'synthetic-image-verified.json'),($verified|ConvertTo-Json))
    [pscustomobject]$verified
}finally{$client.Dispose();$script:pullToken=$null}
