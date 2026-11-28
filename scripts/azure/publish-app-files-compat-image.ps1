[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param([switch]$ApproveBuildAndPublish,[string]$ResumeAbsentTag)
$ErrorActionPreference='Stop'
$project=Join-Path $PSScriptRoot 'DpAppFilesCompat/DpAppFilesCompat.csproj'
$source=Join-Path $PSScriptRoot 'DpAppFilesCompat/Program.cs'
$sourceHash=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()
$tag='app-files-v1-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+$sourceHash.Substring(0,10)+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6)
if($ResumeAbsentTag){
    if($ResumeAbsentTag -notmatch ('^app-files-v1-[0-9]{8}-[0-9]{6}-'+$sourceHash.Substring(0,10)+'-[a-f0-9]{6}$')){throw 'Resume tag does not match current source'}
    $tag=$ResumeAbsentTag
}
$repository='trangtanduoc/uninet-dp-rehearsal'
if(!$ApproveBuildAndPublish -or $WhatIfPreference){[pscustomobject]@{Repository=$repository;Tag=$tag;AzureWrites=0;Apply=$false};return}
if(!$PSCmdlet.ShouldProcess($repository+':'+$tag,'Publish regular App synthetic v1 only; preserve existing tags/digests')){return}
$helper=Get-Command docker-credential-desktop -ErrorAction Stop
$credentialText=('https://index.docker.io/v1/'|& $helper.Source get 2>$null|Out-String)
if($LASTEXITCODE -ne 0){throw 'Local publisher credential unavailable; no credential changes'}
$credential=$credentialText|ConvertFrom-Json
if($credential.Username -ne 'trangtanduoc' -or !$credential.Secret){throw 'Unexpected publisher'}
$client=[Net.Http.HttpClient]::new();$client.Timeout=[TimeSpan]::FromSeconds(30)
try{
    $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,('https://auth.docker.io/token?service=registry.docker.io&scope=repository:'+$repository+':pull,push'))
    $request.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Basic',[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($credential.Username+':'+$credential.Secret)))
    $response=$client.Send($request)
    if(!$response.IsSuccessStatusCode){throw ('Publisher auth HTTP '+[int]$response.StatusCode)}
    $token=($response.Content.ReadAsStringAsync().GetAwaiter().GetResult()|ConvertFrom-Json).token
    $part=$token.Split('.')[1].Replace('-','+').Replace('_','/');$part=$part.PadRight($part.Length+(4-$part.Length%4)%4,'=')
    $claims=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($part))|ConvertFrom-Json
    if(@(($claims.access|Where-Object name -eq $repository).actions) -notcontains 'push'){throw 'No synthetic repository push permission'}
    $head=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Head,('https://registry-1.docker.io/v2/'+$repository+'/manifests/'+$tag))
    $head.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$token)
    if([int]$client.Send($head).StatusCode -ne 404){throw 'New tag absence not verified; no overwrite'}
}finally{$client.Dispose();$token=$null;$credential=$null;$credentialText=$null}
$ops=Join-Path (Join-Path $env:LOCALAPPDATA 'UniNetDpAppFilesCompat') $tag
if(Test-Path -LiteralPath (Join-Path $ops 'published.json')){throw 'Publish already recorded; reconcile instead of retry'}
[void][IO.Directory]::CreateDirectory($ops)
$intentPath=Join-Path $ops 'publish-intent.json'
if(Test-Path -LiteralPath $intentPath){throw 'Prior publish intent exists; reconcile instead of retry'}
[IO.File]::WriteAllText($intentPath,(@{Repository=$repository;Tag=$tag;SourceHash=$sourceHash;State='PUBLISH_MAY_BE_SUBMITTED';AzureWrites=0}|ConvertTo-Json))
$start=[Diagnostics.ProcessStartInfo]::new('dotnet');$start.UseShellExecute=$false;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
foreach($arg in @('publish',$project,'-c','Release','--os','linux','--arch','x64','--self-contained','false','--artifacts-path',(Join-Path $ops 'build'),
    '/t:PublishContainer','-p:EnableSdkContainerSupport=true','-p:UseAppHost=false','-p:ContainerBaseImage=mcr.microsoft.com/dotnet/aspnet:8.0',
    '-p:ContainerUser=1654:1654','-p:ContainerRegistry=docker.io',('-p:ContainerRepository='+$repository),('-p:ContainerImageTags='+$tag),'-v','minimal')){$start.ArgumentList.Add($arg)}
$process=[Diagnostics.Process]::new();$process.StartInfo=$start;[void]$process.Start()
$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync();$timer=[Diagnostics.Stopwatch]::StartNew()
while(!$process.WaitForExit(1000)){
    if($timer.Elapsed.TotalSeconds -gt 600){$process.Kill($true);throw 'Publish outcome uncertain; inspect exact tag before retry'}
    if([int]$timer.Elapsed.TotalSeconds % 30 -eq 0){Write-Output 'Signed synthetic image publish running; raw output withheld'}
}
$out=$stdout.GetAwaiter().GetResult();$err=$stderr.GetAwaiter().GetResult()
if($process.ExitCode -ne 0){
    $codes=@([regex]::Matches($out+$err,'\b(?:NETSDK|MSB|CONTAINER|NU|CS)\d{3,5}\b')|ForEach-Object {$_.Value}|Sort-Object -Unique)
    $failure=[ordered]@{Status='PUBLISH_FAILED_OR_UNCERTAIN';Tag=$tag;ErrorCodes=$codes;TLS=([bool](($out+$err) -match 'SSL|TLS|connection.*reset'));HTTPStatusCandidates=@([regex]::Matches($out+$err,'\b(?:401|403|404|429|500|502|503)\b')|ForEach-Object {$_.Value}|Sort-Object -Unique);RawOutputWithheld=$true}
    [IO.File]::WriteAllText((Join-Path $ops 'failed.json'),($failure|ConvertTo-Json))
    [pscustomobject]$failure;throw 'Inspect tag; do not republish blindly'
}
$assemblies=@(Get-ChildItem -LiteralPath (Join-Path $ops 'build/bin') -Recurse -Filter DpAppFilesCompat.dll)
$hashes=@($assemblies|ForEach-Object {(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}|Sort-Object -Unique)
if($hashes.Count -ne 1){throw 'Published assembly source comparison unavailable'}
$receipt=[ordered]@{Status='PUBLISHED_REQUIRES_REGISTRY_VERIFICATION';Repository=$repository;Tag=$tag;SourceHash=$sourceHash;AssemblySha256=$hashes[0];Tool='DpAppFilesCompat';ProductionImageModified=$false}
$receiptPath=Join-Path $ops 'published.json'
[IO.File]::WriteAllText($receiptPath,($receipt|ConvertTo-Json))
[pscustomobject]@{Status=$receipt.Status;Repository=$repository;Tag=$tag;ReceiptPath=$receiptPath;AzureWrites=0}
