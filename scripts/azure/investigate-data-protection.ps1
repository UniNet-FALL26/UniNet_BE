[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$InventoryDll,
    [string]$RepositoryRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [switch]$IncludeFeE2E,
    [switch]$SearchUniNetStores,
    [string]$OutputPath
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'azure-deployment-common.ps1')
Import-UniNetEnvReaders
if(!(Test-Path -LiteralPath $InventoryDll)){throw 'Build the isolated read-only inventory tool first.'}
$local=Read-LocalEnv (Join-Path $RepositoryRoot '.env')
$e2e=Read-LocalEnv (Join-Path $RepositoryRoot '.env.github-app.e2e')
function Resolve-RingPath([string]$Path){
    if(!$Path){return $null}
    if([IO.Path]::IsPathFullyQualified($Path)){return $Path}
    return [IO.Path]::GetFullPath((Join-Path $RepositoryRoot ('UniNet.API/'+$Path)))
}
$candidates=[ordered]@{
    ConfiguredLocal=(Resolve-RingPath $local.Values['GitHub__KeyRingPath'])
    WindowsDefault=(Join-Path $env:LOCALAPPDATA 'ASP.NET/DataProtection-Keys')
    ConfiguredE2E=(Resolve-RingPath $e2e.Values['GitHub__KeyRingPath'])
}
$storeNames=if($SearchUniNetStores){@(Get-ChildItem -LiteralPath $env:LOCALAPPDATA -Directory -Filter 'UniNet*'|ForEach-Object {$_.Name})}else{@('UniNetGitHubAppStep6E2E','UniNetGitHubFrontendE2E','UniNetPhase3E2E')}
foreach($folder in $storeNames){
    $path=Join-Path $env:LOCALAPPDATA $folder
    if(Test-Path -LiteralPath $path){
        $directories=@(Get-ChildItem -LiteralPath $path -Recurse -File -Filter 'key-*.xml' -ErrorAction SilentlyContinue|ForEach-Object{$_.DirectoryName}|Sort-Object -Unique)
        for($i=0;$i -lt $directories.Count;$i++){$candidates[$folder+'_'+$i]=$directories[$i]}
    }
}
$rings=@();$ringMetadata=@()
foreach($area in $candidates.Keys){
    $ids=@();$encrypted=0;$dpapi=0;$plain=0;$cert=0
    $path=$candidates[$area]
    if($path -and (Test-Path -LiteralPath $path -PathType Container)){
        foreach($file in Get-ChildItem -LiteralPath $path -File -Filter 'key-*.xml'){
            $text=[IO.File]::ReadAllText($file.FullName)
            $match=[regex]::Match($text,'<key\s+id="([0-9a-fA-F-]{36})"')
            if($match.Success){$ids += $match.Groups[1].Value}
            if($text -match 'encryptedSecret|EncryptedData'){$encrypted++}else{$plain++}
            if($text -match 'DpapiXmlDecryptor|DpapiNGXmlDecryptor'){$dpapi++}
            if($text -match 'CertificateXmlDecryptor' -or ($text -match 'EncryptedXmlDecryptor' -and $text -match 'X509')){$cert++}
        }
    }
    $rings += @{area=$area;ids=@($ids)}
    $ringMetadata += [pscustomobject]@{Area=$area;KeyFiles=$ids.Count;Encrypted=$encrypted;Plain=$plain;Dpapi=$dpapi;Certificate=$cert;OwnershipProven=$false}
}
$context=New-UniNetArmContext
$app=(Get-UniNetApp $context).Document
Assert-UniNetWorkersOff $app
$binding=@($app.properties.template.containers[0].env|Where-Object name -eq 'ConnectionStrings__UniNet')
if($binding.Count -ne 1 -or !$binding[0].secretRef){throw 'Expected Azure database secret reference.'}
$secretValues=Get-UniNetSecretValues $context
$databaseSecret=@($secretValues|Where-Object name -eq $binding[0].secretRef)
if($databaseSecret.Count -ne 1 -or !$databaseSecret[0].value){throw 'Azure database secret cannot be resolved for read-only target verification.'}
$azureConnection=[string]$databaseSecret[0].value
function Same-DatabaseTarget([string]$Left,[string]$Right){
    try{
        $a=[Data.Common.DbConnectionStringBuilder]::new();$a.set_ConnectionString($Left)
        $b=[Data.Common.DbConnectionStringBuilder]::new();$b.set_ConnectionString($Right)
        $ah=([string]$a['Host']) -replace '-pooler(?=\.)','';$bh=([string]$b['Host']) -replace '-pooler(?=\.)',''
        return $ah -eq $bh -and $a['Database'] -eq $b['Database'] -and $a['Username'] -eq $b['Username']
    }catch{return $false}
}
function Invoke-Inventory([string]$Mode,[string]$Connection){
    $start=[Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true
    $start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    $start.ArgumentList.Add([IO.Path]::GetFullPath($InventoryDll))
    $process=[Diagnostics.Process]::Start($start)
    $process.StandardInput.WriteLine((@{mode=$Mode;connection=$Connection;rings=$rings}|ConvertTo-Json -Depth 8 -Compress))
    $process.StandardInput.Close()
    $output=$process.StandardOutput.ReadToEndAsync();$errors=$process.StandardError.ReadToEndAsync()
    if(!$process.WaitForExit(120000)){ $process.Kill($true);throw 'Read-only inventory deadline exceeded; no write or decryption was attempted.'}
    $text=$output.GetAwaiter().GetResult();[void]$errors.GetAwaiter().GetResult()
    if($process.ExitCode -ne 0){throw 'Read-only database inventory failed; native detail omitted.'}
    return ($text|ConvertFrom-Json -Depth 20)
}
$azureResult=Invoke-Inventory 'AzureNeon' $azureConnection
$sameLocal=Same-DatabaseTarget $azureConnection $local.Values['ConnectionStrings__UniNet']
$localResult=if(!$sameLocal -and (Read-LocalDatabaseMetadata $local.Values['ConnectionStrings__UniNet']).NeonHost){
    Invoke-Inventory 'LocalNeon' $local.Values['ConnectionStrings__UniNet']
}else{$null}
$feResult=$null
if($IncludeFeE2E){
    # Explicitly use the permitted FE clone, never silently substitute original E2E.
    $b=[Data.Common.DbConnectionStringBuilder]::new();$b.set_ConnectionString($e2e.Values['ConnectionStrings__UniNet'])
    $b['Database']='uninet_github_fe_e2e_20261121'
    $feResult=Invoke-Inventory 'FeE2E' $b.get_ConnectionString()
}
$report=[pscustomobject]@{CapturedAt=[DateTimeOffset]::UtcNow.ToString('o');AzureHealthyRevision=$app.properties.latestReadyRevisionName;
    AzureUsesNeon=$true;AzureAndLocalSameLogicalDatabase=$sameLocal;Rings=$ringMetadata;AzureDatabase=$azureResult;SeparateLocalNeon=$localResult;
    FeE2E=$feResult;DecryptionPerformed=$false;AzureResourceWrites=$false;DatabaseWrites=$false;KeyMaterialCopied=$false;
    MetadataMatchDoesNotProvePurposeOrDecryption=$true;ExistingSecretValuesPersisted=$false}
if($OutputPath){
    $full=[IO.Path]::GetFullPath($OutputPath);[void][IO.Directory]::CreateDirectory((Split-Path -Parent $full))
    [IO.File]::WriteAllText($full,($report|ConvertTo-Json -Depth 20))
}
$azureConnection=$null;$secretValues=$null;$databaseSecret=$null;$context=$null
$report
