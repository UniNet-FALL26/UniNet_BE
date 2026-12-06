$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'secret-staging-recovery-core.ps1')
$root=Join-Path ([IO.Path]::GetTempPath()) ('uninet-stage-fixture-'+[Guid]::NewGuid().ToString('N'))
$passed=0
function Check($ok,$name){if(!$ok){throw ('FAIL '+$name)};$script:passed++;'PASS '+$name}
try {
    $script:writes=0
    $argsBase=@{Group='Gemini';SecretNames=@('synthetic-name');Preflight={};Recheck={};Submit={$script:writes++};Verify={}}
    $dir=Join-Path $root 'success'
    $r=Invoke-UniNetSecretStageOperation -Directory $dir @argsBase
    Check ($r.status -eq 'STAGED_VERIFIED_UNBOUND' -and $script:writes -eq 1) 'one successful write'
    $intent=Get-Content (Join-Path $dir '001.json') -Raw|ConvertFrom-Json
    Check ($intent.stage -eq 'WRITE_INTENT' -and $intent.writeMayHaveBeenSubmitted) 'durable intent precedes submit'
    $blocked=$false;try{Invoke-UniNetSecretStageOperation -Directory $dir @argsBase|Out-Null}catch{$blocked=$true}
    Check ($blocked -and $script:writes -eq 1) 'existing operation cannot replay'
    foreach($phase in @('Preflight','Recheck','Submit','Verify')){
        $a=$argsBase.Clone();$a[$phase]={throw 'SYNTHETIC_SECRET_NEVER_LOG'}
        $prior=$script:writes;$folder=Join-Path $root $phase
        $r=Invoke-UniNetSecretStageOperation -Directory $folder @a
        Check ($r.status -eq 'STOP_RECONCILE_NO_REPLAY') ($phase+' stops')
        Check ($r.writeMayHaveBeenSubmitted -eq ($phase -in @('Submit','Verify'))) ($phase+' certainty classification')
        Check (!(($r|ConvertTo-Json).Contains('SYNTHETIC_SECRET_NEVER_LOG'))) ($phase+' error redaction')
        Check ($script:writes -eq ($prior+$(if($phase -eq 'Verify'){1}else{0}))) ($phase+' no retry')
    }
    $a=$argsBase.Clone();$a.Submit={
        $priorIntent=Get-Content (Join-Path $root 'interrupted/001.json') -Raw|ConvertFrom-Json
        if($priorIntent.stage -ne 'WRITE_INTENT'){throw 'Missing intent'}
        throw [OperationCanceledException]::new('Synthetic interruption')
    }
    $r=Invoke-UniNetSecretStageOperation -Directory (Join-Path $root 'interrupted') @a
    Check ($r.writeMayHaveBeenSubmitted -and $r.exceptionType -eq 'OperationCanceledException') 'interruption remains uncertain'
    $content=(Get-ChildItem $root -Filter '*.json' -Recurse|ForEach-Object{Get-Content $_.FullName -Raw}) -join ''
    Check (!$content.Contains('SYNTHETIC_SECRET_NEVER_LOG')) 'all persisted events redact values'
    "TOTAL: $passed PASS; Azure calls 0"
} finally {
    $resolved=[IO.Path]::GetFullPath($root)
    if(!$resolved.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()),[StringComparison]::OrdinalIgnoreCase) -or (Split-Path $resolved -Leaf) -notlike 'uninet-stage-fixture-*'){throw 'Unsafe cleanup'}
    if(Test-Path $resolved){Remove-Item -LiteralPath $resolved -Recurse}
}
