[CmdletBinding()]
param([string]$ImageDigest,[ValidateSet('seed','verify')][string]$Phase='seed',[ValidatePattern('^[a-z0-9-]{1,60}$')][string]$RehearsalId='synthetic-20261126',[string]$OutputPath)
$ErrorActionPreference='Stop'
# Pure plan generator. No Azure token, credentials, network or Apply operation.
$plan=[ordered]@{Mode='PREPARATION_ONLY';StorageAccount='stuninetdp395259d2';Share='github-keyring';EnvironmentStorage='uninet-dp-smb';
    TestJob='uninet-dp-rehearsal';Environment='uninet-env';Uid=1654;Gid=1654;
    MountOptions='uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1';
    RequiresResourceCostApproval=$true;ProductionKeyTransfer=$false;ProductionAppUpdated=$false;
    ImageDigestSyntaxValid=($ImageDigest -match '^docker\.io/trangtanduoc/uninet-dp-rehearsal@sha256:[a-f0-9]{64}$');RegistryDigestVerified=$false}
if(!$ImageDigest){[pscustomobject]$plan;return}
if(!$plan.ImageDigestSyntaxValid){throw 'An approved immutable synthetic-tool image digest is required; no placeholder allowed.'}
$mountGuard=@'
set -eu
awk '$2 == "/mnt/uninet/github-keyring" && $3 == "cifs" { found=1 } END { exit !found }' /proc/mounts
printf '{"CifsMountVerified":true}\n'
exec dotnet DpPersistenceRehearsal.dll "$@"
'@
$template=@{location='southeastasia';properties=@{
    environmentId='/subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.App/managedEnvironments/uninet-env';
    configuration=@{triggerType='Manual';replicaTimeout=120;replicaRetryLimit=0;manualTriggerConfig=@{parallelism=1;replicaCompletionCount=1}};
    template=@{containers=@(@{name='synthetic-dp';image=$ImageDigest;resources=@{cpu=0.5;memory='1Gi'};
        command=@('sh');args=@('-c',$mountGuard,'uninet-synthetic-mount-guard','--phase',$Phase,'--root',('/mnt/uninet/github-keyring/rehearsal/'+$RehearsalId));
        volumeMounts=@(@{volumeName='dp-share';mountPath='/mnt/uninet/github-keyring'})});
        volumes=@(@{name='dp-share';storageType='AzureFile';storageName='uninet-dp-smb';mountOptions=$plan.MountOptions})}}}
if($OutputPath){$full=[IO.Path]::GetFullPath($OutputPath);if(Test-Path -LiteralPath $full){throw 'Do not overwrite a reviewed template.'};[void][IO.Directory]::CreateDirectory((Split-Path -Parent $full));[IO.File]::WriteAllText($full,($template|ConvertTo-Json -Depth 20))}
[pscustomobject]@{Plan=$plan;Template=$template;AzureWrites=0;TemplateApplied=$false}
