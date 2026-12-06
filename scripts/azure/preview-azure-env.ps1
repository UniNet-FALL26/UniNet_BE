[CmdletBinding()]
param([Parameter(Mandatory)][string]$AuditPath)
$ErrorActionPreference='Stop'
$audit=Get-Content -LiteralPath $AuditPath -Raw|ConvertFrom-Json
if($audit.ResourceGroup -ne 'rg-uninet-student' -or $audit.Application.Name -ne 'uninet-backend-api' -or
   $audit.SubscriptionId -ne '395259d2-88e2-44e1-8d0e-4d0c4973fde7'){
    throw 'Unexpected preview target; no changes prepared.'
}
if($audit.SecretValuesFetched -or $audit.AzureMutationsPerformed){throw 'Expected sanitized read-only audit.'}
$storage='Approval required: reuse verified compatible share, or create one regional Storage Account and classic Azure Files share after cost review.'
[pscustomobject]@{
    Mode='PREVIEW_ONLY';CapturedAuditAt=$audit.CapturedAt;Target=$audit.Application.Name;BaselineHealthyRevision=$audit.Application.HealthyRevision
    Preserve=@('Existing Neon/JWT/Docker Hub secret references','Current healthy revision and traffic','Existing business data and GitHub settings')
    Storage=$storage
    Gates=@(
        'Resolve audit ReadGaps and recheck current baseline before any write',
        'Find authoritative existing Data Protection ring: configured local ring currently has zero key files',
        'Verify decryption compatibility without updating OAuth records or generating production keys',
        'Approve storage cost, certificate/PEM secret mounting and staged rollout',
        'Confirm real production Frontend origin and payment return/cancel targets',
        'Verify non-root UID, mount permissions and real image/source provenance',
        'Retain all business-worker flags false; adjustment execution also remains false/default'
    )
    PlannedSecretBindings=@(
        'Preserve ConnectionStrings__UniNet and Jwt__Key secretrefs',
        'GitHub__ClientSecret and GitHubApp__ClientSecret: new scoped secretrefs after approval',
        'GitHubApp__PrivateKeyPath: Linux PEM secret-volume path after approval',
        'GitHub__KeyRingCertificatePath: Linux binary PFX file, not base64 text',
        'GitHub__KeyRingCertificatePassword: secretref after approval',
        'Cloudinary/PayOS/Gemini: only separately approved feature credentials'
    )
    RemoteChangesPerformed=$false;ApplySupported=$false
    IndependentGroupDeployScript='scripts/azure/deploy-azure-env.ps1 (preview default; Apply requires scoped approval)'
    IndependentCloudinarySecretStaging='Available separately from GitHub Data Protection; does not bind environment or restart'
}
