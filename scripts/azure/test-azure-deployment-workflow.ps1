# Runs the real deployment script in an isolated copy with an in-memory ARM transport.
# No Azure token, production config, network call or database is used.
$ErrorActionPreference='Stop'
$folder=Join-Path ([IO.Path]::GetTempPath()) ('uninet-arm-fixture-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($folder)
$realCommon=Join-Path $PSScriptRoot 'azure-deployment-common.ps1'
. $realCommon
$envs=@([pscustomobject]@{name='ConnectionStrings__UniNet';secretRef='neon'},[pscustomobject]@{name='Jwt__Key';secretRef='jwt'})
foreach($name in @('BackgroundWorkers__Enabled','GitHubSync__Enabled','GitHubSync__ManualEnqueueEnabled','GitHubSync__ScopedManual__Enabled','GitHubApp__Enabled','GitHubApp__ValidateDeployment','AssessorOnboarding__Enabled','VerificationWorker__Enabled')){
    $envs += [pscustomobject]@{name=$name;value='false'}
}
$global:UniNetArmFixture=@{
    Writes=0;FailPatch=$false;DriftSecret=$false
    Secrets=@([pscustomobject]@{name='neon';value='SYNTHETIC-NEON'},[pscustomobject]@{name='jwt';value='SYNTHETIC-JWT'},[pscustomobject]@{name='registry';value='SYNTHETIC-REGISTRY'})
    App=[pscustomobject]@{properties=[pscustomobject]@{provisioningState='Succeeded';latestRevisionName='fixture-current';latestReadyRevisionName='fixture-current';
        template=[pscustomobject]@{containers=@([pscustomobject]@{name='uninet-backend-api';image='fixture-image';env=$envs})};
        configuration=[pscustomobject]@{activeRevisionsMode='Single';secrets=@([pscustomobject]@{name='neon'},[pscustomobject]@{name='jwt'},[pscustomobject]@{name='registry'});
            registries=@([pscustomobject]@{server='docker.io';passwordSecretRef='registry'});ingress=[pscustomobject]@{fqdn='fixture.invalid';targetPort=10000}}}}
}
$fake=@'
. '__REAL_COMMON__'
function New-UniNetArmContext { return @{Token='SYNTHETIC-NOT-A-TOKEN'} }
function Get-UniNetApp($Context) { return [pscustomobject]@{Document=(Copy-UniNetObject $global:UniNetArmFixture.App);ETag=''} }
function Get-UniNetSecretValues($Context) { return @(Copy-UniNetObject $global:UniNetArmFixture.Secrets) }
function Invoke-WebRequest { param($Uri,[switch]$SkipHttpErrorCheck,$MaximumRedirection,$TimeoutSec) return [pscustomobject]@{StatusCode=200} }
function Invoke-UniNetArm {
 param($Context,$Method='GET',$Url,$Body,$ETag,[switch]$AllowWrite)
 if($Method -eq 'GET' -and $Url -match '/revisions/'){return [pscustomobject]@{Document=[pscustomobject]@{properties=[pscustomobject]@{active=$true;healthState='Healthy'}}}}
 if($Method -eq 'PATCH' -and $AllowWrite -and $Body.properties.configuration.secrets){
   $global:UniNetArmFixture.Writes++
   if($global:UniNetArmFixture.FailPatch){throw 'Synthetic unknown write outcome'}
   $global:UniNetArmFixture.Secrets=@(Copy-UniNetObject $Body.properties.configuration.secrets)
   $global:UniNetArmFixture.App.properties.configuration.secrets=@($global:UniNetArmFixture.Secrets|ForEach-Object{[pscustomobject]@{name=$_.name}})
   if($global:UniNetArmFixture.DriftSecret){($global:UniNetArmFixture.Secrets|Where-Object name -eq 'neon').value='SYNTHETIC-CHANGED'}
   return [pscustomobject]@{Status=200}
 }
 throw 'Unexpected fake ARM request; no network fallback exists.'
}
'@
$passed=0
function Check([bool]$Value,[string]$Name){if(!$Value){throw "FAIL: $Name"};$script:passed++;"PASS: $Name"}
try{
    [IO.File]::WriteAllText((Join-Path $folder 'azure-deployment-common.ps1'),$fake.Replace('__REAL_COMMON__',$realCommon.Replace("'","''")))
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'deploy-azure-env.ps1') -Destination $folder
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'azure-deployment-plan.ps1') -Destination $folder
    [IO.File]::WriteAllText((Join-Path $folder 'check-independent-integrations.ps1'),"[pscustomobject]@{Cloudinary='READ_ONLY_PING_PASS'}")
    [IO.File]::WriteAllText((Join-Path $folder '.env'),"Cloudinary__CloudName=synthetic-cloud"+[Environment]::NewLine+"Cloudinary__ApiKey=SYNTHETIC-API"+[Environment]::NewLine+"Cloudinary__ApiSecret=SYNTHETIC-SECRET")
    $argsForDeploy=@{Group='Cloudinary';StageSecretsOnly=$true;Apply=$true;ExpectedHealthyRevision='fixture-current';ExclusiveDeploymentConfirmed=$true;
        RepositoryRoot=$folder;MetadataDirectory=(Join-Path $folder 'metadata');Confirm=$false}
    $result=& (Join-Path $folder 'deploy-azure-env.ps1') @argsForDeploy
    Check ($result.Status -eq 'SECRETS_STAGED_BINDINGS_UNCHANGED' -and $global:UniNetArmFixture.Writes -eq 1 -and
        $global:UniNetArmFixture.App.properties.latestRevisionName -eq 'fixture-current' -and
        @($global:UniNetArmFixture.App.properties.template.containers[0].env|Where-Object name -Like 'Cloudinary*').Count -eq 0) 'Real script stages secrets without changing bindings or revision'
    $result=& (Join-Path $folder 'deploy-azure-env.ps1') @argsForDeploy
    Check ($result.Status -eq 'ALREADY_CONFIGURED' -and $global:UniNetArmFixture.Writes -eq 1) 'Real script reapply is a no-op'
    $stale=$argsForDeploy.Clone();$stale.ExpectedHealthyRevision='stale'
    $failed=$false;try{& (Join-Path $folder 'deploy-azure-env.ps1') @stale|Out-Null}catch{$failed=$true}
    Check ($failed -and $global:UniNetArmFixture.Writes -eq 1) 'Stale revision prevents every write'
    $binding=$argsForDeploy.Clone();$binding.StageSecretsOnly=$false
    $failed=$false;try{& (Join-Path $folder 'deploy-azure-env.ps1') @binding|Out-Null}catch{$failed=$true}
    Check ($failed -and $global:UniNetArmFixture.Writes -eq 1) 'No restart proof prevents binding rollout'
    $localCors=$binding.Clone();$localCors.Group='CorsLocalDevelopment'
    $failed=$false;try{& (Join-Path $folder 'deploy-azure-env.ps1') @localCors|Out-Null}catch{$failed=$true}
    Check ($failed -and $global:UniNetArmFixture.Writes -eq 1) 'Real local CORS script cannot write without restart proof'
    $global:UniNetArmFixture.FailPatch=$true
    $unknown=$argsForDeploy.Clone();$unknown.SecretVersion='other'
    $failed=$false;try{& (Join-Path $folder 'deploy-azure-env.ps1') @unknown|Out-Null}catch{$failed=$true}
    Check ($failed -and $global:UniNetArmFixture.Writes -eq 2) 'Unknown write outcome is not blindly retried or auto-rolled back'
    $global:UniNetArmFixture.FailPatch=$false;$global:UniNetArmFixture.DriftSecret=$true
    $failed=$false;try{& (Join-Path $folder 'deploy-azure-env.ps1') @unknown|Out-Null}catch{$failed=$true}
    Check ($failed -and $global:UniNetArmFixture.Writes -eq 3) 'Unexpected existing-secret mutation fails verification'
    "TOTAL: $passed PASS, 0 FAIL; isolated in-memory ARM only"
}finally{
    Remove-Variable UniNetArmFixture -Scope Global -ErrorAction SilentlyContinue
    $resolved=[IO.Path]::GetFullPath($folder);$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if(!$resolved.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $resolved) -notlike 'uninet-arm-fixture-*'){throw 'Unsafe fixture cleanup target.'}
    Remove-Item -LiteralPath $resolved -Recurse
}
