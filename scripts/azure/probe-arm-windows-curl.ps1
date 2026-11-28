# Authenticated GET only; bearer token is passed through curl stdin in the existing helper.
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
try {
    $ctx=New-UniNetArmContext
    $ctx.Transport='WindowsCurl'
    $r=Get-UniNetApp $ctx
    $a=$r.Document
    Assert-UniNetWorkersOff $a
    [pscustomobject]@{transport='WindowsCurl';http=$r.Status;revision=$a.properties.latestReadyRevisionName;
        latest=$a.properties.latestRevisionName;provisioningState=$a.properties.provisioningState;
        secretNames=@($a.properties.configuration.secrets.name);workersOff=$true;azureWrites=0}|ConvertTo-Json -Depth 5
}catch{
    [pscustomobject]@{status='STOP';transport='WindowsCurl';exceptionType=$_.Exception.GetType().Name;rawErrorWithheld=$true;azureWrites=0}|ConvertTo-Json
    exit 1
}
