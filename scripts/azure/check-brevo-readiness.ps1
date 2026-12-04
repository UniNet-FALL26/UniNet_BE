[CmdletBinding()]
param([string]$RepositoryRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
Import-UniNetEnvReaders
$values=(Read-LocalEnv (Join-Path $RepositoryRoot '.env')).Values
$key=[string]$values['AssessorOnboarding__Brevo__ApiKey']
$sender=[string]$values['AssessorOnboarding__Brevo__From']
$shape=if($key.StartsWith('xkeysib-')){'API_KEY_LIKE'}elseif($key.StartsWith('xsmtpsib-')){'SMTP_KEY_LIKE'}else{'UNRECOGNIZED'}
$checks=@();$senderVerified=$null
$handler=[Net.Http.HttpClientHandler]::new();$handler.AllowAutoRedirect=$false
$client=[Net.Http.HttpClient]::new($handler);$client.Timeout=[TimeSpan]::FromSeconds(20)
try{
    if($key -and $shape -ne 'SMTP_KEY_LIKE'){
        foreach($path in @('/v3/account','/v3/senders')){
            $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,('https://api.brevo.com'+$path));$response=$null
            [void]$request.Headers.TryAddWithoutValidation('api-key',$key)
            try{
                $response=$client.Send($request)
                # Account/error bodies stay in RAM. Never emit arbitrary provider fields or messages.
                $body=$response.Content.ReadAsStringAsync().GetAwaiter().GetResult();$json=$null
                try{$json=$body|ConvertFrom-Json -Depth 30}catch{}
                $code=if($json.code -in @('permission_denied','unauthorized','forbidden','access_denied','ip_restriction','unauthorized_ip','authentication_error')){$json.code}else{'OTHER_OR_NONE'}
                $message=[string]$json.message
                $ip=($message -match '(?i)\bIP\b|ip.address|whitelist')
                $classification=if($response.IsSuccessStatusCode){'READ_AUTHORIZED'}elseif($ip){'IP_RESTRICTION_INDICATED'}elseif($code -eq 'permission_denied'){'PERMISSION_DENIED_REASON_NOT_FURTHER_PROVEN'}else{'DENIED_OR_UNCONFIRMED'}
                if($path -eq '/v3/senders' -and $response.IsSuccessStatusCode){
                    $matched=@($json.senders|Where-Object { $_.email -eq $sender })
                    $senderVerified=($matched.Count -eq 1 -and $matched[0].active -eq $true)
                }
                $checks += [pscustomobject]@{Path=$path;Status=[int]$response.StatusCode;Code=$code;Classification=$classification;IpRestrictionIndicated=$ip}
            }catch{$checks += [pscustomobject]@{Path=$path;Status='TRANSPORT_FAILED';Code='WITHHELD';Classification='NOT_VERIFIED'}}
            finally{$request.Dispose();if($response){$response.Dispose()}}
        }
    }
    $address=$null
    [pscustomobject]@{CredentialShape=$shape;SenderFormatValid=[Net.Mail.MailAddress]::TryCreate($sender,[ref]$address);Checks=$checks;
        ConfiguredSenderActive=$senderVerified;TransactionalSendPermission='NOT_PROVEN_WITHOUT_PROVIDER_PERMISSION_REVIEW';
        ProposedPublicBaseUrl='https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io';
        LocalPublicBaseUrlMatchesProposal=($values['AssessorOnboarding__PublicBaseUrl'] -ceq 'https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io');
        EmailSent=$false;RecipientCreated=$false;AzureWrites=0;RawProviderDataLogged=$false}
}finally{$client.Dispose();$key=$null;$values=$null}
