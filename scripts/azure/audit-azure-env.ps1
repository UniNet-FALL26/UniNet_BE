[CmdletBinding()]
param(
    [string]$SubscriptionId = '395259d2-88e2-44e1-8d0e-4d0c4973fde7',
    [string]$ResourceGroup = 'rg-uninet-student',
    [string]$AppName = 'uninet-backend-api',
    [string]$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'

# GET operations only. Never use --debug, dump an ARM response, or emit native stderr.
function Read-AzJson([string]$Url) {
    for ($attempt = 0; $attempt -lt 3; $attempt++) {
        $raw = (& az rest --method get --url $Url --only-show-errors -o json 2>&1 | Out-String)
        if ($LASTEXITCODE -eq 0) {
            try { return ($raw | ConvertFrom-Json -ErrorAction Stop) } catch {}
        }
        if ($attempt -lt 2) { Start-Sleep -Seconds ($attempt + 1) }
    }
    $resourcePath = ([Uri]$Url).AbsolutePath
    $category = if ($raw -match 'CERTIFICATE_VERIFY_FAILED|SSLError') { 'TLS' } elseif ($raw -match 'AuthorizationFailed|Forbidden') { 'RBAC' } elseif ($raw -match 'ConnectionResetError|ProtocolError|ConnectionError') { 'CONNECTION_RESET' } else { 'API_OR_NETWORK' }
    throw "Azure read failed ($category) at $resourcePath. Native response omitted; TLS verification was not disabled."
}
function Read-LocalEnv([string]$Path) {
    $values = @{}; $duplicates = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if (Test-Path -LiteralPath $Path) {
        foreach ($raw in [IO.File]::ReadLines($Path)) {
            $line = $raw.Trim()
            if (!$line -or $line.StartsWith('#')) { continue }
            if ($line.StartsWith('export ')) { $line = $line.Substring(7).TrimStart() }
            $separator = $line.IndexOf('=')
            if ($separator -lt 1) { continue }
            $name = $line.Substring(0, $separator).Trim()
            if ($name -notmatch '^[A-Za-z_][A-Za-z0-9_]*$') { continue }
            $value = $line.Substring($separator + 1).Trim()
            if ($value.Length -ge 2 -and (($value[0] -eq '"' -and $value[-1] -eq '"') -or ($value[0] -eq "'" -and $value[-1] -eq "'"))) {
                $value = $value.Substring(1, $value.Length - 2)
            }
            $name = $name.Replace(':', '__')
            if ($values.ContainsKey($name)) { [void]$duplicates.Add($name) }
            $values[$name] = $value
        }
    }
    return @{ Values = $values; Duplicates = @($duplicates | Sort-Object) }
}
function Presence($Value) {
    if ([string]::IsNullOrWhiteSpace([string]$Value)) { return 'MISSING' }
    return 'SET'
}
function Read-LocalDatabaseMetadata([string]$Connection) {
    $metadata=[ordered]@{Connection='MISSING';NeonHost=$false;TlsExplicit=$false;Connected=$false;ComparedWithAzureSecret=$false}
    if([string]::IsNullOrWhiteSpace($Connection)){return $metadata}
    try{
        $builder=[Data.Common.DbConnectionStringBuilder]::new()
        # PowerShell adapts IDictionary property assignment as a dictionary key.
        # Invoke the CLR setter to actually parse the connection string.
        $builder.set_ConnectionString($Connection)
        $metadata.Connection='SET'
        $metadata.NeonHost=([string]$builder['Host'] -match '(?i)\.neon\.tech$')
        $metadata.TlsExplicit=($builder.ContainsKey('SSL Mode') -and [string]$builder['SSL Mode'] -match '^(?i:Require|VerifyCA|VerifyFull)$')
    }catch{$metadata.Connection='INVALID'}
    return $metadata
}
function Read-State([string]$Name, $Value, [bool]$LinuxTarget) {
    $status = Presence $Value
    if ($status -eq 'MISSING') { return $status }
    if ($Name -match '(Enabled|ValidateDeployment|UNINET_SKIP_LOCAL_ENV_FILE)$' -and [string]$Value -notmatch '^(?i:true|false)$') { return 'INVALID' }
    if ($Name -eq 'Jwt__Key' -and [Text.Encoding]::UTF8.GetByteCount([string]$Value) -lt 32) { return 'INVALID' }
    if ($LinuxTarget -and $Name -in @('ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT') -and $Value -ne 'Production') { return 'INVALID' }
    if ($Name -match '(Path|Directory)$') {
        if ($LinuxTarget -and [string]$Value -match '^[A-Za-z]:[\\/]') { return 'INVALID' }
        if (!$LinuxTarget -and !(Test-Path -LiteralPath ([string]$Value))) { return 'INVALID' }
    }
    if ($Name -match '(CallbackUrl|ReturnTargets__[^_]+)$') {
        $uri = $null
        if (![Uri]::TryCreate([string]$Value, [UriKind]::Absolute, [ref]$uri)) { return 'INVALID' }
    }
    return 'SET'
}

$accountText = (& az account show --subscription $SubscriptionId --only-show-errors -o json 2>&1 | Out-String)
if ($LASTEXITCODE -ne 0) { throw 'Azure login unavailable. Run az login locally; do not paste credentials into chat.' }
try { $account = $accountText | ConvertFrom-Json -ErrorAction Stop } catch { throw 'Azure account metadata unreadable.' }
if ($account.state -ne 'Enabled' -or $account.name -ne 'Azure for Students') { throw 'Unexpected subscription; read-only audit stopped.' }

$base = 'https://management.azure.com/subscriptions/' + $SubscriptionId + '/resourceGroups/' + $ResourceGroup
$appUrl = $base + '/providers/Microsoft.App/containerApps/' + $AppName
$app = Read-AzJson ($appUrl + '?api-version=2024-03-01')
$container = @($app.properties.template.containers | Where-Object name -eq $AppName)
if ($container.Count -ne 1) { throw 'Expected application container not found; no target inferred.' }
$container = $container[0]
$local = Read-LocalEnv (Join-Path $RepositoryRoot '.env')
$example = Read-LocalEnv (Join-Path $RepositoryRoot '.env.example')
$azure = @{}
foreach ($entry in $container.env) { $azure[$entry.name] = $entry }

# Source-derived direct configuration reads and explicit options binding roots.
$known = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$files = foreach ($folder in @('UniNet.API', 'UniNet.Application')) {
    Get-ChildItem (Join-Path $RepositoryRoot $folder) -Recurse -File -Filter '*.cs' |
        Where-Object FullName -NotMatch '[\\/](bin|obj)[\\/]'
}
foreach ($file in $files) {
    $text = [IO.File]::ReadAllText($file.FullName)
    foreach ($match in [regex]::Matches($text, '(?:Configuration|configuration|_configuration|config|c)\s*\[\s*"([A-Za-z][A-Za-z0-9_:]+)"\s*\]')) {
        [void]$known.Add($match.Groups[1].Value.Replace(':', '__'))
    }
    foreach ($match in [regex]::Matches($text, '(?:Configuration|configuration|_configuration|config)\.GetValue(?:<[^>]+>)?\(\s*"([A-Za-z][A-Za-z0-9_:]+)"')) {
        [void]$known.Add($match.Groups[1].Value.Replace(':', '__'))
    }
}
$options = @{
    GitHub = 'UniNet.Application/Services/GitHubIntegrationOptions.cs'
    GitHubApp = 'UniNet.Application/Services/GitHubAppOptions.cs'
    GitHubWebhook = 'UniNet.Application/Services/GitHubWebhookOptions.cs'
    GitHubSync = 'UniNet.Application/Services/GitSyncOptions.cs'
    Payments = 'UniNet.Application/Services/PaymentOptions.cs'
    AssessorOnboarding = 'UniNet.Application/Services/AssessorContractContracts.cs'
    AssessorOnboarding__Smtp = 'UniNet.API/Services/AssessorContractWorker.cs'
    AssessorOnboarding__Brevo = 'UniNet.API/Services/AssessorBrevoSender.cs'
    ProjectVerification = 'UniNet.Application/Services/ProjectVerificationPolicy.cs'
}
foreach ($prefix in $options.Keys) {
    $text = [IO.File]::ReadAllText((Join-Path $RepositoryRoot $options[$prefix]))
    if ($prefix -eq 'GitHubSync') { $text = ($text -split 'public sealed class GitScopedManualSyncOptions')[0] }
    foreach ($match in [regex]::Matches($text, 'public\s+(?:[\w?<>,\[\]]+)\s+(\w+)\s*\{\s*get;')) {
        if ($match.Groups[1].Value -notin @('ReturnTargets', 'ScopedManual', 'Scopes', 'MobileRedirectSchemes')) {
            [void]$known.Add($prefix + '__' + $match.Groups[1].Value)
        }
    }
}
# Dynamically addressed keys verified from source; dictionaries/arrays retain indexed entries.
$explicit = @(
    'ConnectionStrings__UniNet','ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','ASPNETCORE_URLS','PORT','AllowedHosts',
    'UNINET_SKIP_LOCAL_ENV_FILE','Jwt__Key','Jwt__Issuer','Jwt__Audience','Jwt__AccessMinutes',
    'Cloudinary__CloudName','Cloudinary__ApiKey','Cloudinary__ApiSecret',
    'PAYOS_CLIENT_ID','PAYOS_API_KEY','PAYOS_CHECKSUM_KEY','PayOS__ClientId','PayOS__ApiKey','PayOS__ChecksumKey',
    'Payments__ReturnUrl','Payments__CancelUrl','Gemini__ApiKey','Gemini__Model','Gemini__PortraitModel',
    'GitHub__CallbackUrl','GitHub__ClientId','GitHub__ClientSecret','GitHub__KeyRingPath',
    'GitHub__KeyRingCertificatePath','GitHub__KeyRingCertificatePassword','GitHub__ReturnTargets__web',
    'GitHub__Scopes__0','GitHub__Scopes__1','GitHubApp__PrivateKeyPath','GitHubApp__PrivateKeyPem',
    'GitHubApp__ValidateDeployment','GitHubApp__ReturnTargets__web','GitHubApp__WebhookSecret',
    'Cors__Origins__0','BackgroundWorkers__Enabled','GitHubSync__Enabled','GitHubSync__AdjustmentExecutionEnabled',
    'GitHubSync__ManualEnqueueEnabled','GitHubSync__ScopedManual__Enabled','GitHubSync__ScopedManual__ProjectId',
    'GitHubSync__ScopedManual__AssociationId','GitHubSync__ScopedManual__JobId',
    'GitHubSync__ScopedManual__ExecutionTimeoutSeconds','GitHubE2E__DisableUnrelatedWorkers',
    'AssessorOnboarding__Enabled','AssessorOnboarding__KeyRingPath','AssessorOnboarding__PublicBaseUrl',
    'AssessorOnboarding__StoragePath','AssessorOnboarding__TemplatePath','AssessorOnboarding__FontPath',
    'AssessorOnboarding__MailProvider','AssessorOnboarding__Smtp__Host','AssessorOnboarding__Smtp__Port',
    'AssessorOnboarding__Smtp__Username','AssessorOnboarding__Smtp__Password','AssessorOnboarding__Smtp__From',
    'AssessorOnboarding__Brevo__ApiKey','AssessorOnboarding__Brevo__From','VerificationWorker__Enabled',
    'LIVEKIT_URL','LIVEKIT_API_KEY','LIVEKIT_API_SECRET','LiveKit__Url','LiveKit__ApiKey','LiveKit__ApiSecret',
    'Jitsi__BaseUrl','Firebase__ServiceAccountJson','Firebase__ServiceAccountPath','Google__ClientIds__0'
)
foreach ($name in $explicit) { [void]$known.Add($name) }
$names = @(@($known) + @($local.Values.Keys) + @($example.Values.Keys) + @($azure.Keys)) | Sort-Object -Unique
$matrix = foreach ($name in $names) {
    $inSource = $known.Contains($name) -or $name -match '^(Google__ClientIds__\d+|Cors__Origins__\d+|GitHub(?:App)?__ReturnTargets__[^_]+|GitHub__Scopes__\d+|GitHub__MobileRedirectSchemes__\d+|GitHub__KeyRingPreviousCertificates__\d+__(Path|Password))$'
    $entry = $azure[$name]
    $azureStatus = if ($entry -and $entry.secretRef) {
        if (@($app.properties.configuration.secrets | Where-Object name -eq $entry.secretRef).Count -eq 1) { 'SET' } else { 'INVALID' }
    } elseif ($entry) { Read-State $name $entry.value $true } else { 'MISSING' }
    $required = if ($name -in @('ConnectionStrings__UniNet','Jwt__Key')) { 'Startup' }
        elseif ($name -match '^Jwt__(Issuer|Audience)$') { 'Auth; source default exists' }
        elseif ($name -match '^GitHub(App)?__|^GitHubWebhook__') { 'Conditional GitHub feature' }
        elseif ($name -match '^AssessorOnboarding__|^VerificationWorker__') { 'Conditional worker/integration' }
        elseif ($name -match '^Cloudinary__|^PAYOS_|^PayOS__|^Payments__|^Gemini__|^Firebase__|^LiveKit__|^LIVEKIT_|^Jitsi__') { 'Conditional request feature' }
        else { 'Optional/default or runtime control' }
    $action = if (!$inSource) { 'Do not copy: no verified consumer' }
        elseif ($name -match '^GitHubE2E__') { 'E2E only; do not deploy' }
        elseif ($azureStatus -eq 'INVALID') { 'Correct only after scoped approval' }
        elseif ($azureStatus -eq 'SET') { 'Preserve; secret contents not fetched' }
        elseif ($name -match 'KeyRing|PrivateKey') { 'Approval required: persistence/mount/compatibility' }
        elseif ($name -match 'ClientSecret|WebhookSecret|ApiKey|ApiSecret|PAYOS_|Cloudinary') { 'Secret-store onboarding if feature approved' }
        else { 'Review source default or approved feature plan' }
    [pscustomobject]@{EnvironmentVariable=$name;InSource=if($inSource){'YES'}else{'NO'};Local=(Read-State $name $local.Values[$name] $false);
        Azure=$azureStatus;Example=(Presence $example.Values[$name]);AzureSecretReference=!!($entry -and $entry.secretRef);Required=$required;Action=$action}
}
$controls = foreach ($name in @('UNINET_SKIP_LOCAL_ENV_FILE','BackgroundWorkers__Enabled','GitHubApp__Enabled','GitHubApp__ValidateDeployment',
    'GitHubSync__Enabled','GitHubSync__AdjustmentExecutionEnabled','GitHubSync__ManualEnqueueEnabled','GitHubSync__ScopedManual__Enabled',
    'AssessorOnboarding__Enabled','VerificationWorker__Enabled')) {
    $value = if ($azure[$name] -and !$azure[$name].secretRef) { [string]$azure[$name].value } else { '' }
    [pscustomobject]@{Name=$name;ExplicitBoolean=if($value -match '^(?i:true|false)$'){$value.ToLowerInvariant()}else{'NOT_VERIFIED'}}
}
$crypto = [ordered]@{Certificate='MISSING';CertificateHasPrivateKey=$false;CertificateRsa=$false;CertificateCurrentlyValid=$false;Pem='MISSING';RingFiles=0;EncryptedRingFiles=0;UnencryptedRingFiles=0;DpapiRingFiles=0;AssessorOverrideRisk=!!$local.Values['AssessorOnboarding__KeyRingPath']}
$certPath = $local.Values['GitHub__KeyRingCertificatePath']
if ($certPath) {
    try {
        $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($certPath, $local.Values['GitHub__KeyRingCertificatePassword'],
            [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
        $crypto.Certificate='SET'; $crypto.CertificateHasPrivateKey=$cert.HasPrivateKey
        $rsaCert=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
        $crypto.CertificateRsa=($null -ne $rsaCert)
        if($rsaCert){$rsaCert.Dispose()}
        $crypto.CertificateCurrentlyValid=($cert.NotBefore -le [DateTime]::Now -and $cert.NotAfter -gt [DateTime]::Now)
        $cert.Dispose()
    } catch { $crypto.Certificate='INVALID' }
}
$pemPath=$local.Values['GitHubApp__PrivateKeyPath']
if ($pemPath) {
    try {
        $rsa=[Security.Cryptography.RSA]::Create(); $rsa.ImportFromPem([IO.File]::ReadAllText($pemPath))
        $crypto.Pem=if($rsa.KeySize -ge 2048 -and $rsa.ExportParameters($true).D){'SET'}else{'INVALID'}
        $rsa.Dispose()
    } catch { $crypto.Pem='INVALID' }
}
$ring=$local.Values['GitHub__KeyRingPath']
if ($ring -and (Test-Path -LiteralPath $ring -PathType Container)) {
    foreach($file in Get-ChildItem -LiteralPath $ring -Filter 'key-*.xml' -File) {
        $crypto.RingFiles++
        $xml=[IO.File]::ReadAllText($file.FullName)
        if ($xml -match 'DpapiXmlDecryptor|DpapiNGXmlDecryptor') { $crypto.DpapiRingFiles++ }
        if ($xml -match 'encryptedSecret|EncryptedData') { $crypto.EncryptedRingFiles++ } else { $crypto.UnencryptedRingFiles++ }
    }
}
$localDatabase=Read-LocalDatabaseMetadata $local.Values['ConnectionStrings__UniNet']
$readGaps = [Collections.Generic.List[string]]::new()
try { $revisions=Read-AzJson ($appUrl + '/revisions?api-version=2024-03-01') }
catch { $revisions=$null; $readGaps.Add('Revision listing unavailable; do not deploy from this incomplete audit.') }
$environmentId=$app.properties.managedEnvironmentId
try { $environment=Read-AzJson ('https://management.azure.com' + $environmentId + '?api-version=2024-03-01') }
catch { $environment=$null; $readGaps.Add('Environment detail read unavailable; do not infer runtime/storage compatibility.') }
try { $storages=Read-AzJson ('https://management.azure.com' + $environmentId + '/storages?api-version=2024-03-01') }
catch { $storages=$null; $readGaps.Add('Environment storage registration read unavailable; do not infer absence.') }
try { $resources=Read-AzJson ($base + '/resources?api-version=2021-04-01') }
catch { $resources=$null; $readGaps.Add('Resource inventory unavailable; existing storage scope unverified.') }
try { $permissions=Read-AzJson ($base + '/providers/Microsoft.Authorization/permissions?api-version=2022-04-01') }
catch { $permissions=$null; $readGaps.Add('Effective RBAC permissions read unavailable; write permissions unverified.') }
$report=[pscustomobject]@{
    CapturedAt=[DateTimeOffset]::UtcNow.ToString('o');Subscription=$account.name;SubscriptionId=$SubscriptionId;ResourceGroup=$ResourceGroup
    Application=[pscustomobject]@{Name=$app.name;Fqdn=$app.properties.configuration.ingress.fqdn;Image=$container.image;ProvisioningState=$app.properties.provisioningState;
        RunningStatus=$app.properties.runningStatus;LatestRevision=$app.properties.latestRevisionName;HealthyRevision=$app.properties.latestReadyRevisionName;
        RevisionMode=$app.properties.configuration.activeRevisionsMode;TargetPort=$app.properties.configuration.ingress.targetPort;
        AllowInsecure=$app.properties.configuration.ingress.allowInsecure;MinReplicas=$app.properties.template.scale.minReplicas;MaxReplicas=$app.properties.template.scale.maxReplicas;
        VolumeCount=@($app.properties.template.volumes | Where-Object { $null -ne $_ }).Count;ExplicitProbeCount=@($container.probes | Where-Object { $null -ne $_ }).Count;
        Registry=@($app.properties.configuration.registries | ForEach-Object { [pscustomobject]@{Server=$_.server;CredentialReferenceSet=!!$_.passwordSecretRef} });
        SecretNames=@($app.properties.configuration.secrets | ForEach-Object { $_.name })}
    Environment=[pscustomobject]@{Name=$environment.name;ProvisioningState=$environment.properties.provisioningState;
        Storage=@($storages.value | ForEach-Object { [pscustomobject]@{Name=$_.name;Type=$_.properties.azureFile.accessMode} })}
    Resources=@($resources.value | Select-Object name,type,location)
    Permissions=@($permissions.value | Where-Object { $null -ne $_ } | ForEach-Object { [pscustomobject]@{Actions=$_.actions;NotActions=$_.notActions;DataActions=$_.dataActions} })
    Revisions=@($revisions.value | ForEach-Object { [pscustomobject]@{Name=$_.name;Active=$_.properties.active;Health=$_.properties.healthState;
        Provisioning=$_.properties.provisioningState;Running=$_.properties.runningState;Replicas=$_.properties.replicas} })
    Controls=$controls;LocalCrypto=$crypto;LocalDatabase=$localDatabase;DuplicateLocalNames=$local.Duplicates;Configuration=$matrix
    CallbackAudit=[pscustomobject]@{
        OAuthAzureMatchesExpected=($azure['GitHub__CallbackUrl'].value -eq ('https://'+$app.properties.configuration.ingress.fqdn+'/api/github/oauth/callback'))
        AppAzureMatchesExpected=($azure['GitHubApp__CallbackUrl'].value -eq ('https://'+$app.properties.configuration.ingress.fqdn+'/api/github/app/authorization/callback'))
        ProviderSettingsVerified=$false;RepositoryPermissionsVerified=$false;OAuthDecryptionVerified=$false
    }
    ReadGaps=@($readGaps);SecretValuesFetched=$false;AzureMutationsPerformed=$false;DatabaseConnectionsOpened=$false
}
if ($OutputPath) {
    $parent=Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath)); [void][IO.Directory]::CreateDirectory($parent)
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath), ($report | ConvertTo-Json -Depth 12))
}
$report
