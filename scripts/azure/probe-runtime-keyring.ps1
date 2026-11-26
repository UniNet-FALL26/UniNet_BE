[CmdletBinding()]
param([string]$InventoryDll)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')

function Convert-UniNetRingMetadata([string]$Text){
    $uid=$null;$keys=[Collections.Generic.List[object]]::new();$paths=[ordered]@{};$invalid=0
    foreach($line in ($Text -split '\r?\n')){
        if(!$line){continue}
        if($line -match '^UID\|(\d+)$'){$uid=[int]$Matches[1];continue}
        if($line -match '^PATH\|(HOME|XDG_DATA_HOME|GitHub__KeyRingPath|AssessorOnboarding__KeyRingPath)\|(/[^\x00-\x1f|]{0,1023})$'){
            $paths[$Matches[1]]=$Matches[2];continue
        }
        if($line -match '^KEY\|([0-9a-fA-F-]{36})\|(yes|no)\|(/[^\x00-\x1f|]{1,2047})$'){
            $id=[Guid]::Empty
            if(![Guid]::TryParseExact($Matches[1],'D',[ref]$id)){throw 'Invalid key metadata ID.'}
            $keys.Add([pscustomobject]@{Id=$id;Encrypted=($Matches[2] -eq 'yes');Path=$Matches[3]});continue
        }
        if($line -eq 'INVALID_KEY_METADATA'){$invalid++;continue}
        if($line -in @('SEARCH|CANDIDATES_ONLY_NOT_PROVIDER_PROOF','UNINET_METADATA_DONE')){continue}
        throw 'Unexpected console output withheld; no raw output is logged.'
    }
    if($null -eq $uid -or $Text -notmatch '(?m)^UNINET_METADATA_DONE\r?$'){throw 'Incomplete metadata probe.'}
    # PRIVATE object: callers render only counts/paths, not raw key IDs.
    [pscustomobject]@{Uid=$uid;Paths=$paths;Keys=@($keys);Invalid=$invalid}
}
if($MyInvocation.InvocationName -eq '.'){return}

$stage='FRESH_PREFLIGHT';$socket=$null;$deadline=$null
try{
    $context=New-UniNetArmContext;$app=(Get-UniNetApp $context).Document;Assert-UniNetWorkersOff $app
    $revision=[string]$app.properties.latestReadyRevisionName
    if(!$revision -or $revision -ne $app.properties.latestRevisionName -or $app.properties.provisioningState -ne 'Succeeded'){throw 'App not stable.'}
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
    $shell=(Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'inspect-runtime-keyring.sh')).Replace("`r`n","`n")
    $quote="'";$escaped=$shell.Replace($quote,($quote+'"'+$quote+'"'+$quote))
    $command='sh -c '+$quote+$escaped+$quote
    $path='/subscriptions/'+$script:UniNetSubscription+'/resourceGroups/'+$script:UniNetResourceGroup+'/containerApps/'+$script:UniNetAppName+
        '/revisions/'+$revision+'/replicas/'+$replica.name+'/containers/'+$script:UniNetAppName+'/exec?command='+[Uri]::EscapeDataString($command)
    $stage='WEBSOCKET_CONNECT';$socket=[Net.WebSockets.ClientWebSocket]::new()
    $socket.Options.SetRequestHeader('Authorization','Bearer '+$token)
    $deadline=[Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(35))
    $socket.ConnectAsync([Uri]('wss://'+$endpoint.Host+$path),$deadline.Token).GetAwaiter().GetResult()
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
            if($output.ToString().Contains('UNINET_METADATA_DONE')){break}
        }finally{$message.Dispose()}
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
    [pscustomobject]@{Status='METADATA_READ';Revision=$revision;Replica=$replica.name;Uid=$metadata.Uid;Paths=$metadata.Paths;
        CandidateKeyCount=$metadata.Keys.Count;DistinctKeyIds=$runtimeIds.Count;
        EncryptedKeys=@($metadata.Keys|Where-Object Encrypted).Count;InvalidKeyMetadata=$metadata.Invalid;Database=$database;
        AuthoritativeProviderProven=$false;RestartSafetyVerified=$false;KeyMaterialExported=$false;DecryptionPerformed=$false;AzureConfigurationWrites=0}
}catch{
    [pscustomobject]@{Status='BLOCKED';Stage=$stage;ErrorType=$_.Exception.GetType().Name;
        InnerErrorType=if($_.Exception.InnerException){$_.Exception.InnerException.GetType().Name}else{'NONE'};
        TlsVerification='DEFAULT_ENABLED';KeyMaterialExported=$false;DecryptionPerformed=$false;AzureConfigurationWrites=0;RestartSafetyVerified=$false}
}finally{if($socket){$socket.Dispose()};if($deadline){$deadline.Dispose()}}
