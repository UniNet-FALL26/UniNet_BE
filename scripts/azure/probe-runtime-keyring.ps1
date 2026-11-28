[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param([string]$InventoryDll,[switch]$BackupCurrentRing,[switch]$ApproveKeyMaterialExport,[string]$ExpectedHealthyRevision,[string]$ExpectedRingListingHash)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')

function Convert-UniNetRingMetadata([string]$Text){
    $uid=$null;$gid=$null;$keys=[Collections.Generic.List[object]]::new();$paths=[ordered]@{};$invalid=0;$entries=[Collections.Generic.List[string]]::new();$revocations=0
    foreach($line in ($Text -split '\r?\n')){
        if(!$line){continue}
        if($line -match '^UID\|(\d+)$'){$uid=[int]$Matches[1];continue}
        if($line -match '^GID\|(\d+)$'){$gid=[int]$Matches[1];continue}
        if($line -match '^PATH\|(HOME|XDG_DATA_HOME|GitHub__KeyRingPath|AssessorOnboarding__KeyRingPath)\|(/[^\x00-\x1f|]{0,1023})$'){
            $paths[$Matches[1]]=$Matches[2];continue
        }
        if($line -match '^KEY\|([0-9a-fA-F-]{36})\|(yes|no)\|(/[^\x00-\x1f|]{1,2047})$'){
            $id=[Guid]::Empty
            if(![Guid]::TryParseExact($Matches[1],'D',[ref]$id)){throw 'Invalid key metadata ID.'}
            $keys.Add([pscustomobject]@{Id=$id;Encrypted=($Matches[2] -eq 'yes');Path=$Matches[3]});continue
        }
        if($line -eq 'INVALID_KEY_METADATA'){$invalid++;continue}
        if($line.StartsWith('RING_FILE|')){
            if($line -notmatch '^RING_FILE\|(key-[0-9a-fA-F-]{36}|revocation-[A-Za-z0-9-]+)\.xml\|([1-9][0-9]{0,4})\|[0-9]+\.[0-9]+\|f$'){throw 'Unexpected ring entry metadata; backup must stop.'}
            $entries.Add($line);if($line.StartsWith('RING_FILE|revocation-')){$revocations++};continue
        }
        if($line -in @('SEARCH|CANDIDATES_ONLY_NOT_PROVIDER_PROOF','UNINET_METADATA_DONE')){continue}
        throw 'Unexpected console output withheld; no raw output is logged.'
    }
    if($null -eq $uid -or $Text -notmatch '(?m)^UNINET_METADATA_DONE\r?$'){throw 'Incomplete metadata probe.'}
    # PRIVATE object: callers render only counts/paths, not raw key IDs.
    $listingHash=if($entries.Count){[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes((@($entries|Sort-Object) -join "`n"))))}else{$null}
    [pscustomobject]@{Uid=$uid;Gid=$gid;Paths=$paths;Keys=@($keys);Invalid=$invalid;RingEntryCount=$entries.Count;RevocationFiles=$revocations;RingListingHash=$listingHash}
}
if($MyInvocation.InvocationName -eq '.'){return}
if($BackupCurrentRing){
    if(!$ApproveKeyMaterialExport -or !$IsWindows){throw 'Explicit key export approval and Windows protected receiver required.'}
    if(!$ExpectedHealthyRevision){throw 'Backup approval must pin the freshly reviewed healthy revision.'}
    if($ExpectedRingListingHash -notmatch '^[0-9A-Fa-f]{64}$'){throw 'Fresh verified ring listing hash required for backup.'}
    if($InventoryDll){throw 'Backup and database inventory are separate operations.'}
    if(!$PSCmdlet.ShouldProcess($script:UniNetAppName,'Export one current ring into private local DPAPI backup; no restart')){return}
    . (Join-Path $PSScriptRoot 'key-backup-envelope.ps1')
}

