# UniNet — Deployment blockers resolution after pull

**No Azure configuration writes, secret staging, revision replacement, key export or migrations in this task.** Existing uncommitted changes preserved. This report updates the [previous preflight](./UNINET_ENV_UPDATE_PREFLIGHT_20261126.md); old transport blockers are historical, not the current reason for stopping.

## DEPLOYMENT_DELTA

Source baseline: 178a72f (Azure tooling commit); current HEAD 414bcc0. Pull delta includes 66 files, Assessor contract rendering/online persistence changes and three new migrations. Local .env is ignored, so exact value chronology cannot be reconstructed with git diff; settings below distinguish source additions from existing settings newly populated locally. No secret values are shown.

| Settings | New source / consumed by | Startup vs feature | Current local state | Azure action |
|---|---|---|---|---|
| AssessorOnboarding__CompanyName, CompanyTaxCode, CompanyAddress | New contract options + Generate | Used for contract generation; missing placeholder causes CONTRACT_DETAILS_NOT_CONFIGURED, not startup failure while disabled | Missing/empty | Obtain actual business values before Assessor use; no invented contract content |
| AssessorOnboarding__RepresentativeName, RepresentativePosition | New contract options + Generate | Feature-required template values | Missing/empty | Same; not needed for CORS/Cloudinary |
| AssessorOnboarding__CompanyEmail, CompanyPhone | New contract options + Generate | Feature-required template values | Missing/empty | Same; treat contact data appropriately |
| AssessorOnboarding__MinimumWithdrawalAmount, PaymentProcessingDays | New template options, not Contribution scoring | Feature-required contract content | Missing/empty | Need actual agreed business terms; no defaults invented |
| AssessorOnboarding__TemplatePath, TemplateVersion, SignatureStatement | New Program PostConfigure fallback/bundled Vietnamese template | Defaults apply in new source; other enabled-feature validation remains | Empty | Do not copy Windows paths; new source/image required to get new bundled default |
| AssessorOnboarding__FontPath, StoragePath, KeyRingPath | Existing contract/DP settings | Enabled-feature requirements; setting KeyRingPath also changes global DP registration regardless of feature flag | Not deployment-ready | Do not deploy blindly |
| AssessorOnboarding__MailProvider | Existing Program chooses registered sender at startup | Defaults Smtp; Brevo accepted; unsupported value throws even if disabled | Brevo | Binding requires new revision; retain Enabled=false |
| AssessorOnboarding__Brevo__ApiKey, From | Existing AssessorBrevoSender | Required by enabled Brevo validation; sender used only on send | SET; sender syntax valid | Can technically stage new secrets without restart after verification/approval; live checks denied, not applied |
| AssessorOnboarding__Smtp__* | Existing alternative SMTP sender | Enabled Smtp validation, not selected Brevo path | SET except empty pickup directory | Do not deploy unused alternative credentials |
| AssessorOnboarding__PublicBaseUrl | Activation/contract services generate Backend static HTML links | Feature-required; new binding requires revision | Does not match Azure | Proposed exact Azure root below |
| Cors__Origins__0 | Existing global Frontend policy | Startup-loaded policy | localhost:8081 | One-env scoped rollout; requires restart safety/approval |
| Cloudinary__CloudName, ApiKey, ApiSecret | Existing image-storage implementation | Feature credentials; no upload in this task | SET; fresh authenticated ping PASS | Ready for new-version secret staging approval, no revision for staging |
| GitHub callbacks | Existing OAuth/App services | Feature config | Local values still Render | Azure values already correct: retain, do not rewrite |
| GitHub/App credentials, local key/certificate paths, return targets | Existing GitHub services/validators | Key paths can affect startup global provider; App enabled validation is HTTPS-only | Not Azure-compatible as a complete block | Blocked; preserve OFF flags and current Azure callbacks |
| Neon/JWT/registry and feature flags | Existing protected settings | Startup/security | Local GitHub App/Sync true differs from approved OFF scope | Do not import local values |
| Gemini key/model; LiveKit | Existing integrations | Feature-specific | Gemini set/not provider-tested; LiveKit missing | Separate scopes; not blockers for CORS |

New migrations in pull (not applied): 20261125070349_AllowAutomaticVerificationAssignments, 20261125090000_EnableProjectHubModeration, 20261125143000_PersistAssessorContractOnline. Latest-image rollout must verify schema compatibility separately; no assumption that healthy old image proves latest source compatibility.

[Grouped pending configuration](./AZURE_PENDING_GROUPS_20261126.json) contains only public values/secret names, no secret contents. Appending a local .env does not update Azure; do not upload the complete file.

## DATA_PROTECTION

