[CmdletBinding()]
param([Parameter(Mandatory)][string]$RehearsalDll)
$ErrorActionPreference='Stop'
$root=Join-Path ([IO.Path]::GetTempPath()) ('uninet-dp-rehearsal-'+[Guid]::NewGuid().ToString('N'))
try{
    [void][IO.Directory]::CreateDirectory($root)
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetOwner($sid);$acl.SetAccessRuleProtection($true,$false)
    foreach($principal in @($sid,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($principal,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))}
    Set-Acl -LiteralPath $root -AclObject $acl
    foreach($phase in @('seed','verify')){
        $text=(& dotnet $RehearsalDll --phase $phase --root $root --windows-fixture true 2>&1|Out-String)
        if($LASTEXITCODE -ne 0){throw ('Synthetic process '+$phase+' failed; no raw output logged.')}
        $result=$text|ConvertFrom-Json
        if($result.Status -ne 'PASS' -or !$result.SyntheticOnly -or $result.ProductionDataUsed){throw 'Invalid fixture result.'}
        if($phase -eq 'verify' -and !$result.PersistedPayloadVerified){throw 'Cross-process Unprotect failed.'}
        [pscustomobject]@{Phase=$phase;Status='PASS';SeparateProcess=$true;LinuxSmbVerified=$false;ProductionDataUsed=$false}
    }
}finally{
    $resolved=[IO.Path]::GetFullPath($root);$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if(!$resolved.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $resolved) -notlike 'uninet-dp-rehearsal-*'){throw 'Unsafe synthetic cleanup target.'}
    if(Test-Path -LiteralPath $resolved){Remove-Item -LiteralPath $resolved -Recurse}
}