$stage='FRESH_PREFLIGHT';$socket=$null;$deadline=$null
try{
    $context=New-UniNetArmContext;$app=(Get-UniNetApp $context).Document;Assert-UniNetWorkersOff $app
    $revision=[string]$app.properties.latestReadyRevisionName
    if(!$revision -or $revision -ne $app.properties.latestRevisionName -or $app.properties.provisioningState -ne 'Succeeded'){throw 'App not stable.'}
    if($BackupCurrentRing -and $revision -cne $ExpectedHealthyRevision){throw 'Backup revision differs from approved baseline.'}
    $revisionState=(Invoke-UniNetArm -Context $context -Url ($script:UniNetAppUrl+'/revisions/'+$revision+'?api-version=2024-03-01')).Document
    if(!$revisionState.properties.active -or $revisionState.properties.healthState -ne 'Healthy'){throw 'Approved revision is not active/Healthy.'}
    $replicas=@((Invoke-UniNetArm -Context $context -Url ($script:UniNetAppUrl+'/revisions/'+$revision+'/replicas?api-version=2024-03-01')).Document.value)
    if($replicas.Count -ne 1){throw 'Review every replica separately; probe currently supports one replica only.'}
    $replica=$replicas[0];$container=@($replica.properties.containers|Where-Object name -eq $script:UniNetAppName)
    if($container.Count -ne 1 -or !$container[0].ready){throw 'Expected ready container missing.'}
    $endpoint=[Uri]$container[0].logStreamEndpoint
    if($endpoint.Scheme -ne 'https' -or $endpoint.Host -ne 'southeastasia.azurecontainerapps.dev' -or $endpoint.UserInfo){throw 'Unexpected regional console host.'}
    $stage='CONSOLE_TOKEN'
    # Explicit JSON body avoids the observed empty-POST transport reset. Token stays in RAM.
    $token=(Invoke-UniNetArm -Context $context -Method POST -Url ($script:UniNetAppUrl+'/getAuthToken?api-version=2024-03-01') -Body @{}).Document.properties.token
    if(!$token){throw 'Console token unavailable.'}
    $shellName=if($BackupCurrentRing){'export-runtime-keyring.sh'}else{'inspect-runtime-keyring.sh'}
    $shell=(Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot $shellName)).Replace("`r`n","`n")
    if($BackupCurrentRing){$shell="expected_listing='"+$ExpectedRingListingHash.ToLowerInvariant()+"'`n"+$shell}
    # Use the standard console shell and send the fixed read-only script on stdin.
    # Avoid embedding a long multiline executable/arguments string in the proxy URL.
    $command='sh'
    $path='/subscriptions/'+$script:UniNetSubscription+'/resourceGroups/'+$script:UniNetResourceGroup+'/containerApps/'+$script:UniNetAppName+
        '/revisions/'+$revision+'/replicas/'+$replica.name+'/containers/'+$script:UniNetAppName+'/exec?command='+[Uri]::EscapeDataString($command)
    $stage='WEBSOCKET_CONNECT';$socket=[Net.WebSockets.ClientWebSocket]::new()
    $socket.Options.SetRequestHeader('Authorization','Bearer '+$token)
    $deadline=[Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(35))
    [void]$socket.ConnectAsync([Uri]('wss://'+$endpoint.Host+$path),$deadline.Token).GetAwaiter().GetResult()
    $bootstrap=[byte[]](@(0,0)+[Text.Encoding]::UTF8.GetBytes("stty -echo 2>/dev/null; PS1=; PS2=; printf '\125NINET_METADATA_BEGIN\n'`n"))
    [void]$socket.SendAsync([ArraySegment[byte]]::new($bootstrap),[Net.WebSockets.WebSocketMessageType]::Binary,$true,$deadline.Token).GetAwaiter().GetResult()
    $scriptSent=$false
    $stage='READ_METADATA';$buffer=[byte[]]::new(8192);$output=[Text.StringBuilder]::new()
    while($socket.State -eq [Net.WebSockets.WebSocketState]::Open){
        $message=[IO.MemoryStream]::new()
        try{
            do{
                $received=$socket.ReceiveAsync([ArraySegment[byte]]::new($buffer),$deadline.Token).GetAwaiter().GetResult()
                if($received.MessageType -eq [Net.WebSockets.WebSocketMessageType]::Close){break}
                $message.Write($buffer,0,$received.Count)
                if($message.Length -gt 65536){throw 'Console output exceeds metadata cap.'}
            }while(!$received.EndOfMessage)
            if($received.MessageType -eq [Net.WebSockets.WebSocketMessageType]::Close){break}
            $bytes=$message.ToArray()
            if($bytes.Length -ge 2 -and $bytes[0] -eq 0 -and $bytes[1] -eq 1){
                [void]$output.Append([Text.Encoding]::UTF8.GetString($bytes,2,$bytes.Length-2))
            }elseif($bytes.Length -gt 0 -and $bytes[0] -eq 2){throw 'Console proxy rejected execution; response withheld.'}
            if($output.Length -gt 65536){throw 'Console output exceeds metadata cap.'}
            if(!$scriptSent -and $output.ToString().Contains('UNINET_METADATA_BEGIN')){
                [void]$output.Clear()
                $payload=[byte[]](@(0,0)+[Text.Encoding]::UTF8.GetBytes($shell+"`nexit`n"))
                [void]$socket.SendAsync([ArraySegment[byte]]::new($payload),[Net.WebSockets.WebSocketMessageType]::Binary,$true,$deadline.Token).GetAwaiter().GetResult()
                $scriptSent=$true
            }
            if($output.ToString().Contains('UNINET_METADATA_DONE')){break}
        }finally{$message.Dispose()}
    }
    $stage='VERIFY_BASELINE';$after=(Get-UniNetApp $context).Document
    Assert-UniNetWorkersOff $after;Assert-UniNetProtectedReferences $app $after
    if($after.properties.latestReadyRevisionName -ne $revision -or $after.properties.latestRevisionName -ne $revision){throw 'Revision changed during probe.'}
    if(($app.properties.template|ConvertTo-Json -Depth 100 -Compress) -cne ($after.properties.template|ConvertTo-Json -Depth 100 -Compress) -or
        ($app.properties.configuration|ConvertTo-Json -Depth 100 -Compress) -cne ($after.properties.configuration|ConvertTo-Json -Depth 100 -Compress)){throw 'App configuration changed during probe; stop.'}
    if($BackupCurrentRing){
        $stage='PROTECT_BACKUP'
        $match=[regex]::Match($output.ToString(),'\ABACKUP_BEGIN\r?\n(?<data>[A-Za-z0-9+/=\r\n]+)BACKUP_END\r?\nUNINET_METADATA_DONE\r?\n?\z')
        if(!$match.Success){throw 'Unexpected backup transport frame; content withheld.'}
        $archive=[Convert]::FromBase64String($match.Groups['data'].Value)
        try{$receipt=Save-UniNetKeyBackupArchive -Archive $archive -Revision $revision}
        finally{[Array]::Clear($archive,0,$archive.Length);[void]$output.Clear();$match=$null}
        [pscustomobject]@{Status='CURRENT_RING_BACKED_UP';Revision=$revision;Receipt=$receipt;AzureConfigurationWrites=0;ProductionRecordsDecrypted=$false;RestartSafetyVerified=$false}
        return
    }
    $metadata=Convert-UniNetRingMetadata $output.ToString()
    $runtimeIds=@($metadata.Keys|ForEach-Object {$_.Id.ToString('D')}|Sort-Object -Unique)
    $stage='VERIFY_BASELINE';$after=(Get-UniNetApp $context).Document
    Assert-UniNetWorkersOff $after;Assert-UniNetProtectedReferences $app $after
    if($after.properties.latestReadyRevisionName -ne $revision -or $after.properties.latestRevisionName -ne $revision){throw 'Revision changed during probe.'}
    $database=$null
    if($InventoryDll){
        $stage='READ_ONLY_DB_KEY_MATCH'
        if(!(Test-Path -LiteralPath $InventoryDll -PathType Leaf)){throw 'Inventory tool missing.'}
        $connectionName=@($app.properties.template.containers[0].env|Where-Object name -eq 'ConnectionStrings__UniNet')[0].secretRef
        $connection=@(Get-UniNetSecretValues $context|Where-Object name -eq $connectionName)[0].value
        if(!$connection){throw 'Configured database secret unavailable.'}
        $inventoryInput=[ordered]@{mode='AzureNeon';connection=$connection;rings=@(@{area='AzureRuntime';ids=$runtimeIds})}
        $start=[Diagnostics.ProcessStartInfo]::new('dotnet');$start.ArgumentList.Add((Resolve-Path -LiteralPath $InventoryDll).Path)
        $start.UseShellExecute=$false;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
        $process=[Diagnostics.Process]::new();$process.StartInfo=$start;[void]$process.Start()
        $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
        $process.StandardInput.Write(($inventoryInput|ConvertTo-Json -Depth 8 -Compress));$process.StandardInput.Close()
        if(!$process.WaitForExit(60000)){$process.Kill();throw 'Inventory timeout; no decryption requested.'}
        if($process.ExitCode -ne 0){throw 'Read-only inventory failed; output withheld.'}
        $database=$stdout.GetAwaiter().GetResult()|ConvertFrom-Json
        [void]$stderr.GetAwaiter().GetResult();$process.Dispose()
    }
    [pscustomobject]@{Status='METADATA_READ';Revision=$revision;Replica=$replica.name;Uid=$metadata.Uid;Gid=$metadata.Gid;Paths=$metadata.Paths;
        CandidateKeyCount=$metadata.Keys.Count;DistinctKeyIds=$runtimeIds.Count;
        RingEntryCount=$metadata.RingEntryCount;RevocationFiles=$metadata.RevocationFiles;RingListingHash=$metadata.RingListingHash;
        CandidateDirectories=@($metadata.Keys|ForEach-Object {$_.Path.Substring(0,$_.Path.LastIndexOf('/'))}|Sort-Object -Unique);
        EncryptedKeys=@($metadata.Keys|Where-Object Encrypted).Count;InvalidKeyMetadata=$metadata.Invalid;Database=$database;
        AuthoritativeProviderProven=$false;RestartSafetyVerified=$false;KeyMaterialExported=$false;DecryptionPerformed=$false;AzureConfigurationWrites=0}
}catch{
    $safeReason=if($_.Exception.Message -in @('Unexpected console output withheld; no raw output is logged.','Incomplete metadata probe.','Console proxy rejected execution; response withheld.','Console output exceeds metadata cap.','Revision changed during probe.')){$_.Exception.Message}else{'Transport or preflight failure; details withheld.'}
    [pscustomobject]@{Status='BLOCKED';Stage=$stage;ErrorType=$_.Exception.GetType().Name;
        SafeReason=$safeReason;
        InnerErrorType=if($_.Exception.InnerException){$_.Exception.InnerException.GetType().Name}else{'NONE'};
        TlsVerification='DEFAULT_ENABLED';KeyMaterialExported=$false;DecryptionPerformed=$false;AzureConfigurationWrites=0;RestartSafetyVerified=$false}
}finally{if($socket){$socket.Dispose()};if($deadline){$deadline.Dispose()}}