### Effective repository evidence

Read-only logs of current revision 0000003 contain the Data Protection warning **Storing keys in a directory** referencing /home/app/.aspnet/DataProtection-Keys and a **No XML encryptor configured** warning. No explicit GitHub/Assessor key-ring env override is present. This confirms the directory is used by a runtime Data Protection repository, beyond the prior filesystem-only candidate observation. Raw logs were kept in RAM and not printed.

Filesystem metadata from prior successful live probe: UID 1654, one candidate key, zero encrypted-XML markers. Effective source registration is shared IDataProtectionProvider. Source sets application name UniNet.GitHubIntegration; setting AssessorOnboarding:KeyRingPath later would override path and set application name **UniNet**. Do not introduce that setting as an innocuous feature option. Exact deployed DLL/source parity remains unverified, so do not equate repository evidence with proof of every runtime purpose/discriminator.

### Historical keys

Extended metadata-only search covered configured local/E2E rings, Windows default ring and all current-user LocalAppData directories named UniNet*. Also searched key filenames in the repository/artifacts; no additional copies found there. Database-only backup files are not presumed to contain filesystem rings.

- Windows default: four DPAPI-encrypted keys, ownership not proven.
- E2E: one certificate-encrypted key, repeated references may point to the same directory.
- All candidates matched **zero** of the four required IDs.
- Fresh production Neon inventory: six protected Assessor values / four required IDs; GitHub protected values zero. READ ONLY transaction; no Unprotect, no record changes.

No conclusion of permanent loss or corrupted ciphertext. Other historical hosts/operator backups are not available in this session and remain possible sources. Do not copy E2E keys into production or reset records.

### Current ring preservation

**Not backed up yet.** No key XML was exported. Prepared the exact [backup approval scope](./RUNTIME_KEY_BACKUP_APPROVAL_20261126.json): read regular files from the current ring via authenticated TLS console, hold source bytes only in bounded memory, encrypt immediately with Windows CurrentUser DPAPI into an ACL-protected LocalAppData directory outside Git, verify byte equality in RAM after approved capture. No Azure-side filesystem write, restart, database decryption or resource creation.

[Local envelope receiver](../../scripts/azure/key-backup-envelope.ps1) and guarded backup mode in [runtime probe](../../scripts/azure/probe-runtime-keyring.ps1) are implemented. The [fixed exporter](../../scripts/azure/export-runtime-keyring.sh) accepts one currently reviewed key and bounded revocation files; rejects symlinks/unexpected names/count drift. Receiver validates regular-file tar entries without extracting XML, encrypts before writing, disables inherited ACLs, permits only CurrentUser/SYSTEM, rejects reparse points/overwrite, then verifies byte restoration in RAM. Backup mode requires explicit ApproveKeyMaterialExport, reviewed ExpectedHealthyRevision and ShouldProcess; it was **not executed on production**.

**6 synthetic fixtures PASS**: DPAPI roundtrip, no fixture cleartext in envelope, tamper rejection, private encrypted file restoration, unapproved export blocked before network, invalid archive rejected. Synthetic file fixture removed. This is not a production backup or full platform restoration proof. Live exporter/production capture awaits approval; no actual key material was exported.

Review-only preview (replace placeholder with freshly reviewed revision, not an invented ID):

    ./scripts/azure/probe-runtime-keyring.ps1 -BackupCurrentRing -ApproveKeyMaterialExport -ExpectedHealthyRevision '<fresh-reviewed-revision>' -WhatIf

DPAPI backup requires the same Windows user profile. It is a first preservation copy, not sufficient machine-loss resilience by itself; recovery escrow/portable encrypted second copy needs a separately agreed protected destination. Do not claim restart safety until real capture/restore/persistence is verified.

### Durable storage

Azure Files is compatible with existing PersistKeysToFileSystem. Retain prior proposed Standard_LRS account/share plan and /mnt/uninet/github-keyring mount; no provider registration/resource/mount created. Required sequence: preserve current ring → approve storage cost/resource → configure and verify UID/GID permissions → transfer approved ring/cert dependencies → isolated synthetic persistence/replacement rehearsal → validate provider compatibility → approve production replacement. Do not mount an empty ring or silently switch application discriminator.

No provider registration/business-source change is made in this task; no claim that historical ciphertext decryption works. If provider isolation is later approved, use existing compatibility plan and focused tests before deployment.

## BREVO

[Read-only readiness script](../../scripts/azure/check-brevo-readiness.ps1) uses exactly official GET account and sender endpoints; no POST/send or recipient creation exists in it.

