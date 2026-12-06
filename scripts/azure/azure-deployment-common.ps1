# Shared tooling only. Dot-sourcing performs no network or deployment operation.
$script:UniNetSubscription='395259d2-88e2-44e1-8d0e-4d0c4973fde7'
$script:UniNetResourceGroup='rg-uninet-student'
$script:UniNetAppName='uninet-backend-api'
$script:UniNetAppUrl='https://management.azure.com/subscriptions/'+$script:UniNetSubscription+'/resourceGroups/'+$script:UniNetResourceGroup+'/providers/Microsoft.App/containerApps/'+$script:UniNetAppName
function Import-UniNetEnvReaders {
    $tokens=$null;$errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'audit-azure-env.ps1'),[ref]$tokens,[ref]$errors)
    if($errors.Count){throw 'Existing audit reader parse failed.'}
    foreach($name in @('Read-LocalEnv','Read-LocalDatabaseMetadata')){
        $definition=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true)
        if(!$definition){throw 'Required existing configuration reader missing.'}
        . ([scriptblock]::Create('function script:'+$name+$definition.Extent.Text.Substring(('function '+$name).Length)))
    }
}
function New-UniNetArmContext {
    $text=(& az account get-access-token --subscription $script:UniNetSubscription --resource https://management.azure.com/ --only-show-errors -o json 2>&1|Out-String)
    if($LASTEXITCODE -ne 0){throw 'Azure authentication unavailable. Run az login in your terminal; native output omitted.'}
    try{$token=$text|ConvertFrom-Json -ErrorAction Stop}catch{throw 'Azure token metadata unreadable; output omitted.'}
    if($token.subscription -ne $script:UniNetSubscription -or !$token.accessToken){throw 'Unexpected Azure token scope.'}
    return @{Token=$token.accessToken}
}
function Invoke-UniNetArm {
    param([Parameter(Mandatory)]$Context,[ValidateSet('GET','POST','PATCH','PUT')][string]$Method='GET',
        [Parameter(Mandatory)][string]$Url,$Body,[string]$ETag,[switch]$AllowWrite)
    $uri=[Uri]$Url
    $prefix='/subscriptions/'+$script:UniNetSubscription+'/resourceGroups/'+$script:UniNetResourceGroup+'/'
    $storageProvider='/subscriptions/'+$script:UniNetSubscription+'/providers/Microsoft.Storage'
    $providerOperation=($uri.AbsolutePath -eq $storageProvider -and $Method -eq 'GET') -or
        ($Method -eq 'GET' -and $uri.AbsolutePath -in @(($storageProvider+'/skus'),($storageProvider+'/locations/southeastasia/usages'))) -or
        ($uri.AbsolutePath -eq ($storageProvider+'/register') -and $Method -eq 'POST') -or
        ($uri.AbsolutePath -eq ($storageProvider+'/checkNameAvailability') -and $Method -eq 'POST')
    if($uri.Scheme -ne 'https' -or $uri.Host -ne 'management.azure.com' -or $uri.UserInfo -or $uri.Fragment -or
        (!$uri.AbsolutePath.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) -and !$providerOperation)){
        throw ('ARM target outside the approved scope: '+$uri.AbsolutePath)
    }
    $readSecret=$Method -eq 'POST' -and $uri.AbsolutePath -eq (([Uri]$script:UniNetAppUrl).AbsolutePath+'/listSecrets')
    $readNameAvailability=$Method -eq 'POST' -and $uri.AbsolutePath -eq ($storageProvider+'/checkNameAvailability')
    # Same console-session authorization action used by az containerapp exec.
    # Returning a short-lived token does not change the app/template; never render this response.
    $readConsoleToken=$Method -eq 'POST' -and $uri.AbsolutePath -eq (([Uri]$script:UniNetAppUrl).AbsolutePath+'/getAuthToken')
    if($Method -ne 'GET' -and !$readSecret -and !$readNameAvailability -and !$readConsoleToken -and !$AllowWrite){throw 'Remote write requires explicit guarded deployment approval.'}
    if($Context.Transport -eq 'WindowsCurl'){
        # Alternative validated Windows TLS client. Secrets travel over stdin, never argv/files.
        function Quote-Curl([string]$Value){'"'+$Value.Replace('\','\\').Replace('"','\"').Replace("`r",'\r').Replace("`n",'\n')+'"'}
        $lines=@(('url = '+(Quote-Curl $Url)),('request = '+(Quote-Curl $Method)),
            ('header = '+(Quote-Curl ('Authorization: Bearer '+$Context.Token))),
            'max-time = 40','write-out = "\n__UNINET_HTTP_STATUS__%{http_code}"')
        if($ETag){$lines+=('header = '+(Quote-Curl ('If-Match: '+$ETag)))}
        if($null -ne $Body){$lines+=('header = "Content-Type: application/json"');$lines+=('data = '+(Quote-Curl ($Body|ConvertTo-Json -Depth 100 -Compress)))}
        $raw=(($lines -join "`n")|& curl.exe --config - --silent --show-error --http1.1 --no-sessionid 2>&1|Out-String)
        if($LASTEXITCODE -ne 0){
            if($Method -eq 'GET' -or $readSecret -or $readNameAvailability -or $readConsoleToken){throw 'CURL_READ_FAILED: response withheld; TLS verification retained.'}
            throw 'WRITE_OUTCOME_UNCERTAIN: inspect durable resource state before another write.'
        }
        $match=[regex]::Match($raw,'(?s)\A(?<body>.*)\r?\n__UNINET_HTTP_STATUS__(?<status>[0-9]{3})\s*\z')
        if(!$match.Success){throw 'HTTP outcome unreadable; response withheld; inspect state before write retry.'}
        $status=[int]$match.Groups['status'].Value;$content=$match.Groups['body'].Value
        if($status -lt 200 -or $status -ge 300){
            $safeCode='WITHHELD';try{$candidate=[string](($content|ConvertFrom-Json).error.code);if($candidate -match '^[A-Za-z][A-Za-z0-9]{0,80}$'){$safeCode=$candidate}}catch{}
            throw ('ARM_HTTP_REJECTED: HTTP '+$status+'; code '+$safeCode+'; no automatic retry.')
        }
        $document=if($content.Trim()){$content|ConvertFrom-Json -Depth 100}else{$null}
        return [pscustomobject]@{Document=$document;Status=$status;ETag=$null;AsyncOperation=$null}
    }
    # Full TLS handshakes avoid the observed Windows resumption/reset failure.
    # Certificate/hostname validation and protocol selection remain platform defaults.
    $handler=[Net.Http.SocketsHttpHandler]::new();$handler.AllowAutoRedirect=$false;$handler.SslOptions.AllowTlsResume=$false
    $client=[Net.Http.HttpClient]::new($handler);$client.Timeout=[TimeSpan]::FromSeconds(40)
    try{
        $attempts=if($Method -eq 'GET' -or $readSecret -or $readNameAvailability -or $readConsoleToken){3}else{1}
        for($attempt=0;$attempt -lt $attempts;$attempt++){
            $response=$null;$status=$null;$safeArmCode=$null
            $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method),$uri)
            $request.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$Context.Token)
            if($ETag){[void]$request.Headers.TryAddWithoutValidation('If-Match',$ETag)}
            if($null -ne $Body){$request.Content=[Net.Http.StringContent]::new(($Body|ConvertTo-Json -Depth 100 -Compress),[Text.Encoding]::UTF8,'application/json')}
            try{
                $response=$client.Send($request)
                $content=$response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                if(!$response.IsSuccessStatusCode){
                    $status=[int]$response.StatusCode
                    try{$errorDocument=$content|ConvertFrom-Json -Depth 20;$candidateCode=[string]$errorDocument.error.code;if($candidateCode -match '^[A-Za-z][A-Za-z0-9]{0,80}$'){$safeArmCode=$candidateCode}}catch{}
                    if($Method -eq 'GET' -and $status -ge 500 -and $attempt -lt $attempts-1){Start-Sleep -Seconds ($attempt+1);continue}
                    throw "ARM request rejected with HTTP $status; body omitted."
                }
                $document=if($content){$content|ConvertFrom-Json -Depth 100}else{$null}
                $async=$null
                if($response.Headers.Contains('Azure-AsyncOperation')){$async=@($response.Headers.GetValues('Azure-AsyncOperation'))[0]}
                return [pscustomobject]@{Document=$document;ETag=[string]$response.Headers.ETag;AsyncOperation=$async;Status=[int]$response.StatusCode}
            }catch{
                if($Method -ne 'GET' -and !$readSecret -and !$readNameAvailability -and !$readConsoleToken){
                    $http=if($status){[string]$status}else{'UNKNOWN'};$code=if($safeArmCode){$safeArmCode}else{'WITHHELD_OR_NONE'}
                    throw ('WRITE_OUTCOME_UNCERTAIN_OR_REJECTED: HTTP '+$http+'; code '+$code+'; refresh ARM state before retry; no automatic retry or rollback.')
                }
                if($attempt -ge $attempts-1){
                    $kind=$_.Exception.GetType().Name
                    throw "ARM read failed (HTTP $status, $kind); no TLS bypass; response and credentials omitted."
                }
                Start-Sleep -Seconds ($attempt+1)
            }finally{$request.Dispose();if($response){$response.Dispose();$response=$null}}
        }
    }finally{$client.Dispose()}
}
function Get-UniNetApp($Context){
    Invoke-UniNetArm -Context $Context -Url ($script:UniNetAppUrl+'?api-version=2024-03-01')
}
function Get-UniNetSecretValues($Context){
    # Semantic read action; credentials remain in process memory, never printed/backed up.
    $response=Invoke-UniNetArm -Context $Context -Method POST -Url ($script:UniNetAppUrl+'/listSecrets?api-version=2024-03-01')
    return @($response.Document.value)
}
function Copy-UniNetObject($Value){return ($Value|ConvertTo-Json -Depth 100 -Compress|ConvertFrom-Json -Depth 100)}
function Assert-UniNetWorkersOff($App){
    $containers=@($App.properties.template.containers)
    if($containers.Count -ne 1 -or $containers[0].name -ne $script:UniNetAppName){throw 'Unexpected container topology.'}
    $values=@{};foreach($e in $containers[0].env){$values[$e.name]=$e}
    foreach($name in @('BackgroundWorkers__Enabled','GitHubSync__Enabled','GitHubSync__ManualEnqueueEnabled','GitHubSync__ScopedManual__Enabled','GitHubApp__Enabled','GitHubApp__ValidateDeployment','AssessorOnboarding__Enabled','VerificationWorker__Enabled')){
        if(!$values[$name] -or $values[$name].secretRef -or [string]$values[$name].value -ne 'false'){throw "Worker/feature-off preflight failed: $name"}
    }
    if($values['GitHubSync__AdjustmentExecutionEnabled'] -and ($values['GitHubSync__AdjustmentExecutionEnabled'].secretRef -or $values['GitHubSync__AdjustmentExecutionEnabled'].value -ne 'false')){
        throw 'Adjustment execution is not explicitly/default off.'
    }
    foreach($name in @('ConnectionStrings__UniNet','Jwt__Key')){
        if(!$values[$name].secretRef){throw 'Protected database/JWT reference is not a verified secretref.'}
    }
}
function Merge-UniNetEnvironment($Template,$Bindings){
    $copy=Copy-UniNetObject $Template
    $env=[Collections.Generic.List[object]]::new()
    foreach($item in $copy.containers[0].env){if(!$Bindings.Contains($item.name)){$env.Add($item)}}
    foreach($name in $Bindings.Keys){$env.Add($Bindings[$name])}
    $copy.containers[0].env=@($env)
    return $copy
}
function Assert-UniNetProtectedReferences($Before,$After){
    foreach($name in @('ConnectionStrings__UniNet','Jwt__Key')){
        $left=@($Before.properties.template.containers[0].env|Where-Object name -eq $name)
        $right=@($After.properties.template.containers[0].env|Where-Object name -eq $name)
        if($left.Count -ne 1 -or $right.Count -ne 1 -or $left[0].secretRef -cne $right[0].secretRef){throw 'Protected Neon/JWT reference changed.'}
    }
    if(($Before.properties.configuration.registries|ConvertTo-Json -Depth 20 -Compress) -cne ($After.properties.configuration.registries|ConvertTo-Json -Depth 20 -Compress)){
        throw 'Registry configuration drift detected.'
    }
}
function New-UniNetMetadataBackup($App,[string]$Group,[string]$Path,[string]$ApprovedBaselineImageDigest){
    # No environment values, certificate contents, access token or secret hashes.
    $backup=[ordered]@{CapturedAt=[DateTimeOffset]::UtcNow.ToString('o');SubscriptionId=$script:UniNetSubscription;ResourceGroup=$script:UniNetResourceGroup;App=$script:UniNetAppName;
        Group=$Group;BaselineRevision=$App.properties.latestReadyRevisionName;BaselineImage=$App.properties.template.containers[0].image;
        RevisionMode=$App.properties.configuration.activeRevisionsMode;TargetPort=$App.properties.configuration.ingress.targetPort;ApprovedBaselineImageDigest=$ApprovedBaselineImageDigest;
        Environment=@($App.properties.template.containers[0].env|ForEach-Object{[pscustomobject]@{Name=$_.name;SecretRef=$_.secretRef;ValuePresent=($null -ne $_.value)}});
        Registry=@($App.properties.configuration.registries|ForEach-Object{[pscustomobject]@{Server=$_.server;PasswordSecretRef=$_.passwordSecretRef;Identity=$_.identity}})}
    if(Test-Path -LiteralPath $Path){throw 'Metadata backup already exists; do not overwrite a prior deployment receipt.'}
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent ([IO.Path]::GetFullPath($Path))))
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($Path),($backup|ConvertTo-Json -Depth 8))
    return $backup
}
