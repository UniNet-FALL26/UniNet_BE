[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param(
    [Parameter(Mandatory)][ValidateSet('Cloudinary','Cors','CorsLocalDevelopment','ReturnTargets','Gemini','Payments','LiveKit')][string]$Group,
    [switch]$Apply,[switch]$StageSecretsOnly,[string]$ExpectedHealthyRevision,
    [switch]$ExclusiveDeploymentConfirmed,[switch]$AcceptSingleRevisionReplacement,
    [string]$ApprovedImageDigest,[string]$ApprovedBaselineImageDigest,[string]$RestartSafetyEvidencePath,
    [string]$SecretVersion='20261125',[string]$FrontendOrigin,[string]$OAuthReturnUrl,[string]$AppReturnUrl,
    [string]$PaymentReturnUrl,[string]$PaymentCancelUrl,
    [string]$RepositoryRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [string]$MetadataDirectory=(Join-Path $env:LOCALAPPDATA 'UniNetAzureDeployments')
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
. (Join-Path $PSScriptRoot 'azure-deployment-plan.ps1')
Import-UniNetEnvReaders
$context=New-UniNetArmContext
$response=Get-UniNetApp $context;$app=$response.Document
Assert-UniNetWorkersOff $app
if($app.properties.provisioningState -ne 'Succeeded' -or !$app.properties.latestReadyRevisionName -or
    $app.properties.latestRevisionName -ne $app.properties.latestReadyRevisionName){throw 'Fresh app revision preflight is not healthy/stable.'}
$baseline=[string]$app.properties.latestReadyRevisionName
$revision=(Invoke-UniNetArm -Context $context -Url ($script:UniNetAppUrl+'/revisions/'+$baseline+'?api-version=2024-03-01')).Document
if(!$revision.properties.active -or $revision.properties.healthState -ne 'Healthy'){throw 'Fresh revision is not active/Healthy.'}
$health=Invoke-WebRequest -Uri ('https://'+$app.properties.configuration.ingress.fqdn+'/health') -SkipHttpErrorCheck -MaximumRedirection 0 -TimeoutSec 20
if([int]$health.StatusCode -ne 200){throw 'Pre-deploy health is not HTTP 200.'}
$local=if($Group -in @('Cors','CorsLocalDevelopment','ReturnTargets')){@{}}else{(Read-LocalEnv (Join-Path $RepositoryRoot '.env')).Values}
$parameters=@{Group=$Group;App=$app;LocalValues=$local;SecretVersion=$SecretVersion;FrontendOrigin=$FrontendOrigin;
    OAuthReturnUrl=$OAuthReturnUrl;AppReturnUrl=$AppReturnUrl;PaymentReturnUrl=$PaymentReturnUrl;PaymentCancelUrl=$PaymentCancelUrl}
$plan=New-UniNetGroupPlan @parameters
$preview=[ordered]@{Mode='PREVIEW';Group=$Group;Target=$script:UniNetAppName;HealthyRevision=$baseline;Ready=$plan.Ready;Blockers=$plan.Blockers;
    StageSecretsOnly=$StageSecretsOnly.IsPresent;CanStageWithoutRestart=$plan.CanStageSecretsWithoutRestart;
    NewSecretNames=@($plan.Secrets|ForEach-Object{$_.SecretName});EnvironmentNames=@($plan.Bindings.Keys);
    RequiresApproval=$true;RequiresRestartSafetyProof=(!$StageSecretsOnly);ExistingCredentialsChanged=$false;WorkersChanged=$false;AzureWrites=$false}
if(!$Apply -or $WhatIfPreference){[pscustomobject]$preview;return}
if(!$plan.Ready){throw 'Group blocked; inspect preview without Apply. No remote write performed.'}
if(!$ExpectedHealthyRevision -or $ExpectedHealthyRevision -ne $baseline){throw 'ExpectedHealthyRevision must match fresh preflight; do not use a stale hardcoded revision.'}
if(!$ExclusiveDeploymentConfirmed){throw 'Confirm exclusive deployment window; metadata comparison without a resource ETag is not atomic CAS.'}
if($StageSecretsOnly -and !$plan.Secrets.Count){throw 'This group has no independently stageable secrets.'}
if(!$StageSecretsOnly){
    if(!$RestartSafetyEvidencePath){throw 'Global Data Protection restart safety proof required; no binding rollout performed.'}
    $proof=Get-Content -LiteralPath $RestartSafetyEvidencePath -Raw|ConvertFrom-Json
    Assert-UniNetRestartProof $proof $baseline
    if($app.properties.configuration.activeRevisionsMode -eq 'Single' -and !$AcceptSingleRevisionReplacement){throw 'Single revision replacement requires explicit acceptance; zero downtime is not promised.'}
    if($app.properties.configuration.activeRevisionsMode -ne 'Single'){throw 'Current apply implementation supports guarded Single mode only; no traffic mode is changed automatically.'}
    if($ApprovedImageDigest -notmatch '^docker\.io/trangtanduoc/uninet-api@sha256:[a-f0-9]{64}$'){throw 'An approved immutable UniNet image digest is required before a replacement revision.'}
    if($ApprovedBaselineImageDigest -notmatch '^docker\.io/trangtanduoc/uninet-api@sha256:[a-f0-9]{64}$'){throw 'An independently verified immutable baseline image digest is required for rollback.'}
}
if($Group -eq 'Cloudinary'){
    $provider=& (Join-Path $PSScriptRoot 'check-independent-integrations.ps1') -RepositoryRoot $RepositoryRoot
    if($provider.Cloudinary -ne 'READ_ONLY_PING_PASS'){throw 'Fresh Cloudinary read-only ping failed; no secrets written.'}
}
$existing=Get-UniNetSecretValues $context
$mergedSecrets=Merge-UniNetSecretValues $existing $plan $local
$newNames=@($mergedSecrets|Where-Object {$_.name -notin @($existing|ForEach-Object{$_.name})}|ForEach-Object{$_.name})
$bindings=[ordered]@{}
foreach($name in $plan.Bindings.Keys){
    $wanted=$plan.Bindings[$name];$current=@($app.properties.template.containers[0].env|Where-Object name -eq $name)
    if($current.Count -ne 1 -or ($wanted.secretRef -and $current[0].secretRef -ne $wanted.secretRef) -or
        (!$wanted.secretRef -and ($current[0].secretRef -or $current[0].value -cne $wanted.value))){$bindings[$name]=$wanted}
}
if(!$newNames.Count -and ($StageSecretsOnly -or !$bindings.Count)){
    [pscustomobject]@{Status='ALREADY_CONFIGURED';Group=$Group;HealthyRevision=$baseline;AzureWrites=$false};return
}
$fresh=Get-UniNetApp $context
Assert-UniNetWorkersOff $fresh.Document
if($fresh.Document.properties.latestReadyRevisionName -ne $baseline -or
    ($fresh.Document.properties.template|ConvertTo-Json -Depth 100 -Compress) -cne ($app.properties.template|ConvertTo-Json -Depth 100 -Compress) -or
    ($fresh.Document.properties.configuration|ConvertTo-Json -Depth 100 -Compress) -cne ($app.properties.configuration|ConvertTo-Json -Depth 100 -Compress)){
    throw 'App drift detected immediately before write.'
}
$path=Join-Path $MetadataDirectory ([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+$Group+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6)+'.json')
$backup=New-UniNetMetadataBackup $app $Group $path $ApprovedBaselineImageDigest
if(!$PSCmdlet.ShouldProcess($script:UniNetAppName,("Apply approved "+$Group+" configuration group"))){return}
if($newNames.Count){
    $body=@{properties=@{configuration=@{secrets=@($mergedSecrets)}}}
    $write=Invoke-UniNetArm -Context $context -Method PATCH -Url ($script:UniNetAppUrl+'?api-version=2024-03-01') -Body $body -ETag $fresh.ETag -AllowWrite
    # No blind write retry. Prove persisted content using a fresh semantic read.
    $after=Get-UniNetSecretValues $context
    foreach($old in $existing){
        $check=@($after|Where-Object name -eq $old.name)
        if($check.Count -ne 1 -or $check[0].value -cne $old.value -or $check[0].keyVaultUrl -cne $old.keyVaultUrl){throw 'Existing secret preservation check failed. Stop; do not automatically restore.'}
    }
    foreach($secret in $plan.Secrets){
        $check=@($after|Where-Object name -eq $secret.SecretName)
        if($check.Count -ne 1 -or $check[0].value -cne $local[$secret.SourceVariable]){throw 'New secret persistence unverified. Refresh state before retry.'}
    }
}
$current=Get-UniNetApp $context
Assert-UniNetWorkersOff $current.Document
Assert-UniNetProtectedReferences $app $current.Document
if($current.Document.properties.latestReadyRevisionName -ne $baseline -or $current.Document.properties.latestRevisionName -ne $baseline){
    throw 'Unexpected revision change during app-scoped secret staging; stop for inspection.'
}
if($StageSecretsOnly){
    $health=Invoke-WebRequest -Uri ('https://'+$app.properties.configuration.ingress.fqdn+'/health') -SkipHttpErrorCheck -TimeoutSec 20
    if([int]$health.StatusCode -ne 200){throw 'Post-stage health failed; no automatic rollback.'}
    [pscustomobject]@{Status='SECRETS_STAGED_BINDINGS_UNCHANGED';Group=$Group;HealthyRevision=$baseline;MetadataBackup=$path;
        NewSecrets=$newNames.Count;ExistingSecretsPreserved=$true;WorkersOff=$true;FeatureEnabled=$false};return
}
# Recheck after staging, before the independently gated revision write.
if(($current.Document.properties.template|ConvertTo-Json -Depth 100 -Compress) -cne ($app.properties.template|ConvertTo-Json -Depth 100 -Compress)){throw 'Template drift before binding.'}
$template=Merge-UniNetEnvironment $app.properties.template $bindings
$template.containers[0].image=$ApprovedImageDigest
$template.revisionSuffix=('cfg-'+$Group.ToLowerInvariant()+'-'+[DateTime]::UtcNow.ToString('MMddHHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,4))
$write=Invoke-UniNetArm -Context $context -Method PATCH -Url ($script:UniNetAppUrl+'?api-version=2024-03-01') -Body @{properties=@{template=$template}} -ETag $current.ETag -AllowWrite
$deadline=[DateTimeOffset]::UtcNow.AddMinutes(5);$verified=$false
while([DateTimeOffset]::UtcNow -lt $deadline){
    Start-Sleep -Seconds 3
    $state=(Get-UniNetApp $context).Document
    Assert-UniNetWorkersOff $state
    Assert-UniNetProtectedReferences $app $state
    if($state.properties.provisioningState -eq 'Failed'){throw 'Replacement failed; preserve metadata and assess explicit rollback.'}
    if($state.properties.latestRevisionName -ne $baseline -and $state.properties.latestRevisionName -eq $state.properties.latestReadyRevisionName){
        $next=(Invoke-UniNetArm -Context $context -Url ($script:UniNetAppUrl+'/revisions/'+$state.properties.latestReadyRevisionName+'?api-version=2024-03-01')).Document
        if($next.properties.healthState -eq 'Healthy' -and $next.properties.active){
            $health=Invoke-WebRequest -Uri ('https://'+$state.properties.configuration.ingress.fqdn+'/health') -SkipHttpErrorCheck -TimeoutSec 20
            if([int]$health.StatusCode -eq 200){$verified=$true;break}
        }
    }
}
if(!$verified){throw 'Deployment deadline exceeded; do not report success or retry writes. Inspect durable revision and use approved rollback.'}
foreach($name in $bindings.Keys){
    $actual=@($state.properties.template.containers[0].env|Where-Object name -eq $name);$wanted=$bindings[$name]
    if($actual.Count -ne 1 -or ($wanted.secretRef -and $actual[0].secretRef -cne $wanted.secretRef) -or
        (!$wanted.secretRef -and $actual[0].value -cne $wanted.value)){throw 'Healthy revision does not contain expected binding; stop for inspection.'}
}
[pscustomobject]@{Status='REVISION_HEALTH_VERIFIED';Group=$Group;PreviousHealthyRevision=$baseline;HealthyRevision=$state.properties.latestReadyRevisionName;
    MetadataBackup=$path;ExistingSecretsPreserved=$true;WorkersOff=$true;FeatureE2ETested=$false}
