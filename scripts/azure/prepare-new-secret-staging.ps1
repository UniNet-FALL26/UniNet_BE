[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Gemini','PayOS','GitHubOAuth','GitHubApp','AssessorBrevo','AssessorSmtp')][string]$Group,
    [switch]$Apply,[string]$ApprovedGroup,[string]$ExpectedHealthyRevision,
    [switch]$ExclusiveDeploymentConfirmed,[switch]$AcceptHistoricalDiagnosticGap
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
. (Join-Path $PSScriptRoot 'secret-staging-recovery-core.ps1')
Import-UniNetEnvReaders
$repo=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$JournalRoot=Join-Path $env:LOCALAPPDATA 'UniNetAzureDeployments/new-secret-staging-20261127r1'
$stage='ROOT_ENV';$ctx=$null
try {
    $root=(Read-LocalEnv (Join-Path $repo '.env')).Values
    $definitions=@{
        Gemini=,@('Gemini__ApiKey','Gemini__ApiKey','uninet-gemini-apikey-20261127r1')
        PayOS=@(@('PayOS__ClientId','PAYOS_CLIENT_ID','uninet-payos-clientid-20261127r1'),@('PayOS__ApiKey','PAYOS_API_KEY','uninet-payos-apikey-20261127r1'),@('PayOS__ChecksumKey','PAYOS_CHECKSUM_KEY','uninet-payos-checksumkey-20261127r1'))
        GitHubOAuth=@(@('GitHub__ClientId','GitHub__ClientId','uninet-github-clientid-20261127r1'),@('GitHub__ClientSecret','GitHub__ClientSecret','uninet-github-clientsecret-20261127r1'))
        GitHubApp=@(@('GitHubApp__ClientId','GitHubApp__ClientId','uninet-githubapp-clientid-20261127r1'),@('GitHubApp__ClientSecret','GitHubApp__ClientSecret','uninet-githubapp-clientsecret-20261127r1'),@('GitHubApp__WebhookSecret','GitHubApp__WebhookSecret','uninet-githubapp-webhooksecret-20261127r1'))
        AssessorBrevo=,@('AssessorOnboarding__Brevo__ApiKey','AssessorOnboarding__Brevo__ApiKey','uninet-assessor-brevo-apikey-20261127r1')
        AssessorSmtp=@(@('AssessorOnboarding__Smtp__Username','AssessorOnboarding__Smtp__Username','uninet-assessor-smtp-username-20261127r1'),@('AssessorOnboarding__Smtp__Password','AssessorOnboarding__Smtp__Password','uninet-assessor-smtp-password-20261127r1'))
    }
    $candidate=[Collections.Generic.List[object]]::new();$mapping=@()
    foreach($entry in $definitions[$Group]) {
        # Canonical PayOS takes precedence even if empty, matching application null-coalescing semantics.
        $source=if($root.ContainsKey($entry[0])){$entry[0]}else{$entry[1]}
        if([string]::IsNullOrWhiteSpace([string]$root[$source])){throw 'BLOCKED_MISSING_ROOT_ENV_CREDENTIAL'}
        $candidate.Add([pscustomobject]@{name=$entry[2];value=[string]$root[$source]})
        $mapping+=@{rootVariable=$source;environmentVariable=$entry[0];secretName=$entry[2]}
    }
    $stage='AUTH';$ctx=New-UniNetArmContext
    $state=@{}
    function Read-GuardedState {
        $app=(Get-UniNetApp $ctx).Document
        Assert-UniNetWorkersOff $app
        $revision=[string]$app.properties.latestReadyRevisionName
        if($app.properties.provisioningState -ne 'Succeeded' -or $app.properties.latestRevisionName -ne $revision){throw 'UNSTABLE_APP'}
        $revs=(Invoke-UniNetArm -Context $ctx -Url ($script:UniNetAppUrl+'/revisions?api-version=2024-03-01')).Document
        if($revs.nextLink){throw 'INCOMPLETE_REVISIONS'}
        $active=@($revs.value|Where-Object {$_.properties.active})
        if($active.Count -ne 1 -or $active[0].name -ne $revision -or $active[0].properties.healthState -ne 'Healthy'){throw 'UNEXPECTED_ACTIVE_REVISION'}
        $deployments=(Invoke-UniNetArm -Context $ctx -Url ('https://management.azure.com/subscriptions/'+$script:UniNetSubscription+'/resourceGroups/'+$script:UniNetResourceGroup+'/providers/Microsoft.Resources/deployments?api-version=2022-09-01')).Document
        if($deployments.nextLink -or @($deployments.value|Where-Object {$_.properties.provisioningState -notin @('Succeeded','Failed','Canceled')}).Count){throw 'COMPETING_OR_INCOMPLETE_DEPLOYMENTS'}
        $replicas=(Invoke-UniNetArm -Context $ctx -Url ($script:UniNetAppUrl+'/revisions/'+$revision+'/replicas?api-version=2024-03-01')).Document
        if($replicas.nextLink){throw 'INCOMPLETE_REPLICAS'}
        $health=Invoke-WebRequest -Uri ('https://'+$app.properties.configuration.ingress.fqdn+'/health') -SkipHttpErrorCheck -MaximumRedirection 0 -TimeoutSec 20
        if($health.StatusCode -ne 200){throw 'HEALTH_FAILED'}
        $config=Copy-UniNetObject $app.properties.configuration;$config.secrets=@()
        $stable=[ordered]@{template=$app.properties.template;configuration=$config;latest=$app.properties.latestRevisionName;ready=$revision;
            revisions=@($revs.value.name|Sort-Object);replicas=@($replicas.value|Sort-Object name|ForEach-Object {[ordered]@{name=$_.name;containers=@($_.properties.containers|Sort-Object name|ForEach-Object {[ordered]@{name=$_.name;ready=$_.ready;started=$_.started;restartCount=$_.restartCount}})}})}
        return @{app=$app;revisions=$revs;revision=$revision;stable=($stable|ConvertTo-Json -Depth 100 -Compress)}
    }
    $stage='PREFLIGHT';$baseline=Read-GuardedState
    foreach($s in $candidate){
        if(@($baseline.app.properties.configuration.secrets|Where-Object name -eq $s.name).Count){throw 'CANDIDATE_ALREADY_EXISTS_RECONCILE_NO_REPLAY'}
        if(($baseline.app.properties.configuration|ConvertTo-Json -Depth 100 -Compress).Contains($s.name)){throw 'CANDIDATE_REFERENCED'}
        foreach($rev in $baseline.revisions.value){if(($rev.properties.template|ConvertTo-Json -Depth 100 -Compress).Contains($s.name)){throw 'CANDIDATE_REFERENCED'} }
    }
    if(!$Apply){
        [pscustomobject]@{status='PREVIEW_PREFLIGHT_PASS';group=$Group;revision=$baseline.revision;mapping=$mapping;expectedPatchCount=1;newSecrets=$candidate.Count;bindings=0;featureActivation=$false;approvalRequired=$true;historicalDiagnosticGapAcceptanceRequired=$true;azureWrites=0}|ConvertTo-Json -Depth 8
        return
    }
    if($ApprovedGroup -cne $Group -or !$ExpectedHealthyRevision -or $ExpectedHealthyRevision -cne $baseline.revision -or !$ExclusiveDeploymentConfirmed -or !$AcceptHistoricalDiagnosticGap){throw 'EXPLICIT_GROUP_RECOVERY_APPROVAL_REQUIRED'}
    # No Cloudinary replay route, arbitrary version or alternate root-credential source exists.
    $directory=Join-Path $JournalRoot $Group
    $preflight={
        $state.old=@(Get-UniNetSecretValues $ctx)
        foreach($s in $candidate){if(@($state.old|Where-Object name -eq $s.name).Count){throw 'CANDIDATE_EXISTS'}}
        $state.merged=@($state.old)+@($candidate.ToArray())
    }
    $recheck={
        $fresh=Read-GuardedState
        if($fresh.stable -cne $baseline.stable){throw 'PRODUCTION_DRIFT'}
        $now=@(Get-UniNetSecretValues $ctx)
        if(($now|Sort-Object name|ConvertTo-Json -Depth 100 -Compress) -cne ($state.old|Sort-Object name|ConvertTo-Json -Depth 100 -Compress)){throw 'SECRET_DRIFT'}
    }
    $submit={Invoke-UniNetArm -Context $ctx -Method PATCH -Url ($script:UniNetAppUrl+'?api-version=2024-03-01') -AllowWrite -Body @{properties=@{configuration=@{secrets=$state.merged}}}|Out-Null}
    $verify={
        $after=@(Get-UniNetSecretValues $ctx)
        if(($after|Sort-Object name|ConvertTo-Json -Depth 100 -Compress) -cne ($state.merged|Sort-Object name|ConvertTo-Json -Depth 100 -Compress)){throw 'SECRET_PRESERVATION_OR_PERSISTENCE_UNVERIFIED'}
        $fresh=Read-GuardedState
        if($fresh.stable -cne $baseline.stable){throw 'POST_WRITE_RUNTIME_DRIFT'}
    }
    Invoke-UniNetSecretStageOperation -Directory $directory -Group $Group -SecretNames @($candidate.name) -Preflight $preflight -Recheck $recheck -Submit $submit -Verify $verify|ConvertTo-Json -Depth 8
} catch {
    [pscustomobject]@{status='STOP';stage=$stage;exceptionType=$_.Exception.GetType().Name;sourceLine=$_.InvocationInfo.ScriptLineNumber;rawErrorWithheld=$true;automaticRetry=$false}|ConvertTo-Json
    exit 1
}
