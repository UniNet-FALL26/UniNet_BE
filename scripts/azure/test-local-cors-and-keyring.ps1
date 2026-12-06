$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'probe-runtime-keyring.ps1')
. (Join-Path $PSScriptRoot 'azure-deployment-plan.ps1')
$passed=0
function Check([bool]$Value,[string]$Name){if(!$Value){throw "FAIL: $Name"};$script:passed++;"PASS: $Name"}
function Reject([scriptblock]$Action,[string]$Name){$failed=$false;try{& $Action|Out-Null}catch{$failed=$true};Check $failed $Name}
$envs=@([pscustomobject]@{name='GitHub__CallbackUrl';value='https://api.example.test/api/github/oauth/callback'},
    [pscustomobject]@{name='Unrelated';value='keep'})
$app=[pscustomobject]@{properties=[pscustomobject]@{template=[pscustomobject]@{containers=@([pscustomobject]@{env=$envs})}}}
$plan=New-UniNetGroupPlan -Group CorsLocalDevelopment -App $app -LocalValues @{}
Check ($plan.Ready -and $plan.Bindings.Count -eq 1 -and $plan.Bindings['Cors__Origins__0'].value -ceq 'http://localhost:8081' -and !$plan.Secrets.Count) 'Exact single CORS binding; no callbacks, secrets or workers in plan'
$merged=Merge-UniNetEnvironment $app.properties.template $plan.Bindings
Check (($merged.containers[0].env|Where-Object name -eq 'Unrelated').value -eq 'keep' -and @($app.properties.template.containers[0].env).Count -eq 2) 'Merge preserves unrelated data and baseline'
$after=Copy-UniNetObject $app;$after.properties.template=$merged
$noop=New-UniNetGroupPlan -Group CorsLocalDevelopment -App $after -LocalValues @{}
Check ($noop.Ready -and !$noop.Bindings.Count) 'Reapply same localhost binding is idempotent'
$conflict=Copy-UniNetObject $after;($conflict.properties.template.containers[0].env|Where-Object name -eq 'Cors__Origins__0').value='https://existing.example.test'
Check (!(New-UniNetGroupPlan -Group CorsLocalDevelopment -App $conflict -LocalValues @{}).Ready) 'Occupied index is not overwritten'
Reject {New-UniNetGroupPlan -Group CorsLocalDevelopment -App $app -LocalValues @{} -FrontendOrigin 'http://localhost:9999'} 'No extra development origin permitted'
Reject {New-UniNetGroupPlan -Group Cors -App $app -LocalValues @{} -FrontendOrigin 'http://localhost:8081'} 'Production HTTPS-origin contract unchanged'
Reject {Assert-UniNetRestartProof $null 'current'} 'Local CORS still requires real restart evidence'
$id=[Guid]::NewGuid().ToString('D')
$metadata=Convert-UniNetRingMetadata "UID|1654`nPATH|HOME|/home/app`nKEY|$id|yes|/home/app/.aspnet/DataProtection-Keys/key-$id.xml`nUNINET_METADATA_DONE`n"
Check ($metadata.Uid -eq 1654 -and $metadata.Keys.Count -eq 1 -and $metadata.Keys[0].Encrypted) 'Metadata parser accepts UID and key ID without key material'
Reject {Convert-UniNetRingMetadata "UID|1654`n<masterKey>DO-NOT-OUTPUT</masterKey>`nUNINET_METADATA_DONE"} 'Unexpected key material output is withheld'
Reject {Convert-UniNetRingMetadata 'UID|1654'} 'Truncated console output is not accepted'
$fixtureFolder=Join-Path ([IO.Path]::GetTempPath()) ('uninet-key-metadata-fixture-'+[Guid]::NewGuid().ToString('N'))
try{
    New-Item -ItemType Directory -Path $fixtureFolder|Out-Null
    [IO.File]::WriteAllText((Join-Path $fixtureFolder ('key-'+$id+'.xml')),('<key id="'+$id+'" version="1"></key>'))
    & docker image inspect postgres:16 --format '{{.Id}}' 2>$null|Out-Null
    if($LASTEXITCODE -ne 0){throw 'Existing fixture image missing; no network pull attempted.'}
    $probePath=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'inspect-runtime-keyring.sh')).Path
    $output=(& docker run --rm --network none --user 1654:1654 --entrypoint sh --mount ('type=bind,src='+$probePath+',dst=/probe.sh,readonly') --mount ('type=bind,src='+$fixtureFolder+',dst=/app/.aspnet/DataProtection-Keys,readonly') postgres:16 /probe.sh 2>$null|Out-String)
    if($LASTEXITCODE -ne 0){throw 'Isolated Linux metadata probe failed.'}
    $parsed=Convert-UniNetRingMetadata $output
    Check ($parsed.Uid -eq 1654 -and @($parsed.Keys|Where-Object {$_.Id.ToString('D') -eq $id}).Count -eq 1) 'Linux non-root read-only probe returns synthetic ID only, network disabled'
}finally{
    $resolved=[IO.Path]::GetFullPath($fixtureFolder);$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if(!$resolved.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $resolved) -notlike 'uninet-key-metadata-fixture-*'){throw 'Unsafe fixture cleanup target.'}
    if(Test-Path -LiteralPath $resolved){Remove-Item -LiteralPath $resolved -Recurse}
}
"TOTAL: $passed PASS, 0 FAIL; offline only"
