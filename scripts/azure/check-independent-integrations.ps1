[CmdletBinding()]
param(
    [string]$RepositoryRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [string]$ApplicationAssemblyDirectory,
    [string]$OutputPath
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
Import-UniNetEnvReaders
$values=(Read-LocalEnv (Join-Path $RepositoryRoot '.env')).Values
$report=[ordered]@{CapturedAt=[DateTimeOffset]::UtcNow.ToString('o');Cloudinary='MISSING';GitHubAppJwt='NOT_TESTED';GitHubAppIdMatches=$false;
    GitHubPermissions=$null;GeminiCredential=if($values['Gemini__ApiKey']){'SET_NOT_PROVIDER_TESTED'}else{'MISSING'};
    LiveKitCredential=if(($values['LIVEKIT_API_KEY'] -or $values['LiveKit__ApiKey']) -and ($values['LIVEKIT_API_SECRET'] -or $values['LiveKit__ApiSecret'])){'SET_NOT_PROVIDER_TESTED'}else{'MISSING'};
    UploadsPerformed=$false;OAuthConsentPerformed=$false;GitHubEventsCreated=$false;AzureWrites=$false}
$handler=[Net.Http.HttpClientHandler]::new();$handler.AllowAutoRedirect=$false
$client=[Net.Http.HttpClient]::new($handler);$client.Timeout=[TimeSpan]::FromSeconds(30)
try{
    if($values['Cloudinary__CloudName'] -match '^[A-Za-z0-9_-]+$' -and $values['Cloudinary__ApiKey'] -and $values['Cloudinary__ApiSecret']){
        $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,'https://api.cloudinary.com/v1_1/'+$values['Cloudinary__CloudName']+'/ping')
        $basic=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($values['Cloudinary__ApiKey']+':'+$values['Cloudinary__ApiSecret']))
        $request.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Basic',$basic)
        try{
            $response=$client.Send($request)
            $json=$response.Content.ReadAsStringAsync().GetAwaiter().GetResult()|ConvertFrom-Json
            $report.Cloudinary=if($response.IsSuccessStatusCode -and $json.status -eq 'ok'){'READ_ONLY_PING_PASS'}else{'PROVIDER_REJECTED'}
        }catch{$report.Cloudinary='NETWORK_OR_PROVIDER_FAILURE'}
        finally{$request.Dispose();if($response){$response.Dispose()}}
    }
    if($ApplicationAssemblyDirectory -and $values['GitHubApp__ClientId'] -and $values['GitHubApp__PrivateKeyPath']){
        try{
            foreach($file in @('Microsoft.IdentityModel.Abstractions.dll','Microsoft.IdentityModel.Logging.dll','Microsoft.IdentityModel.Tokens.dll','System.IdentityModel.Tokens.Jwt.dll','UniNet.Application.dll')){
                [void][Reflection.Assembly]::LoadFrom((Join-Path $ApplicationAssemblyDirectory $file))
            }
            $jwt=[UniNet.Application.Services.GitHubAppJwt]::Create($values['GitHubApp__ClientId'],[IO.File]::ReadAllText($values['GitHubApp__PrivateKeyPath']),[DateTimeOffset]::UtcNow)
            $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,'https://api.github.com/app')
            $request.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$jwt)
            $request.Headers.UserAgent.ParseAdd('UniNet-ReadOnly-Configuration-Audit')
            $request.Headers.Accept.ParseAdd('application/vnd.github+json')
            $response=$client.Send($request)
            $json=$response.Content.ReadAsStringAsync().GetAwaiter().GetResult()|ConvertFrom-Json
            $report.GitHubAppJwt=if($response.IsSuccessStatusCode){'READ_ONLY_APP_PASS'}else{'PROVIDER_REJECTED'}
            $report.GitHubAppIdMatches=($response.IsSuccessStatusCode -and [string]$json.id -eq [string]$values['GitHubApp__AppId'])
            if($response.IsSuccessStatusCode){$report.GitHubPermissions=$json.permissions}
        }catch{$report.GitHubAppJwt='NETWORK_OR_LOCAL_HELPER_FAILURE'}
        finally{if($request){$request.Dispose()};if($response){$response.Dispose()};$jwt=$null}
    }
}finally{$client.Dispose()}
if($OutputPath){
    $full=[IO.Path]::GetFullPath($OutputPath);[void][IO.Directory]::CreateDirectory((Split-Path -Parent $full))
    [IO.File]::WriteAllText($full,($report|ConvertTo-Json -Depth 6))
}
$report
