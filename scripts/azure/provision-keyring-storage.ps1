[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param(
    [switch]$Apply,[switch]$ApproveStorageCost,[switch]$ApproveProviderRegistration,[switch]$UseWindowsCurl,
    [string]$ExpectedHealthyRevision,
    [ValidatePattern('^[a-z0-9]{3,24}$')][string]$StorageName='stuninetdp395259d2',
    [string]$MetadataDirectory=(Join-Path $env:LOCALAPPDATA 'UniNetAzureDeployments')
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
$context=New-UniNetArmContext
if($UseWindowsCurl){$context.Transport='WindowsCurl'}
Write-Verbose 'READ production preflight'
$app=(Get-UniNetApp $context).Document;Assert-UniNetWorkersOff $app
function Assert-StoragePreflight {
    Write-Verbose 'READ production guard immediately before storage operation'
    $fresh=(Get-UniNetApp $context).Document
    Assert-UniNetWorkersOff $fresh;Assert-UniNetProtectedReferences $app $fresh
    if($fresh.properties.latestReadyRevisionName -ne $app.properties.latestReadyRevisionName -or
        $fresh.properties.latestRevisionName -ne $app.properties.latestRevisionName){throw 'Application drift before storage write.'}
}
$providerUrl='https://management.azure.com/subscriptions/'+$script:UniNetSubscription+'/providers/Microsoft.Storage'
Write-Verbose 'READ storage provider registration'
$provider=(Invoke-UniNetArm -Context $context -Url ($providerUrl+'?api-version=2021-04-01')).Document
$accountUrl='https://management.azure.com/subscriptions/'+$script:UniNetSubscription+'/resourceGroups/'+$script:UniNetResourceGroup+'/providers/Microsoft.Storage/storageAccounts/'+$StorageName
if(!$Apply -or $WhatIfPreference){
    [pscustomobject]@{Mode='STORAGE_PREVIEW';TargetGroup=$script:UniNetResourceGroup;ExpectedHealthyRevision=$app.properties.latestReadyRevisionName;
        StorageName=$StorageName;Location='southeastasia';Kind='StorageV2';Sku='Standard_LRS';Share='github-keyring';QuotaGiB=1;Protocol='SMB';Tier='Hot';
        ProviderRegistration=$provider.registrationState;RequiresCostApproval=$true;MountedToApp=$false;KeyMaterialCopied=$false;AzureWrites=$false};return
}
if(!$ApproveStorageCost -or !$ExpectedHealthyRevision -or $ExpectedHealthyRevision -ne $app.properties.latestReadyRevisionName -or
    $app.properties.latestReadyRevisionName -ne $app.properties.latestRevisionName){throw 'Fresh revision and explicit storage-cost approval required.'}
if($provider.registrationState -ne 'Registered' -and !$ApproveProviderRegistration){throw 'Microsoft.Storage registration requires separate explicit approval.'}
if(!$PSCmdlet.ShouldProcess($StorageName,'Provision approved Storage Account/share; no key-ring mount or application update')){return}
$backup=Join-Path $MetadataDirectory ('storage-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6)+'.json')
$receipt=New-UniNetMetadataBackup $app 'StorageProvision' $backup
if($provider.registrationState -ne 'Registered'){
    Assert-StoragePreflight
    $write=Invoke-UniNetArm -Context $context -Method POST -Url ($providerUrl+'/register?api-version=2021-04-01') -AllowWrite
    $until=[DateTimeOffset]::UtcNow.AddMinutes(5)
    do{
        Start-Sleep -Seconds 3;$provider=(Invoke-UniNetArm -Context $context -Url ($providerUrl+'?api-version=2021-04-01')).Document
    }while($provider.registrationState -ne 'Registered' -and [DateTimeOffset]::UtcNow -lt $until)
    if($provider.registrationState -ne 'Registered'){throw 'Provider registration not complete; no account create attempted.'}
}
$base='https://management.azure.com/subscriptions/'+$script:UniNetSubscription+'/resourceGroups/'+$script:UniNetResourceGroup
Write-Verbose 'READ resource group catalog'
$resources=(Invoke-UniNetArm -Context $context -Url ($base+'/resources?api-version=2021-04-01')).Document
$existing=@($resources.value|Where-Object {$_.type -eq 'Microsoft.Storage/storageAccounts' -and $_.name -eq $StorageName})
if($existing.Count){
    $account=(Invoke-UniNetArm -Context $context -Url ($accountUrl+'?api-version=2023-05-01')).Document
    if($account.location -ne 'southeastasia' -or $account.kind -ne 'StorageV2' -or $account.sku.name -ne 'Standard_LRS' -or $account.tags.'uninet-purpose' -ne 'github-keyring'){
        throw 'Existing storage is not owned/compatible with this approved plan. Do not reconfigure it.'
    }
}else{
    Write-Verbose 'READ name availability'
    $availability=(Invoke-UniNetArm -Context $context -Method POST -Url ($providerUrl+'/checkNameAvailability?api-version=2023-05-01') -Body @{name=$StorageName;type='Microsoft.Storage/storageAccounts'}).Document
    if(!$availability.nameAvailable){throw 'Storage name unavailable; no account created.'}
    $body=@{location='southeastasia';kind='StorageV2';sku=@{name='Standard_LRS'};tags=@{'uninet-purpose'='github-keyring'};
        properties=@{minimumTlsVersion='TLS1_2';supportsHttpsTrafficOnly=$true;allowBlobPublicAccess=$false;allowSharedKeyAccess=$true;publicNetworkAccess='Enabled'}}
    Assert-StoragePreflight
    Write-Verbose 'WRITE approved storage account (single attempt)'
    $write=Invoke-UniNetArm -Context $context -Method PUT -Url ($accountUrl+'?api-version=2023-05-01') -Body $body -AllowWrite
    $until=[DateTimeOffset]::UtcNow.AddMinutes(5)
    do{
        Start-Sleep -Seconds 3;$account=(Invoke-UniNetArm -Context $context -Url ($accountUrl+'?api-version=2023-05-01')).Document
    }while($account.properties.provisioningState -eq 'Creating' -and [DateTimeOffset]::UtcNow -lt $until)
    if($account.properties.provisioningState -ne 'Succeeded'){throw 'Storage create is not verified; inspect before retry. No auto-delete.'}
}
$sharesUrl=$accountUrl+'/fileServices/default/shares'
Write-Verbose 'READ classic file shares'
$shares=(Invoke-UniNetArm -Context $context -Url ($sharesUrl+'?api-version=2023-05-01')).Document
$share=@($shares.value|Where-Object name -eq 'github-keyring')
if(!$share.Count){
    Assert-StoragePreflight
    $write=Invoke-UniNetArm -Context $context -Method PUT -Url ($sharesUrl+'/github-keyring?api-version=2023-05-01') -Body @{properties=@{shareQuota=1;enabledProtocols='SMB';accessTier='Hot'}} -AllowWrite
}
$verified=(Invoke-UniNetArm -Context $context -Url ($sharesUrl+'/github-keyring?api-version=2023-05-01')).Document
if($verified.properties.shareQuota -ne 1 -or $verified.properties.enabledProtocols -ne 'SMB' -or $verified.properties.accessTier -ne 'Hot'){
    throw 'Share properties differ from approved plan. No automatic resize or tier changes.'
}
$after=(Get-UniNetApp $context).Document;Assert-UniNetWorkersOff $after;Assert-UniNetProtectedReferences $app $after
if($after.properties.latestRevisionName -ne $app.properties.latestRevisionName){throw 'Unexpected application revision drift; storage provision does not authorize an app rollout.'}
[pscustomobject]@{Status='STORAGE_PROVISION_VERIFIED';StorageName=$StorageName;Share='github-keyring';MountedToApp=$false;
    KeyMaterialCopied=$false;MetadataBackup=$backup;ApplicationConfigurationChanged=$false}
