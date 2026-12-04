# Pure orchestration: caller supplies guarded reads and one write. No Azure calls on import.
function Write-UniNetStageEvent($Directory,[int]$Sequence,$Record) {
    $path=Join-Path $Directory ('{0:D3}.json' -f $Sequence)
    $bytes=[Text.Encoding]::UTF8.GetBytes(($Record|ConvertTo-Json -Depth 12))
    $stream=[IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
}
function Invoke-UniNetSecretStageOperation {
    param([string]$Directory,[string]$Group,[string[]]$SecretNames,
        [scriptblock]$Preflight,[scriptblock]$Recheck,[scriptblock]$Submit,[scriptblock]$Verify)
    # Fixed group directory is a lock, never an alternate run/version to evade a prior intent.
    [void][IO.Directory]::CreateDirectory($Directory)
    $sequence=0;$stage='PREFLIGHT';$mayWrite=$false
    $lock=Join-Path $Directory 'operation.lock'
    $stream=[IO.File]::Open($lock,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    $stream.Dispose()
    try {
        Write-UniNetStageEvent $Directory ($sequence++) @{stage=$stage;group=$Group;secretNames=$SecretNames;writeMayHaveBeenSubmitted=$false;timeUtc=[DateTime]::UtcNow.ToString('o')}
        & $Preflight | Out-Null
        $stage='FRESH_RECHECK'; & $Recheck | Out-Null
        $stage='WRITE_INTENT'
        Write-UniNetStageEvent $Directory ($sequence++) @{stage=$stage;group=$Group;secretNames=$SecretNames;writeMayHaveBeenSubmitted=$true;timeUtc=[DateTime]::UtcNow.ToString('o')}
        $mayWrite=$true;$stage='SUBMIT_ONCE'
        & $Submit | Out-Null
        $stage='VERIFY_PERSISTENCE_AND_RUNTIME'
        Write-UniNetStageEvent $Directory ($sequence++) @{stage=$stage;writeMayHaveBeenSubmitted=$true;timeUtc=[DateTime]::UtcNow.ToString('o')}
        & $Verify | Out-Null
        $stage='STAGED_VERIFIED_UNBOUND'
        Write-UniNetStageEvent $Directory ($sequence++) @{stage=$stage;secretNames=$SecretNames;writeMayHaveBeenSubmitted=$true;timeUtc=[DateTime]::UtcNow.ToString('o')}
        return [pscustomobject]@{status=$stage;group=$Group;secretNames=$SecretNames;runtimeBindingsChanged=$false}
    } catch {
        $record=@{status='STOP_RECONCILE_NO_REPLAY';stage=$stage;exceptionType=$_.Exception.GetType().Name;
            sourceLine=$_.InvocationInfo.ScriptLineNumber;writeMayHaveBeenSubmitted=$mayWrite;
            safeCategory=$(if($mayWrite){'WRITE_OR_POSTWRITE_RECONCILIATION_REQUIRED'}else{'PREWRITE_GUARD_FAILED'});
            rawErrorWithheld=$true;timeUtc=[DateTime]::UtcNow.ToString('o')}
        try{Write-UniNetStageEvent $Directory ($sequence++) $record}catch{}
        return [pscustomobject]$record
    }
}
