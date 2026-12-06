# Local receiver only; no Azure access, export or deployment. Dot-sourcing performs no IO.
# Call only with approved key-backup bytes in memory, NEVER CLI arguments or pipeline logging.
function Protect-UniNetKeyBackupBytes {
    param([Parameter(Mandatory)][byte[]]$Bytes)
    if(!$IsWindows){throw 'This envelope requires Windows CurrentUser DPAPI.'}
    $entropy=[Text.Encoding]::UTF8.GetBytes('UniNet.AzureRuntimeKeyBackup.v1')
    return ,[Security.Cryptography.ProtectedData]::Protect($Bytes,$entropy,[Security.Cryptography.DataProtectionScope]::CurrentUser)
}
function Unprotect-UniNetKeyBackupBytes {
    param([Parameter(Mandatory)][byte[]]$Envelope)
    if(!$IsWindows){throw 'This envelope requires the original Windows user profile.'}
    # PRIVATE sensitive return bytes: caller must assign, compare in RAM and clear; never print.
    $entropy=[Text.Encoding]::UTF8.GetBytes('UniNet.AzureRuntimeKeyBackup.v1')
    return ,[Security.Cryptography.ProtectedData]::Unprotect($Envelope,$entropy,[Security.Cryptography.DataProtectionScope]::CurrentUser)
}
function Save-UniNetKeyBackupArchive {
    param([Parameter(Mandatory)][byte[]]$Archive,[Parameter(Mandatory)][string]$Revision,[string]$FixtureRoot)
    if(!$IsWindows -or $Revision -notmatch '^uninet-backend-api--[a-z0-9-]+$'){throw 'Unsupported backup host/revision.'}
    if(!$Archive.Length -or $Archive.Length -gt 49152){throw 'Backup archive outside reviewed size cap.'}
    Add-Type -AssemblyName System.Formats.Tar
    $stream=[IO.MemoryStream]::new($Archive,$false);$reader=[System.Formats.Tar.TarReader]::new($stream)
    $names=[Collections.Generic.HashSet[string]]::new();$keyCount=0
    try{
        while($entry=$reader.GetNextEntry()){
            if($entry.EntryType.ToString() -notin @('RegularFile','V7RegularFile') -or
                $entry.Name -notmatch '^(key-[0-9a-fA-F-]{36}|revocation-[A-Za-z0-9-]+)\.xml$' -or
                !$names.Add($entry.Name) -or $entry.Length -le 0 -or $entry.Length -gt 16384 -or $names.Count -gt 20){throw 'Unexpected archive entry; no extraction performed.'}
            if($entry.Name.StartsWith('key-')){$keyCount++}
        }
    }finally{$reader.Dispose();$stream.Dispose()}
    if($keyCount -ne 1){throw 'Key count drift; no backup created.'}
    $folder=[IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'UniNetAzureKeyBackups'))
    if($FixtureRoot){
        $fixture=[IO.Path]::GetFullPath($FixtureRoot);$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
        if(!$fixture.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $fixture) -notlike 'uninet-envelope-fixture-*'){throw 'Only an owned synthetic temporary fixture directory may override receiver destination.'}
        $folder=$fixture
    }
    $walk=[IO.DirectoryInfo]::new($folder)
    while($walk){if($walk.Exists -and ($walk.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Reparse-point backup path rejected.'};$walk=$walk.Parent}
    [void][IO.Directory]::CreateDirectory($folder)
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetOwner($sid);$acl.SetAccessRuleProtection($true,$false)
    foreach($principal in @($sid,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){
        $rule=[Security.AccessControl.FileSystemAccessRule]::new($principal,'FullControl','ContainerInherit,ObjectInherit','None','Allow');$acl.AddAccessRule($rule)
    }
    Set-Acl -LiteralPath $folder -AclObject $acl
    $confirmed=Get-Acl -LiteralPath $folder
    if(!$confirmed.AreAccessRulesProtected){throw 'Private backup ACL unverified.'}
    $actual=@($confirmed.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
    if($actual.Count -ne 2 -or @($actual|Where-Object {$_.IdentityReference.Value -notin @($sid.Value,'S-1-5-18') -or $_.AccessControlType -ne 'Allow'}).Count){throw 'Unexpected backup ACL.'}
    $envelope=Protect-UniNetKeyBackupBytes $Archive
    $file=Join-Path $folder ($Revision+'-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmss')+'-'+[Guid]::NewGuid().ToString('N')+'.dpapi')
    $handle=[IO.FileStream]::new($file,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$handle.Write($envelope,0,$envelope.Length);$handle.Flush($true)}finally{$handle.Dispose()}
    $restored=Unprotect-UniNetKeyBackupBytes ([IO.File]::ReadAllBytes($file))
    try{
        $difference=$restored.Length -bxor $Archive.Length
        if($restored.Length -eq $Archive.Length){for($i=0;$i -lt $Archive.Length;$i++){$difference=$difference -bor ($restored[$i] -bxor $Archive[$i])}}
        if($difference){throw 'Backup restore byte verification failed; stop for inspection.'}
    }finally{[Array]::Clear($restored,0,$restored.Length)}
    [pscustomobject]@{BackupPath=$file;EncryptedFileSha256=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash;
        KeyFiles=$keyCount;Files=$names.Count;ByteRestorationVerified=$true;Protection='WindowsCurrentUserDPAPI';RestartSafetyVerified=$false}
}
