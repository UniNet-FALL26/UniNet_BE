# Offline fixtures only: no Azure or database connection.
$ErrorActionPreference='Stop'
$path=Join-Path $PSScriptRoot 'audit-azure-env.ps1'
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Audit script parse failed.'}
foreach($name in @('Read-LocalEnv','Presence','Read-State','Read-LocalDatabaseMetadata')){
    $function=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true)
    if(!$function){throw 'Required audit function missing.'}
    . ([scriptblock]::Create($function.Extent.Text))
}
$passed=0
function Check([bool]$Condition,[string]$Name){if(!$Condition){throw "FAIL: $Name"};$script:passed++;Write-Output "PASS: $Name"}
$secret='SYNTHETIC-AUDIT-FIXTURE-NOT-A-CREDENTIAL'
$metadata=Read-LocalDatabaseMetadata ("Host=ep-fixture.neon.tech;Port=5432;Database=fixture;Username=fixture;Password=$secret;SSL Mode=Require")
Check ($metadata.NeonHost -and $metadata.TlsExplicit -and !$metadata.Connected) 'Neon structure parsed without connecting'
Check (($metadata|ConvertTo-Json -Compress) -notmatch [regex]::Escape($secret)) 'Connection metadata never emits credential text'
Check ((Read-LocalDatabaseMetadata 'Host=127.0.0.1;Database=fixture').NeonHost -eq $false) 'Local target is not mistaken for Neon'
Check ((Read-State 'GitHubApp__PrivateKeyPath' 'C:/private/fixture.pem' $true) -eq 'INVALID') 'Windows credential path rejected for Linux'
Check ((Read-State 'Jwt__Key' 'short' $false) -eq 'INVALID') 'Short JWT key classified invalid without output'
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('uninet-azure-audit-'+[Guid]::NewGuid().ToString('N')+'.env')
try{
    [IO.File]::WriteAllText($fixture,"FLAG=false" + [Environment]::NewLine + "export FLAG='true'" + [Environment]::NewLine)
    $parsed=Read-LocalEnv $fixture
    Check ($parsed.Values.FLAG -eq 'true' -and $parsed.Duplicates -contains 'FLAG') 'Dotenv last assignment wins and duplicate is recorded'
}finally{Remove-Item -LiteralPath $fixture -ErrorAction SilentlyContinue}
"TOTAL: $passed PASS, 0 FAIL"
