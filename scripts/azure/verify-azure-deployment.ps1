[CmdletBinding()]
param(
    [string]$BaseUrl = 'https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io',
    [string[]]$Origins = @(),
    [string]$OutputPath
)
$ErrorActionPreference='Stop'
$uri=$null
if(![Uri]::TryCreate($BaseUrl,[UriKind]::Absolute,[ref]$uri) -or $uri.Scheme -ne 'https' -or $uri.UserInfo -or $uri.Query -or $uri.Fragment){
    throw 'An HTTPS origin without credentials, query or fragment is required.'
}
$BaseUrl=$BaseUrl.TrimEnd('/')
$checks=foreach($path in @('/health','/health/github/readiness','/api/github/connections','/hubs/workspace')){
    try {
        $response=Invoke-WebRequest -Uri ($BaseUrl+$path) -Method Get -SkipHttpErrorCheck -MaximumRedirection 0 -TimeoutSec 30
        [pscustomobject]@{Path=$path;Status=[int]$response.StatusCode}
    } catch { [pscustomobject]@{Path=$path;Status='NETWORK_OR_REDIRECT_FAILURE'} }
}
$cors=foreach($origin in $Origins){
    $parsed=$null
    if(![Uri]::TryCreate($origin,[UriKind]::Absolute,[ref]$parsed) -or $parsed.UserInfo -or $parsed.Query -or $parsed.Fragment){
        throw 'Invalid CORS probe origin.'
    }
    try {
        $response=Invoke-WebRequest -Uri ($BaseUrl+'/api/auth/login') -Method Options -SkipHttpErrorCheck -MaximumRedirection 0 -TimeoutSec 30 -Headers @{Origin=$origin;'Access-Control-Request-Method'='POST';'Access-Control-Request-Headers'='content-type'}
        [pscustomobject]@{Origin=$origin;Status=[int]$response.StatusCode;OriginAllowed=($response.Headers['Access-Control-Allow-Origin'] -contains $origin);
            CredentialsAllowed=($response.Headers['Access-Control-Allow-Credentials'] -contains 'true')}
    } catch { [pscustomobject]@{Origin=$origin;Status='NETWORK_OR_REDIRECT_FAILURE';OriginAllowed=$false;CredentialsAllowed=$false} }
}
$result=[pscustomobject]@{CapturedAt=[DateTimeOffset]::UtcNow.ToString('o');BaseUrl=$BaseUrl;Checks=@($checks);Cors=@($cors);
    SuccessfulLoginTested=$false;DatabaseReadTested=$false;WebSocketSessionTested=$false;BusinessWritesPerformed=$false}
if($OutputPath){
    $full=[IO.Path]::GetFullPath($OutputPath);[void][IO.Directory]::CreateDirectory((Split-Path -Parent $full))
    [IO.File]::WriteAllText($full,($result|ConvertTo-Json -Depth 6))
}
$result