| Check | Result |
|---|---|
| Credential shape | API-key-like, not SMTP-key-like; syntax is not authentication proof |
| Sender syntax | Valid; address not disclosed |
| GET /v3/account | 403, structured code permission_denied |
| GET /v3/senders | 403, structured code permission_denied |
| IP restriction indication in returned message | Not observed; actual IP policy not accessible |
| Configured sender active | Not verified |
| Transactional send permission | Not verified; no test email sent |

Source correctly uses api-key header with HTTP POST /v3/smtp/email; SMTP password is not an interchangeable REST API credential. Account resource permissions differ from Transactional email permissions. Brevo documents Transactional email **All** for sending; Account Read is not proof of send authorization and a denied account GET alone does not prove invalid credentials. Sender-read denial also does not prove a send attempt would fail. Need owner review of key permissions, sender/domain validation and authorized IP rules in Brevo; no permission/IP settings changed by agent. Actual Azure egress authorization is not proven by a local-machine check.

The correct deployment value is:

    AssessorOnboarding__PublicBaseUrl=https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io

This is Backend origin, not Frontend: source builds /assessor-onboarding/contract.html and /assessor-onboarding/activate.html links served by Backend static files. The HTTPS Azure root without path/query is source-compatible. It is normalized in the reviewed proposal, not in local .env or Azure runtime. Retain AssessorOnboarding__Enabled=false.

## AZURE

- Changes staged/applied: **none**, no specific remote-write approval in this prompt.
- Last healthy/latest revision: **uninet-backend-api--0000003**, image docker.io/trangtanduoc/uninet-api:1.0 (mutable tag, source/digest parity not proven).
- Last fresh app metadata: 3 secrets, 16 env entries, one ready replica; workers-off/protected-reference checks PASS.
- Existing GitHub callbacks remain Azure, not local dotenv Render values.
- Cloudinary fresh authenticated GET ping PASS, no upload.
- CORS unchanged; health/CORS HTTP status recorded in final verification below. No real login/refresh performed while CORS blocked.

## NEXT_ACTIONS

1. **Specific approval needed now:** export only the current ring key/revocation files into the encrypted protected local backup described in the approval JSON. No Azure config/restart or production-record decryption included. Capture guards are prepared; pin/review the fresh revision before execution and verify actual backup. Do not mark synthetic envelope tests as preservation.
2. **Independently ready for approval:** stage exactly three Cloudinary secrets named in the grouped JSON (version 20261126), preserving existing secrets and all bindings. This does not enable uploads or create a revision. Fresh preflight still required immediately before write.
3. Brevo owner: review actual key resource permissions and IP/sender policy; do not grant broad account access merely to make a diagnostic GET pass. No test email unless separately authorized.
4. After backup evidence, approve storage/persistence/rehearsal as a separate cost/data-transfer scope. The four historical IDs still require investigation; no approval to discard them is requested.
5. Only after restart safety, digest/source/schema compatibility and rollback checks: approve the one-binding CORS replacement. No GitHub/Assessor enablement, migrations or business jobs included.

No remote writes, production decryption, scoring, publication, commit/push. Existing uncommitted work retained.

## Final verification

- Source build PASS using isolated %LOCALAPPDATA%/UniNetAzureBuild20261126 artifacts: **0 errors / 8 warnings**. First --no-restore attempt lacked assets in the new isolated folder; normal restore/build resolved that setup issue. No application process or migration was run by the build.
- **32 unique fixture cases PASS / 0 FAIL / 0 SKIP**: 19 existing deployment guards, 7 isolated deploy-workflow cases, 6 synthetic backup/envelope cases. Reruns not double-counted. No actual key export or production restoration test is counted.
- Backup -WhatIf PASS without network/export; PowerShell AST, POSIX shell syntax and git diff --check PASS. No Azure Files/mount persistence or actual live exporter execution yet.
- Metadata-mode regression after backup-mode preparation: METADATA_READ, current revision 0000003, UID 1654, one key at expected path, key export false, restart proof false.
- Final app read: latest/healthy **0000003**, **3 secrets / 16 env entries**, workers-off guard PASS.
- GET /health **200**; localhost:8081 login OPTIONS **204 without Allow-Origin**, still blocked. No real login/refresh or SignalR authenticated handshake attempted.

## References

- [Brevo permission resources and send access](https://help.brevo.com/hc/en-us/articles/40158277171474-About-API-key-permissions)
- [Brevo IP security](https://developers.brevo.com/docs/ip-security)
- [Brevo sender management](https://developers.brevo.com/docs/sender-creation-and-management)
- [Assessor contract generation source](../../UniNet.Application/Services/AssessorContractFiles.cs)
- [Data Protection registration](../../UniNet.API/Program.cs)
