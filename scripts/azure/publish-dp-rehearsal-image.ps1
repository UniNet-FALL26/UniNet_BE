[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param([switch]$ApproveBuildAndPublish)
$ErrorActionPreference='Stop'
$root=Join-Path $PSScriptRoot 'DpPersistenceRehearsal'
$sourceHash=(Get-FileHash (Join-Path $root 'Program.cs') -Algorithm SHA256).Hash.ToLowerInvariant()
$tag='rehearsal-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+$sourceHash.Substring(0,10)+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6)
$repository='trangtanduoc/uninet-dp-rehearsal'
if(!$ApproveBuildAndPublish -or $WhatIfPreference){[pscustomobject]@{Repository=$repository;Tag=$tag;Publisher='DotNetSdkDaemonless';Approved=$false};return}
if(!$PSCmdlet.ShouldProcess($repository+':'+$tag,'Publish reviewed synthetic-only image; never modify production repository')){return}
$helper=Get-Command docker-credential-desktop -ErrorAction Stop
$credentialText=('https://index.docker.io/v1/' | & $helper.Source get 2>$null|Out-String)
if($LASTEXITCODE -ne 0){throw 'Existing DockerHub credential unavailable; no credential changes performed.'}
$credential=$credentialText|ConvertFrom-Json
if($credential.Username -ne 'trangtanduoc' -or !$credential.Secret){throw 'Unexpected DockerHub publisher.'}
$handler=[Net.Http.HttpClientHandler]::new();$handler.AllowAutoRedirect=$false
$client=[Net.Http.HttpClient]::new($handler);$client.Timeout=[TimeSpan]::FromSeconds(20)
try{
    $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,('https://auth.docker.io/token?service=registry.docker.io&scope=repository:'+$repository+':pull,push'))
    $request.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Basic',[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($credential.Username+':'+$credential.Secret)))
    $response=$client.Send($request)
    if(!$response.IsSuccessStatusCode){throw ('DockerHub publisher auth blocked: HTTP '+[int]$response.StatusCode+'; no build/push or credential changes attempted.')}
    $token=($response.Content.ReadAsStringAsync().GetAwaiter().GetResult()|ConvertFrom-Json).token
    $part=$token.Split('.')[1].Replace('-','+').Replace('_','/');$part=$part.PadRight($part.Length+(4-$part.Length%4)%4,'=')
    $claims=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($part))|ConvertFrom-Json
    $scope=@($claims.access|Where-Object name -eq $repository)
    if(@($scope.actions) -notcontains 'push'){throw 'DockerHub publisher lacks push scope for the synthetic repository.'}
    $head=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Head,('https://registry-1.docker.io/v2/'+$repository+'/manifests/'+$tag))
    $head.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$token)
    $head.Headers.Accept.ParseAdd('application/vnd.oci.image.manifest.v1+json')
    $state=$client.Send($head)
    if([int]$state.StatusCode -ne 404){throw 'New-tag absence is not proven; no overwrite/push allowed.'}
}finally{$client.Dispose();$token=$null}
$credential=$null;$credentialText=$null
$ops=Get-Content -Raw (Join-Path $env:LOCALAPPDATA 'UniNetDpAzureRehearsal/current-operation.txt')
$start=[Diagnostics.ProcessStartInfo]::new('dotnet');$start.UseShellExecute=$false;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
foreach($arg in @('publish',(Join-Path $root 'DpPersistenceRehearsal.csproj'),'-c','Release','--os','linux','--arch','x64','--self-contained','false',
    '--artifacts-path',(Join-Path $ops 'synthetic-build'),'/t:PublishContainer','-p:EnableSdkContainerSupport=true',
    '-p:UseAppHost=false','-p:ContainerBaseImage=mcr.microsoft.com/dotnet/aspnet:8.0','-p:ContainerUser=1654:1654',
    '-p:ContainerRegistry=docker.io',('-p:ContainerRepository='+$repository),('-p:ContainerImageTags='+$tag),'-v','minimal')){$start.ArgumentList.Add($arg)}
$process=[Diagnostics.Process]::new();$process.StartInfo=$start;[void]$process.Start()
$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync();$timer=[Diagnostics.Stopwatch]::StartNew()
while(!$process.WaitForExit(1000)){
    if($timer.Elapsed.TotalSeconds -gt 600){$process.Kill($true);throw 'Image publish timeout; registry state must be inspected before another write.'}
    if([int]$timer.Elapsed.TotalSeconds % 20 -eq 0){'Synthetic-only image build/publish running; credentials/output withheld.'}
}
$out=$stdout.GetAwaiter().GetResult();$err=$stderr.GetAwaiter().GetResult()
if($process.ExitCode -ne 0){
    $codes=@([regex]::Matches($out+$err,'\b(?:NETSDK|MSB|CONTAINER|NU|CS)\d{3,5}\b')|ForEach-Object {$_.Value}|Sort-Object -Unique)
    $failure=[ordered]@{Status='PUBLISH_FAILED_OR_UNCERTAIN';ErrorCodes=$codes;Repository=$repository;Tag=$tag;CredentialsModified=$false;RawOutputWithheld=$true}
    [IO.File]::WriteAllText((Join-Path $ops 'synthetic-image-failed.json'),($failure|ConvertTo-Json))
    [pscustomobject]$failure
    throw 'Synthetic image publish failed; inspect registry state before another write.'
}
$receipt=[ordered]@{Status='PUBLISHED_REQUIRES_REGISTRY_VERIFICATION';Repository=$repository;Tag=$tag;SourceHash=$sourceHash;BuildMethod='DotNetSdkPublishContainer';ProductionImageModified=$false;CredentialsModified=$false}
[IO.File]::WriteAllText((Join-Path $ops 'synthetic-image-published.json'),($receipt|ConvertTo-Json))
[pscustomobject]$receipt
