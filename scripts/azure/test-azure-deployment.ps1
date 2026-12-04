$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
. (Join-Path $PSScriptRoot 'azure-deployment-plan.ps1')
$passed=0
function Check([bool]$Condition,[string]$Label){if(!$Condition){throw "FAIL: $Label"};$script:passed++;"PASS: $Label"}
function Reject([scriptblock]$Action,[string]$Label){$failed=$false;try{& $Action|Out-Null}catch{$failed=$true};Check $failed $Label}
$envs=@(
    [pscustomobject]@{name='ConnectionStrings__UniNet';secretRef='keep-neon'},
    [pscustomobject]@{name='Jwt__Key';secretRef='keep-jwt'},
    [pscustomobject]@{name='Unrelated';value='keep-me'}
)
foreach($name in @('BackgroundWorkers__Enabled','GitHubSync__Enabled','GitHubSync__ManualEnqueueEnabled','GitHubSync__ScopedManual__Enabled','GitHubApp__Enabled','GitHubApp__ValidateDeployment','AssessorOnboarding__Enabled','VerificationWorker__Enabled')){
    $envs += [pscustomobject]@{name=$name;value='false'}
}
$app=[pscustomobject]@{properties=[pscustomobject]@{template=[pscustomobject]@{containers=@([pscustomobject]@{name='uninet-backend-api';image='fixture';env=$envs})};
    configuration=[pscustomobject]@{registries=@([pscustomobject]@{server='docker.io';passwordSecretRef='keep-registry'})};latestReadyRevisionName='fixture-current'}}
$secret='SYNTHETIC-FIXTURE-NOT-A-CREDENTIAL'
$local=@{Cloudinary__CloudName='fixture';Cloudinary__ApiKey=$secret;Cloudinary__ApiSecret=$secret}
$plan=New-UniNetGroupPlan -Group Cloudinary -App $app -LocalValues $local
Check ($plan.Ready -and $plan.Secrets.Count -eq 3 -and $plan.CanStageSecretsWithoutRestart) 'Cloudinary independent secret plan is Ready'
Check (($plan|ConvertTo-Json -Depth 12) -notmatch [regex]::Escape($secret)) 'Public plan does not contain credentials'
$merged=Merge-UniNetEnvironment $app.properties.template $plan.Bindings
Check (@($merged.containers[0].env|Where-Object {$_.name -eq 'Unrelated' -and $_.value -eq 'keep-me'}).Count -eq 1) 'Unrelated environment is preserved'
Check (@($app.properties.template.containers[0].env|Where-Object name -Like 'Cloudinary*').Count -eq 0) 'Planning does not mutate baseline object'
$after=Copy-UniNetObject $app;$after.properties.template=$merged
Assert-UniNetProtectedReferences $app $after;Assert-UniNetWorkersOff $after
Check $true 'Protected references and worker-off flags survive merge'
$changed=Copy-UniNetObject $app;$changed.properties.template.containers[0].env[0].secretRef='other'
Reject {Assert-UniNetProtectedReferences $app $changed} 'Neon/JWT reference drift rejected'
$changed=Copy-UniNetObject $app;($changed.properties.template.containers[0].env|Where-Object name -eq 'GitHubSync__Enabled').value='true'
Reject {Assert-UniNetWorkersOff $changed} 'Worker enablement fails preflight'
Reject {Invoke-UniNetArm -Context @{Token='SYNTHETIC'} -Method PATCH -Url 'https://management.azure.com/subscriptions/other/resourceGroups/other/providers/Microsoft.App/containerApps/other?api-version=2024-03-01' -AllowWrite} 'Cross-subscription ARM access rejected before transport'
Reject {Invoke-UniNetArm -Context @{Token='SYNTHETIC'} -Method PATCH -Url ($script:UniNetAppUrl+'?api-version=2024-03-01')} 'Unapproved ARM write rejected before transport'
$existing=@([pscustomobject]@{name='keep-neon';value=$secret},[pscustomobject]@{name='keep-jwt';value=$secret})
$secrets=Merge-UniNetSecretValues $existing $plan $local
Check ($secrets.Count -eq 5 -and $secrets[0].value -ceq $secret -and $secrets[1].value -ceq $secret) 'Existing secret values preserved in memory'
$again=Merge-UniNetSecretValues $secrets $plan $local
Check ($again.Count -eq $secrets.Count) 'Secret staging is idempotent'
$different=$local.Clone();$different.Cloudinary__ApiKey='different-synthetic'
Reject {Merge-UniNetSecretValues $secrets $plan $different} 'Existing versioned secret is never overwritten'
$cors=New-UniNetGroupPlan -Group Cors -App $app -LocalValues @{}
Check (!$cors.Ready) 'Unknown production origin does not become a guessed CORS policy'
Reject {New-UniNetGroupPlan -Group Cors -App $app -LocalValues @{} -FrontendOrigin 'https://*.example.test'} 'Wildcard CORS rejected'
$cors=New-UniNetGroupPlan -Group Cors -App $app -LocalValues @{} -FrontendOrigin 'https://fixture.example.test'
$corsApp=Copy-UniNetObject $app;$corsApp.properties.template=Merge-UniNetEnvironment $app.properties.template $cors.Bindings
$corsAgain=New-UniNetGroupPlan -Group Cors -App $corsApp -LocalValues @{} -FrontendOrigin 'https://fixture.example.test'
Check ($cors.Ready -and $corsAgain.Bindings.Count -eq 0) 'CORS merge is explicit and idempotent'
$targets=New-UniNetGroupPlan -Group ReturnTargets -App $app -LocalValues @{} -FrontendOrigin 'https://fixture.example.test' -OAuthReturnUrl 'https://different.example.test/github/callback' -AppReturnUrl 'https://fixture.example.test/github/callback'
Check (!$targets.Ready) 'Cross-origin return target is blocked'
Reject {Assert-UniNetRestartProof $null 'fixture-current'} 'Missing restart proof blocks revision replacement'
Reject {Assert-UniNetRestartProof ([pscustomobject]@{Verified=$true;BaselineRevision='stale';Kind='NoExistingProtectedValues'}) 'fixture-current'} 'Stale proof cannot authorize replacement'
$backup=Join-Path ([IO.Path]::GetTempPath()) ('uninet-metadata-'+[Guid]::NewGuid().ToString('N')+'.json')
try{
    $saved=New-UniNetMetadataBackup $app Cloudinary $backup
    Check (([IO.File]::ReadAllText($backup)) -notmatch [regex]::Escape($secret)) 'Rollback metadata contains no credential value'
}finally{if(Test-Path -LiteralPath $backup){Remove-Item -LiteralPath $backup}}
"TOTAL: $passed PASS, 0 FAIL (offline fixtures; no Azure or database writes)"
