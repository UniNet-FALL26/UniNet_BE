[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param(
    [Parameter(Mandatory)][string]$MetadataBackup,
    [switch]$Apply,[string]$ExpectedHealthyRevision,
    [switch]$ExclusiveDeploymentConfirmed,[switch]$AcceptSingleRevisionReplacement,
    [string]$RestartSafetyEvidencePath
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
. (Join-Path $PSScriptRoot 'azure-deployment-plan.ps1')
$backup=Get-Content -LiteralPath $MetadataBackup -Raw|ConvertFrom-Json
if($backup.SubscriptionId -ne $script:UniNetSubscription -or $backup.ResourceGroup -ne $script:UniNetResourceGroup -or $backup.App -ne $script:UniNetAppName){throw 'Rollback target mismatch.'}
$context=New-UniNetArmContext;$current=Get-UniNetApp $context;$app=$current.Document
Assert-UniNetWorkersOff $app
$baseline=(Invoke-UniNetArm -Context $context -Url ($script:UniNetAppUrl+'/revisions/'+[Uri]::EscapeDataString($backup.BaselineRevision)+'?api-version=2024-03-01')).Document
if(!$Apply -or $WhatIfPreference){
    [pscustomobject]@{Mode='ROLLBACK_PREVIEW';CurrentHealthyRevision=$app.properties.latestReadyRevisionName;RestoreFromRevision=$backup.BaselineRevision;
        CreatesReplacementRevision=$true;RestoresDatabase=$false;RewritesSecrets=$false;RequiresRestartSafetyProof=$true};return
}
if(!$ExclusiveDeploymentConfirmed -or !$AcceptSingleRevisionReplacement -or $app.properties.configuration.activeRevisionsMode -ne 'Single' -or
    $ExpectedHealthyRevision -ne $app.properties.latestReadyRevisionName){throw 'Rollback requires fresh expected healthy revision and explicit exclusive Single-mode replacement approval.'}
if(!$RestartSafetyEvidencePath){throw 'No restart-safety evidence provided.'}
Assert-UniNetRestartProof (Get-Content -LiteralPath $RestartSafetyEvidencePath -Raw|ConvertFrom-Json) $app.properties.latestReadyRevisionName
if($backup.ApprovedBaselineImageDigest -notmatch '^docker\.io/trangtanduoc/uninet-api@sha256:[a-f0-9]{64}$'){throw 'Verified baseline digest missing; do not guess the contents of old tag 1.0.'}
$template=Copy-UniNetObject $baseline.properties.template
$template.containers[0].image=$backup.ApprovedBaselineImageDigest
$template.revisionSuffix='rollback-'+[DateTime]::UtcNow.ToString('MMddHHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,4)
$hypothetical=Copy-UniNetObject $app;$hypothetical.properties.template=$template
Assert-UniNetWorkersOff $hypothetical
Assert-UniNetProtectedReferences $app $hypothetical
$fresh=Get-UniNetApp $context
if(($fresh.Document.properties.template|ConvertTo-Json -Depth 100 -Compress) -cne ($app.properties.template|ConvertTo-Json -Depth 100 -Compress)){throw 'App drift before rollback.'}
if(!$PSCmdlet.ShouldProcess($script:UniNetAppName,'Create approved rollback replacement revision')){return}
$write=Invoke-UniNetArm -Context $context -Method PATCH -Url ($script:UniNetAppUrl+'?api-version=2024-03-01') -Body @{properties=@{template=$template}} -ETag $fresh.ETag -AllowWrite
$deadline=[DateTimeOffset]::UtcNow.AddMinutes(5)
while([DateTimeOffset]::UtcNow -lt $deadline){
    Start-Sleep -Seconds 3;$state=(Get-UniNetApp $context).Document
    Assert-UniNetWorkersOff $state;Assert-UniNetProtectedReferences $app $state
    if($state.properties.provisioningState -eq 'Failed'){throw 'Rollback replacement failed; no automatic retry.'}
    if($state.properties.latestRevisionName -eq ($script:UniNetAppName+'--'+$template.revisionSuffix) -and $state.properties.latestRevisionName -eq $state.properties.latestReadyRevisionName){
        $revision=(Invoke-UniNetArm -Context $context -Url ($script:UniNetAppUrl+'/revisions/'+$state.properties.latestReadyRevisionName+'?api-version=2024-03-01')).Document
        $health=Invoke-WebRequest -Uri ('https://'+$state.properties.configuration.ingress.fqdn+'/health') -SkipHttpErrorCheck -TimeoutSec 20
        if($revision.properties.healthState -eq 'Healthy' -and $revision.properties.active -and [int]$health.StatusCode -eq 200){
            [pscustomobject]@{Status='ROLLBACK_HEALTH_VERIFIED';HealthyRevision=$state.properties.latestReadyRevisionName;DatabaseModified=$false;SecretsRewritten=$false};return
        }
    }
}
throw 'Rollback deadline exceeded; inspect durable status before any next action.'
