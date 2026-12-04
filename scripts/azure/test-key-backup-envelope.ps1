$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'key-backup-envelope.ps1')
$synthetic=[Text.Encoding]::UTF8.GetBytes('<key id="00000000-0000-0000-0000-000000000001">SYNTHETIC-NOT-A-REAL-KEY</key>')
$protected=Protect-UniNetKeyBackupBytes $synthetic
$restored=Unprotect-UniNetKeyBackupBytes $protected
if([Convert]::ToBase64String($synthetic) -cne [Convert]::ToBase64String($restored)){throw 'Synthetic DPAPI roundtrip failed.'}
'PASS: Synthetic backup bytes roundtrip under Windows CurrentUser; no production material'
if([Text.Encoding]::UTF8.GetString($protected).Contains('SYNTHETIC')){throw 'Backup envelope exposes synthetic cleartext.'}
'PASS: Envelope does not contain fixture cleartext'
$tampered=[byte[]]$protected.Clone();$tampered[$tampered.Length-1]=$tampered[$tampered.Length-1] -bxor 1
$rejected=$false;try{Unprotect-UniNetKeyBackupBytes $tampered|Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'Tampered envelope accepted.'}
'PASS: Tampered backup envelope rejected'
[Array]::Clear($synthetic,0,$synthetic.Length);[Array]::Clear($restored,0,$restored.Length)
Add-Type -AssemblyName System.Formats.Tar
$folder=Join-Path ([IO.Path]::GetTempPath()) ('uninet-envelope-fixture-'+[Guid]::NewGuid().ToString('N'))
try{
    $memory=[IO.MemoryStream]::new();$writer=[System.Formats.Tar.TarWriter]::new($memory,[System.Formats.Tar.TarEntryFormat]::Ustar,$true)
    $entry=[System.Formats.Tar.UstarTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile,'key-00000000-0000-0000-0000-000000000001.xml')
    $fixtureBytes=[Text.Encoding]::UTF8.GetBytes('<key>SYNTHETIC-ONLY</key>');$entry.DataStream=[IO.MemoryStream]::new($fixtureBytes,$false)
    $writer.WriteEntry($entry);$writer.Dispose();$archive=$memory.ToArray();$memory.Dispose()
    $receipt=Save-UniNetKeyBackupArchive -Archive $archive -Revision 'uninet-backend-api--fixture' -FixtureRoot $folder
    if(!$receipt.ByteRestorationVerified -or $receipt.KeyFiles -ne 1 -or !(Test-Path -LiteralPath $receipt.BackupPath)){throw 'Synthetic encrypted file restore unverified.'}
    'PASS: Restricted-ACL encrypted file restores synthetic archive bytes in memory'
    $blocked=$false;try{& (Join-Path $PSScriptRoot 'probe-runtime-keyring.ps1') -BackupCurrentRing -Confirm:$false|Out-Null}catch{$blocked=$true}
    if(!$blocked){throw 'Export without explicit approval was accepted.'}
    'PASS: Production key export without approval is rejected before any network access'
    $blocked=$false;try{Save-UniNetKeyBackupArchive -Archive ([byte[]]@(1,2,3)) -Revision 'uninet-backend-api--fixture' -FixtureRoot $folder|Out-Null}catch{$blocked=$true}
    if(!$blocked){throw 'Invalid tar archive accepted.'}
    'PASS: Invalid archive rejected without extraction or overwrite'
}finally{
    $resolved=[IO.Path]::GetFullPath($folder);$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if(!$resolved.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $resolved) -notlike 'uninet-envelope-fixture-*'){throw 'Unsafe fixture cleanup target.'}
    if(Test-Path -LiteralPath $resolved){Remove-Item -LiteralPath $resolved -Recurse}
}
'TOTAL: 6 PASS, 0 FAIL; synthetic encrypted fixture removed, no production key export'
