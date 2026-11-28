# Phase C actual execution — existing root credentials approved

Date 2026-11-28; Gemini intent/STOP time approximately 04:02 UTC. This section supersedes the historical rotation/approval blockers below. The user explicitly authorized existing root ENV credentials and all named Phase C groups without another per-group approval. **Exposure alone is no longer a deployment blocker; rotation is deferred by operator decision, not enforced by Agent.** No credentials were rotated or replaced.

## Writes actually performed and reconciled

**One Gemini secret-only PATCH submitted** through the existing Windows controller. No ENV, template, image, flags, volumes, traffic or scale change was requested. No retry followed the STOP.

| Item | Actual result |
|---|---|
| Credential source | Root .env only; git check-ignore confirmed ignored; selected values held in RAM, never emitted |
| Gemini provider verification | GET v1beta/models/gemini-3.8-flash using key header: HTTP200, exact model matches |
| Controller fixture tests | 21 PASS; no Azure calls in fixtures |
| Fresh preview | PREVIEW_PREFLIGHT_PASS, revision0000003, candidate absent/unreferenced, one new secret/no bindings |
| Fixed Windows Gemini operation state | No prior operation lock/intent detected at prescribed location before invocation; no alternate directory/name used |
| PATCH scope | Existing six secret values read into RAM and merged with only uninet-gemini-apikey-20261127r1 |
| Controller outcome | STOP_RECONCILE_NO_REPLAY at VERIFY_PERSISTENCE_AND_RUNTIME, source line81, writeMayHaveBeenSubmitted=true |
| Exact failed condition | Serialized returned secret list did not match submitted merged list at that immediate check |
| Reconciliation | Secret exists, exact case-sensitive value match to root Gemini__ApiKey in RAM, candidate ENV bindings0 |
| Existing secrets | All six original names remain; no intentional overwrite/deletion; original values were included in submitted body |
| Value preservation limit | Original pre-PATCH values were not retained beyond the stopped process; independent post-hoc byte equality for all six cannot be established from the journal alone |
| Root cause | NOT_CONFIRMED. Later reconstruction comparison of current seven values with current six + root Gemini was equal. This does not establish whether immediate read consistency or another difference caused the original mismatch |
| Baseline/post-check | latest/ready uninet-backend-api--0000003, Healthy/active, health200, no volumes, env count16, no competing RG deployment detected |
| Flags | Master/App/validation/Sync/manual/scoped OFF; no activation |
| Data Protection | No key/XML/PFX/password/path/registration access or change |

**Gemini status: DEPLOYED_SECRET_ONLY — value verified/unbound; operation remains STOP pending recovery of the post-write preservation check.** Do not mislabel this as a clean controller PASS or full Gemini E2E. No other group write was attempted after the unresolved preservation guard. Provider reads/reconciliation do not mutate Production configuration.

The original four Gemini event files and operation.lock remain intact in the fixed protected local deployment-state location: PREFLIGHT, WRITE_INTENT, VERIFY_PERSISTENCE_AND_RUNTIME, then STOP. No history deleted, edited, reset or replayed. Existing Cloudinary STOP history was not replayed.

## Current authoritative inventory

The prior BLOCKED_MISSING_SECURE_INPUT/NEEDS_ROTATION classifications below are historical. Root presence has now been directly checked; not equivalent to provider authentication.

| Env Name | Secret Name | Existing/New | Provisioned | Bound | Current status / blocker |
|---|---|---|---|---|---|
| ConnectionStrings__UniNet | neon-connection | Existing | YES | YES | ALREADY_CONFIGURED; preserve; rotation deferred, not a current gate |
| Jwt__Key | jwt-signing-key | Existing | YES | YES | ALREADY_CONFIGURED; preserve; rotation deferred, not a current gate |
| Cloudinary__CloudName | uninet-cloudinary-cloudname-20261127p1 | Existing | YES | NO | READY_FOR_BINDING; BLOCKED_BY_DP rollout |
| Cloudinary__ApiKey | uninet-cloudinary-apikey-20261127p1 | Existing | YES | NO | READY_FOR_BINDING; BLOCKED_BY_DP rollout |
| Cloudinary__ApiSecret | uninet-cloudinary-apisecret-20261127p1 | Existing | YES | NO | READY_FOR_BINDING; BLOCKED_BY_DP rollout |
| Gemini__ApiKey | uninet-gemini-apikey-20261127r1 | NEW | YES | NO | DEPLOYED_SECRET_ONLY; exact RAM match, STOP journal retained |
| Gemini__PortraitModel | — | Public | N/A | NO | Source/model verified gemini-3.8-flash; BLOCKED_BY_DP binding |
| PayOS__ClientId | uninet-payos-clientid-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT via PAYOS_CLIENT_ID; format PASS; controller preservation gate unresolved |
| PayOS__ApiKey | uninet-payos-apikey-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT via PAYOS_API_KEY; nonempty; provider auth NOT_VERIFIED; controller gate |
| PayOS__ChecksumKey | uninet-payos-checksumkey-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT via PAYOS_CHECKSUM_KEY; 64-hex check PASS; controller gate |
| GitHub__ClientId | uninet-github-clientid-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT, public ID shape PASS; controller gate |
| GitHub__ClientSecret | uninet-github-clientsecret-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT, syntax PASS; auth NOT_VERIFIED without OAuth exchange; controller gate |
| GitHubApp__AppId | — | Public input | N/A | NO | ROOT_ENV_PRESENT, positive integer; App registration verification blocked by missing PEM |
| GitHubApp__ClientId | uninet-githubapp-clientid-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT, syntax PASS; controller gate |
| GitHubApp__ClientSecret | uninet-githubapp-clientsecret-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT, syntax PASS; auth NOT_VERIFIED; controller gate |
| GitHubApp__WebhookSecret | uninet-githubapp-webhooksecret-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT, nonempty; provider secret match NOT_VERIFIED; controller gate |
| GitHubApp__PrivateKeyPem / PrivateKeyPath | — | Missing input | NO | NO | Both empty in root; BLOCKED_MISSING_ROOT_ENV_CREDENTIAL, no PFX/private key fallback |
| AssessorOnboarding__Brevo__ApiKey | uninet-assessor-brevo-apikey-20261127r1 | New candidate, not created | NO | NO | ROOT_ENV_PRESENT; account-read HTTP403, auth/scope NOT_VERIFIED; controller gate |
| AssessorOnboarding__Smtp__* | — | Unused | N/A | NO | NOT_REQUIRED; root MailProvider=Brevo |
| GitHub/GitHubApp callbacks | — | Existing public | N/A | YES | ALREADY_CONFIGURED, Azure URLs unchanged |
| ReturnTargets, CORS, mail public settings, Payments URLs | — | Public prepared | N/A | NO | BLOCKED_BY_DP rollout; FE callback/payment404 remains independent |

Registry secret dockerio-trangtanduoc remains present and unchanged by request. PayOS canonical keys were absent and legacy root aliases present, so existing controller mapping matches reviewed source null-coalescing precedence. No E2E values or credentials from chat were substituted. No duplicate selected credential keys found in root.

Brevo403 is not proof the credential is wrong: account-read permission/IP restrictions can differ from transactional email authorization. No SMTP/email/send/recipient mutation used to test it. GitHub App GET-only verifier failed because no PEM source exists, not a claimed provider credential rejection. PayOS syntax checks do not prove merchant authentication; no payment created or transaction inspected. Credentials with syntax PASS are not mislabeled PROVIDER_AUTH_VERIFIED.

## Remaining work and recovery boundary

1. Resolve the existing Gemini post-write preservation guard **read-only first**. Need recoverable original per-secret comparison evidence, or a reviewed controller/recovery adjustment with explicit acknowledgment of the original evidence gap. Do not delete the lock, overwrite the journal, replay Gemini or choose a new version/path to bypass it. No additional secret group is written while old-value preservation remains unresolved.
2. No repeated credential rotation approval is needed: the latest user authorization covers all named Phase C groups. What remains is a technical reconciliation/controller limitation and provider-specific verification, not historical exposure. No request to paste secret values into chat.
3. For App PEM, operator must supply the legitimate GitHub App PEM securely in a supported root config source (not DP PFX). For Brevo, operator/provider can clarify account-read restrictions; do not infer API key invalidity from403 or send real mail.
4. ENV rollout remains unapproved and operator-owned DP preservation remains pending. Agent changes no DP settings and performs no DP tests. Prepared bindings remain in the source-contract sections below; source parity and FE404 gates are unchanged.

Phase C result: **PARTIAL — Gemini persisted; remaining writes STOPPED_FOR_RECONCILIATION.** Phase D: NOT_APPROVED/BLOCKED_BY_DP. No secret bound, feature enabled, image/source changed, database accessed or restart performed. Final read-only preflight still PASS; document checks recorded in delivery.

---

# Historical execution — remaining integration ENV/secrets, operator-owned DP

Date 2026-11-28. This section supersedes historical Agent assignments below. **The operator now owns Data Protection. Agent does not read, move, test or modify the real ring, PFX, its paths/password or Assessor path.**

## Actual execution result

- Fresh CLI GET preflight PASS: expected Enabled subscription/RG/app, latest/ready revision0000003, Healthy/active; six secret names, no volumes; no nonterminal RG deployment; repeated full template/configuration stable.
- DB/JWT ENV refs unchanged. Registry passwordSecretRef freshly confirmed dockerio-trangtanduoc. Master workers, GitHub App/validation, Sync/manual/scoped flags false.
- Public health200. Vercel /github/callback, /payment/success and /payment/cancel each HTTP404 in fresh read-only GETs. Corresponding local FE routes exist; deployed routing/source parity unverified. FE untouched.
- **New secrets provisioned: 0. ENV mutations: 0. Azure writes: 0.** No rotated/confirmed secure input has been supplied since exposure and no required separate per-group write approval is inferred. No root/E2E ENV values or Azure secret values read to work around that absence.
- ENV binding remains BLOCKED_BY_DP under the user's Phase3 instruction. This does not prevent independent unbound secret staging once its secure input and separate approval pass.
- Before/after: revision uninet-backend-api--0000003. Final GET confirmed exactly the same six secret names and DB/JWT refs; master/App/validation/Sync/Assessor/VerificationWorker flags all false; health200. No Backend source edit, image build/publish, restart, scale, traffic change, database call, migration, DP access or activation in this task.

## Source contracts and deployed-image limits

- [PayOSPaymentProvider.cs](../../UniNet.Application/Services/PayOSPaymentProvider.cs#L19) reads PayOS:ClientId/ApiKey/ChecksumKey first, then PAYOS_* only when canonical value is null. Empty canonical values do not fall back. Prepare canonical ENV, not both sets. Actual deployed contract parity remains NOT_VERIFIED: image is mutable :1.0; an anonymous registry manifest read failed with HTTPError, no digest/source attestation obtained, no retry/publish. Do not bind PayOS until parity is evidenced.
- [GeminiPortraitProcessor.cs](../../UniNet.API/Services/GeminiPortraitProcessor.cs#L24) uses Gemini:PortraitModel, default gemini-3.8-flash, and v1beta/interactions. [Official Google documentation](https://aistudio.google.com/docs/models/gemini-3.8-flash) confirms the model code, image input and structured output. Account entitlement, actual key authentication and portrait E2E remain NOT_VERIFIED. No alternate model selected or API key/business image sent.
- [PaymentOptions.cs](../../UniNet.Application/Services/PaymentOptions.cs) reads Payments:ReturnUrl/CancelUrl separately. HTTPS /payment/success and /payment/cancel are candidates matching local FE routes, but live404 prevents readiness. No transaction created.
- [GitHubPrivateKeyConfiguration.cs](../../UniNet.API/Services/GitHubPrivateKeyConfiguration.cs) supports direct PrivateKeyPem or the explicit PrivateKeyPath loader. A legitimate PEM secretRef can supply PrivateKeyPem; arbitrary ENV aliases cannot replace it. No PEM read/staged.
- [AssessorBrevoSender.cs](../../UniNet.API/Services/AssessorBrevoSender.cs) uses AssessorOnboarding:Brevo:ApiKey/From when MailProvider=Brevo. SMTP is unnecessary then; no email sent. PublicBaseUrl remains Azure backend origin, no Render.
- [MeetingService.cs](../../UniNet.Application/Services/MeetingService.cs#L90) requires HTTPS Jitsi origin. Local appsettings already supplies https://meet.jit.si/; no override necessary unless deployed default differs. Deployed default parity unverified; no meeting created.

## Per-variable inventory

READY_FOR_BINDING means a reference can be prepared, not that activation is approved. Proposed names are not created/reserved resources. None is DEPLOYED_SECRET_ONLY in this execution; prior Cloudinary staging is existing state.

| Env Name | Secret Name | Existing/New | Provisioned | Bound | Status / Blocker |
|---|---|---|---|---|---|
| ConnectionStrings__UniNet | neon-connection | Existing | YES | YES | ALREADY_CONFIGURED; NEEDS_ROTATION assessment; preserve, no overwrite |
| Jwt__Key | jwt-signing-key | Existing | YES | YES | ALREADY_CONFIGURED; NEEDS_ROTATION assessment; no session-affecting rotation |
| Cloudinary__CloudName | uninet-cloudinary-cloudname-20261127p1 | Existing | YES | NO | READY_FOR_BINDING; BLOCKED_BY_DP |
| Cloudinary__ApiKey | uninet-cloudinary-apikey-20261127p1 | Existing | YES | NO | READY_FOR_BINDING; DP and exposure assessment |
| Cloudinary__ApiSecret | uninet-cloudinary-apisecret-20261127p1 | Existing | YES | NO | READY_FOR_BINDING; DP and exposure assessment; never overwrite/replay |
| Gemini__ApiKey | uninet-gemini-apikey-20261127r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; retain prior intent/lock, no replay |
| Gemini__PortraitModel | — | Public | N/A | NO | BLOCKED_BY_DP; gemini-3.8-flash code verified, account/image parity unverified |
| PayOS__ClientId | uninet-payos-clientid-20261128r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; registration input/image parity |
| PayOS__ApiKey | uninet-payos-apikey-20261128r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; rotated key/image parity |
| PayOS__ChecksumKey | uninet-payos-checksum-20261128r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; rotated checksum/image parity |
| Payments__ReturnUrl | — | Public candidate | N/A | NO | BLOCKED_BY_DP; https://uninet-pearl.vercel.app/payment/success returns404 |
| Payments__CancelUrl | — | Public candidate | N/A | NO | BLOCKED_BY_DP; https://uninet-pearl.vercel.app/payment/cancel returns404 |
| GitHub__ClientId | — | Public registration input | N/A | NO | BLOCKED_BY_DP; confirm current registration |
| GitHub__ClientSecret | uninet-github-oauth-clientsecret-20261128r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; rotate/confirm |
| GitHub__CallbackUrl | — | Existing public | N/A | YES | ALREADY_CONFIGURED; Azure callback unchanged |
| GitHub__ReturnTargets__expoWeb | — | Public | N/A | NO | BLOCKED_BY_DP; agreed callback return currently404 |
| GitHubApp__AppId | — | Public registration input | N/A | NO | BLOCKED_BY_DP; confirm current registration |
| GitHubApp__ClientId | — | Public registration input | N/A | NO | BLOCKED_BY_DP; confirm current registration |
| GitHubApp__ClientSecret | uninet-githubapp-clientsecret-20261128r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; rotate/confirm |
| GitHubApp__WebhookSecret | uninet-githubapp-webhooksecret-20261128r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; coordinate provider rotation |
| GitHubApp__CallbackUrl | — | Existing public | N/A | YES | ALREADY_CONFIGURED; Azure callback unchanged |
| GitHubApp__ReturnTargets__web | — | Public | N/A | NO | BLOCKED_BY_DP; agreed Vercel root |
| GitHubApp__ReturnTargets__e2e | — | Public alias | N/A | NO | BLOCKED_BY_DP; same Vercel root, never E2E credentials |
| GitHubApp__PrivateKeyPem | Not selected | Missing verified secret | NO | NO | BLOCKED_MISSING_SECURE_INPUT; valid PEM source/contract required |
| AssessorOnboarding__MailProvider | — | Public | N/A | NO | BLOCKED_BY_DP; Brevo proposed, feature stays disabled |
| AssessorOnboarding__PublicBaseUrl | — | Public | N/A | NO | BLOCKED_BY_DP; Azure backend origin |
| AssessorOnboarding__Brevo__ApiKey | uninet-assessor-brevo-apikey-20261128r1 | New candidate | NO | NO | BLOCKED_MISSING_SECURE_INPUT; rotate/confirm |
| AssessorOnboarding__Brevo__From | — | Public sender | N/A | NO | BLOCKED_BY_DP; sender provider approval unverified |
| AssessorOnboarding__Smtp__* | — | Unused under Brevo | N/A | NO | NOT_REQUIRED; do not stage unused exposed password |
| Cors__Origins__<merge-index> | — | Public | N/A | NO | BLOCKED_BY_DP; merge Vercel origin, preserve existing legitimate origins |
| Jitsi__BaseUrl | — | Source default | N/A | NO | NOT_REQUIRED if deployed https://meet.jit.si/ default matches |
| GitHubApp__Enabled / ValidateDeployment | — | Existing public | N/A | YES | ALREADY_CONFIGURED false; preserve |
| GitHubSync__Enabled / ManualEnqueueEnabled / ScopedManual__Enabled | — | Existing public | N/A | YES | ALREADY_CONFIGURED false; preserve |
| BackgroundWorkers__Enabled | — | Existing public | N/A | YES | ALREADY_CONFIGURED false; preserve |

Registry secret dockerio-trangtanduoc exists and remains referenced; no overwrite/value read. AssessorOnboarding__Enabled and VerificationWorker__Enabled names exist; preserve and verify OFF at final preflight. LiveKit/Firebase/Google are outside this narrowed request and have no newly confirmed secure input; no substituted examples/E2E credentials.

Exposed values require rotation/confirmation before reuse. No equality between pasted values and current Azure secrets is assumed. Cloudinary values are not overwritten: if exposure remediation is needed, it requires a separately approved new version. Preserve original Cloudinary STOP journal and all Gemini intents. New candidate names cannot bypass an unresolved lock/history.

## Prepared execution diff and safe-input handoff

The table above is the reviewed per-group diff: add only missing integration env/refs, preserve core DB/JWT/registry and current flags, retain Azure callbacks, merge CORS. No whole-array ENV replacement or full YAML missing existing settings. Omit all operator-owned DP settings from Agent mutation. No source/image redeploy solely for ENV.

Public target map remains OAuth expoWeb=https://uninet-pearl.vercel.app/github/callback; App web/e2e=https://uninet-pearl.vercel.app; assessor public origin=https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io. Payment HTTPS candidates above remain unready until route verification. Do not deploy localhost/Render or invent business inputs.

1. Operator rotates/confirms desired provider credentials and stores new values privately in root .env on Windows, outside Git. Confirm only group names/readiness in chat, never secret values. Do not upload the whole file or use E2E inputs.
2. Start with an independent group such as Gemini. Agent then verifies its existing operation lock/history, safe transport/controller and provider readiness, renders a protected secret-only diff and obtains the required separate group approval. No name/path changes to bypass guards.
3. Secret staging may proceed while DP work is manual, once these conditions pass. Durable intent precedes the single approved submission. Preserve all six entries; new candidate absent/unreferenced; fresh target/revision/flags checks. Unknown write outcome → STOP/read-only reconciliation, no replay or journal deletion. No credential argv/plaintext artifacts/logs.
4. Operator completes DP preservation and supplies status evidence without keys/XML/passwords. ENV binding waits for that gate and a separately approved rollout; Agent performs no ring operation.
5. Frontend owner resolves/verifies the three404 routes; no Agent FE/Vercel edit. Provide deployed image digest/source provenance for PayOS/new-source contract attestation.

No eligible secret-only write is currently blocked solely by DP: it is blocked by missing confirmed secure credential input and required group approval. No provider-auth/E2E_PASS claimed. No requested Azure operation was attempted and silently retried.

Local document checks PASS: referenced local files exist, JSON examples parse, bounded secret-pattern scan passes, git diff --check clean for this report. No code or integration tests run because this task changed documentation only. No new secret is marked DEPLOYED_SECRET_ONLY.

---

# Historical Files preservation preparation — retained evidence

Responsibility assignments below predate the latest user instruction. They do not authorize Agent key-ring work.

# UniNet — Production rollout gates after verified Azure Files probe

Updated 2026-11-28. Executed scope: **Phase A read-only audit + Phase B preparation only**.

## 1. Updated decision

**Azure Files is the preferred Production Data Protection persistence candidate again. Blob remains a fallback.** The recommendation to implement Blob next in the [Blob preparation](UNINET_BLOB_DP_MIGRATION_PREPARATION_20261128.md) is superseded by the newer Files evidence and this user decision.

Working mount options:

```text
uid=1654,gid=1654,dir_mode=0700,file_mode=0600
```

Earlier Job and regular App errors in the [execution report](UNINET_APP_FILES_COMPAT_EXECUTION_20261128.md) rejected a longer combination. They do not disprove this working configuration. Which individual removed option caused rejection remains unknown. Do not reintroduce the removed options or infer universal Files incompatibility.

No Azure write, provisioning, Production restart, key transfer, secret read/provision, database access, feature activation, ENV edit or image publish was performed here. Existing failed-operation journals are preserved. Production key XML, DPAPI backup and PFX were not opened.

## 2. Evidence and fresh read-only audit

### New manual runtime results supplied by the user

| Check on uninet-files-probe | Result | Limit |
|---|---|---|
| Actual CIFS mount | PASS, negotiated SMB 3.1.1 | User-performed runtime check; no explicit vers option needed in observed case |
| Directory/file modes | PASS, 0700/0600 | Observed on test share, not yet DP share |
| Process and owner | PASS, non-root UID/GID1654:1654, read/write | Not inferred solely from image USER |
| Persistent file | PASS after revision restart and replica replacement | Filesystem evidence; not DP Unprotect or host-disaster durability proof |
| Production unchanged | User reports unchanged | Supplemented by filtered ARM reads below |

### Direct fresh ARM reads performed in this task

Windows Azure CLI reads worked with certificate validation intact. Correct subscription 395259d2-88e2-44e1-8d0e-4d0c4973fde7, Enabled; RG rg-uninet-student.

| Resource | Actual metadata |
|---|---|
| Test App | uninet-files-probe, provisioning Succeeded, latest/ready uninet-files-probe--0000001 |
| Test revision | Healthy, active, one replica, RunningAtMaxScale |
| Test mount | AzureFile test-volume, storage uninet-probe-smb, /mnt/probe; exact short options above |
| Test image | docker.io/library/busybox:1.36; no returned container secretRefs/DP setting names |
| Test storage registration | stuninetdp395259d2 / uninet-mount-probe / ReadWrite |
| Production storage registration | uninet-dp-smb → stuninetdp395259d2 / github-keyring / ReadWrite |
| DP account | StorageV2 / Standard_LRS / southeastasia / Succeeded; secure transfer true, TLS1_2, anonymous blob access false, shared-key access true, File service encryption enabled |
| DP share | github-keyring, SMB, Hot, quota1GiB |
| Production | latest/ready uninet-backend-api--0000003; Healthy, active; image docker.io/trangtanduoc/uninet-api:1.0; mode Single |
| Production mounts | volumes=null; volumeMounts=null; no KeyRing-named ENV entries returned |
| Production refs | ConnectionStrings__UniNet→neon-connection; Jwt__Key→jwt-signing-key |
| Production flags | BackgroundWorkers, GitHubSync, manual enqueue, scoped manual, GitHubApp Enabled and ValidateDeployment all false |
| Deployment/stability checks | Complete reviewed RG deployment list; none nonterminal; full template/configuration equal on two reads |
| Public /health | HTTP200 |

Six secret names exist in current configuration metadata; no values or listSecrets requested. Registry references and all other configuration remain untouched. Deployment-list observations are not a distributed lock against another operator; repeat fresh gates before approved writes. Health200 is not all-module readiness.

## 3. Data Protection registration audit

| Source | Effective behavior to preserve |
|---|---|
| [Program.cs](../../UniNet.API/Program.cs#L24) | Global provider starts with ApplicationName UniNet.GitHubIntegration |
| [Program.cs](../../UniNet.API/Program.cs#L25) | GitHub:KeyRingPath selects filesystem repository; absolute Linux path supported |
| [Program.cs](../../UniNet.API/Program.cs#L34) | Current PFX/password uses EphemeralKeySet; ProtectKeysWithCertificate; previous private cert list supported |
| [Program.cs](../../UniNet.API/Program.cs#L138) | Nonempty AssessorOnboarding:KeyRingPath later overrides SAME global provider's path and ApplicationName to UniNet, even if Assessor disabled |
| [GitHubDeploymentReadiness.cs](../../UniNet.API/Services/GitHubDeploymentReadiness.cs#L14) | App enable OR deployment validation requires existing absolute ring, certificate path/private key/valid dates, valid PEM and HTTPS targets |
| [GitHubOAuthService.cs](../../UniNet.Application/Services/GitHubOAuthService.cs#L296) | OAuth expects nonempty existing filesystem directory |
| [GitHubPrivateKeyConfiguration.cs](../../UniNet.API/Services/GitHubPrivateKeyConfiguration.cs) | Accepts explicit PEM or reads a valid private PEM from configured file before readiness validation |

Purpose strings remain exactly:

- UniNet.GitHubOAuth.Token.v1 — [GitHubTokenProtector.cs](../../UniNet.API/Services/GitHubTokenProtector.cs#L10).
- UniNet.AssessorOnboarding.Credentials.v1 — [AssessorContractContracts.cs](../../UniNet.Application/Services/AssessorContractContracts.cs#L53).
- UniNet.AssessorOnboarding.Profile.v1 — [AssessorOnboardingService.cs](../../UniNet.Application/Services/AssessorOnboardingService.cs#L160) and [AssessorContractTasks.cs](../../UniNet.Application/Services/AssessorContractTasks.cs#L26).

**Existing source can select Azure Files through existing filesystem configuration, without a new provider/package or database migration.** Exact deployed DLL/source parity must first be verified; the mutable :1.0 tag is not proof. Do not add Assessor KeyRingPath merely to satisfy validation: that changes the discriminator. No-path source suggests UniNet.GitHubIntegration, but runtime effective options/discriminator are not attested by ARM names alone.

For Files persistence alone, application code may remain unchanged if source parity, crypto compatibility and binary certificate delivery are proven. Enabling Assessor later may require a focused registration fix because its validator demands a path that triggers the global override. No guard is removed. No database/schema change is needed.

The previous local Vercel CORS addition in [Program.cs](../../UniNet.API/Program.cs#L257) is still unshipped. CORS can also be configured through existing Cors:Origins binding without shipping that edit. Shipping source changes requires a reviewed immutable image; same-image Files migration can be a configuration revision if deployed behavior is verified.

## 4. Key-at-rest, PFX and historical compatibility

- Current default ring location from prior runtime/user evidence: /home/app/.aspnet/DataProtection-Keys, one key, UID/GID1654:1654. Not freshly enumerated here.
- [Approved backup](UNINET_CURRENT_KEY_RING_BACKUP_RESULT_20261126.md): one key, zero revocation files, DPAPI/private ACL/byte restore PASS at capture time. Unchanged revision does not prove backup freshness. Do not re-export automatically.
- File service SSE is enabled in current account metadata. It does not prove XML-level certificate encryption. Need separately authorized metadata-only encryptor/descriptor/certificate identification, without raw XML output.
- ProtectKeysWithCertificate protects newly generated key material, not automatically every preexisting XML file. Preserve original bytes/IDs/descriptors/dates/revocations. An unencrypted imported XML remains unencrypted at application level beneath SSE unless separately approved rewrapping is designed.
- Prior local PFX validation does not prove the certificate decrypts this Production key. Verify certificate identity, valid dates, RSA private key, Linux loading and all historical decrypting certificates. Current password was exposed; do not reuse it without remediation/confirmation.
- The DPAPI envelope around the backup is different from the encryptor inside key XML. A DPAPI-wrapped key descriptor would need its original protection context; merely moving it to Linux or supplying PFX is insufficient.
- Historical inventory found six Assessor profile ciphertexts referencing four unmatched key IDs. GitHub protected values were empty at that historical read only. No current DB query/decryption occurred. Migrating the current key does not recover those missing keys; preserve all records and continue separately approved archive discovery. No reset/delete/obsolescence claim.

## 5. Proposed Linux paths and certificate delivery

| Configuration | Proposed value, not applied |
|---|---|
| Existing environment storage | uninet-dp-smb |
| Volume/mount | dp-keyring /mnt/uninet/github-keyring |
| Mount options | uid=1654,gid=1654,dir_mode=0700,file_mode=0600 |
| GitHub__KeyRingPath | /mnt/uninet/github-keyring/keys |
| GitHub__KeyRingCertificatePath | /mnt/uninet/github-keyring/credentials/dp.pfx, conditional on approved delivery |
| GitHub__KeyRingCertificatePassword | New approved versioned secretRef; no plaintext |
| AssessorOnboarding__KeyRingPath | Leave unchanged/absent pending discriminator analysis |

Populate the nonempty keys directory with the preserved current ring BEFORE startup selects it. Never accept a newly generated empty-ring replacement as migration success.

Code-free certificate option: binary password-protected PFX transferred from protected Windows memory directly over TLS into a separate credentials directory on this private DP share, after explicit approval. Keep the password separate in ACA secrets; test mode0600/owner1654/loading. Storage administrators/account-key holders may read both PFX and encrypted XML, so access isolation and password protection still matter. No PFX transfer performed now.

Alternative: ACA secret volume plus a reviewed binary materialization adapter/init process. A mounted base64 text secret is not directly a binary PFX. This option may require startup/image changes and cannot be declared code-free until tested. Do not put plaintext certificate/private keys in Cloud Shell persistent HOME, Git, images, logs or report. Repackaging the same certificate with a new password can preserve its identity; cryptographic certificate rotation and retention of old private certs are separate decisions.

Unix mode and persistence are not encryption or complete authorization. No network/RBAC/storage-key changes are made in this task.

## 6. Secret classification and Phase C candidates

Latest instruction: **do not reuse exposed credentials until rotated and confirmed**. Values pasted into chat are not used for provider tests, staging or equality checks here. Client IDs/cloud names are not automatically secrets; classify sensitive fields individually.

| Existing secret | Fresh metadata/ref status | Disposition |
|---|---|---|
| neon-connection | Exists, referenced by DB ENV | Preserve, no overwrite. Supplied DB credential exposed; coordinate provider-owner review/rotation separately; no value-equality claim |
| jwt-signing-key | Exists, referenced by JWT ENV | Preserve, no overwrite. Supplied key exposed; separate rotation/session-impact plan |
| dockerio-trangtanduoc | Exists; registry secret in baseline | Preserve reference, never read/change credentials |
| uninet-cloudinary-cloudname-20261127p1 | Exists, no container ENV binding | Preserve; do not replay original Cloudinary operation |
| uninet-cloudinary-apikey-20261127p1 | Exists, no container ENV binding | Preserve; assess exposed credential before any binding |
| uninet-cloudinary-apisecret-20261127p1 | Exists, no container ENV binding | No overwrite. If affected, rotate and approve a NEW versioned secret; original STOP journal remains |

Only these six names were returned. No proposed integration secrets below exist in that metadata.

| Group | Current status | New provisioning candidate after confirmation |
|---|---|---|
| Gemini API key | Missing ACA secret/binding; supplied key exposed | New versioned uninet-gemini-apikey-* after rotation; preserve prior operation history, no staging replay |
| PayOS API/checksum/client | Missing ACA secrets; sensitive values exposed | Versioned uninet-payos-*; use canonical PayOS__ClientId/ApiKey/ChecksumKey per source, not blindly import aliases |
| GitHub OAuth secret | Missing; supplied secret exposed | Versioned uninet-github-oauth-clientsecret-* after rotation/registration match |
| App client/webhook secrets | Missing; supplied values exposed | Versioned uninet-githubapp-clientsecret-* and webhooksecret-* after rotation and provider coordination |
| App private PEM | No verified ACA binding, pasted path empty | Confirm valid current registration PEM source/rotation status, never infer it from AppId |
| DP PFX password | Missing ACA binding; supplied password exposed | New packaging password after same-certificate compatibility test; binary delivery separately approved |
| Brevo API key | Missing; supplied key exposed | Versioned uninet-assessor-brevo-apikey-* after rotation; old account-read403 alone did not prove key invalid |
| SMTP password | Missing; supplied password exposed | Rotate if needed; MailProvider=Brevo does not require staging an unused Gmail password |
| LiveKit/Firebase/Google | Not supplied in new ENV; prior mapping had missing inputs | BLOCKED_MISSING_VERIFIED_INPUT; never substitute examples/E2E |

**Provision immediately: none currently cleared for a write.** Names/contracts can be prepared now. Rotated confirmed Gemini/PayOS/Brevo secrets can be staged independently of DP under separate Phase C approval; GitHub secrets can also be staged unbound, but activation must wait. No current group has been reverified using exposed credentials.

Microsoft documents secrets as application-scope: adding a new unreferenced secret does not automatically create a revision. Still require a protected one-attempt controller, fresh candidate-absence/reference checks, durable intent, preservation of all six entries, full config/revision invariant checks, and no automatic restart. Do not submit a partial secrets collection that could replace old entries. If value reads are needed for preservation/comparison, that requires an approved protected flow beyond this metadata-only task. Unknown PATCH outcome → read-only reconciliation, no retry.

Non-sensitive settings: CORS origins, Azure callbacks, named return targets, model name, mail sender/provider, numeric SMTP port, HTTPS assessor origin, Linux paths and OFF flags. Trim PublicBaseUrl whitespace; validate Gemini model support and actual PayOS return/cancel routes separately. Do not invent company/representative details or Production URLs.

## 7. Prepared preservation and deployment sequence

1. Pin Production image digest and deployed source parity; attest effective discriminator/repository. Identify all active DP consumers, not only GitHub flags. Keep App/Sync/master workers OFF.
2. Compare private backup manifest with live metadata: key IDs/count, revocations, descriptor/encryptor/certificate dependencies and fingerprints. If stale, stop for approved updated protected capture, not automatic export. Existing DPAPI backup is not portable disaster-recovery escrow by itself; prepare a protected independent recovery location.
3. Prepare a synthetic-only test on an approved namespace of the TARGET github-keyring share using short options. Test three purposes, same discriminator, PFX/previous-cert fixtures, revocations, negative CryptographicException cases, UID/modes, concurrency and restart/replacement. BusyBox file persistence is not this crypto test. Do not run a new app or write this share without the separate test approval.
4. Review secure transfer channel: Windows protected RAM → certificate-validated FileREST HTTPS or approved private importer; no raw XML/archive/PFX on shared Cloud Shell HOME, argv, logs, Git or images. Do not assume a newly issued SAS/account key copy is authorized.
5. Establish writer/operator coordination. DP key generation/revocation can occur even with GitHub OFF. Keep the source replica alive until preservation is proven; do not stop the only source to obtain a backup. A local lock does not exclude Azure operators.
6. Under explicit real-key transfer approval, conditionally create destination files without overwriting. Copy original key and revocation bytes into a nonempty keys directory; reject symlinks/path escapes, duplicates/conflicts, partial/stale inputs. Durable intent precedes writes. Uncertain upload outcome → read-only manifest/readback, not replay.
7. Read back bytes in protected memory, compare hashes and semantic membership; validate UID1654 read/write/modes, certificate identity/private key/decryption coverage and exact discriminator. Synthetic canaries may test the preserved ring without business plaintext. Any real historical-record Unprotect requires separate authorization and count-only output.
8. Render minimal full-template merge preserving all existing env/refs/image/scale/probes/volumes/traffic. Add mount/path/cert refs only; do not add Assessor path or enable features. If certificate delivery/source parity requires new code, prepare an immutable image separately.
9. Only after Phase D approval: fresh full preflight, one journaled submission, terminal state and actual readback. Verify Healthy, health200, key membership/revocations/canary, no accidental empty-ring initialization, workers OFF; replacement-persistence test separately approved. No retry on uncertain writes.
10. Phase E later: OAuth readiness/return route first; App startup/permissions/webhook-processing next; Sync/master workers separately after dependencies and smoke evidence. App Enabled may permit webhook processing while Sync is OFF, so do not bundle switches.

## 8. Proposed CLI checks and mutation shape (writes NOT executed)

Cloud Shell Bash read-only examples for next preflight; do not reprovision completed resources:

```bash
SUB=395259d2-88e2-44e1-8d0e-4d0c4973fde7
RG=rg-uninet-student
BASE="https://management.azure.com/subscriptions/$SUB/resourceGroups/$RG/providers"
az account show --query '{id:id,state:state}' -o json
az rest --method get --url "$BASE/Microsoft.App/containerApps/uninet-files-probe?api-version=2024-03-01" \
  --query '{ready:properties.latestReadyRevisionName,volumes:properties.template.volumes}' -o json
az rest --method get --url "$BASE/Microsoft.App/managedEnvironments/uninet-env/storages/uninet-dp-smb?api-version=2024-03-01" \
  --query 'properties.azureFile.{account:accountName,share:shareName,access:accessMode}' -o json
az rest --method get --url "$BASE/Microsoft.Storage/storageAccounts/stuninetdp395259d2/fileServices/default/shares/github-keyring?api-version=2023-05-01" \
  --query 'properties.{quota:shareQuota,tier:accessTier,protocol:enabledProtocols}' -o json
az rest --method get --url "$BASE/Microsoft.App/containerApps/uninet-backend-api?api-version=2024-03-01" \
  --query '{latest:properties.latestRevisionName,ready:properties.latestReadyRevisionName,secretNames:properties.configuration.secrets[].name,volumes:properties.template.volumes}' -o json
curl --fail --silent --show-error --output /dev/null --write-out '%{http_code}\n' \
  https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/health
```

Future template delta, merge only, NOT a complete deployable template:

```json
{
  "volume": {
    "name": "dp-keyring", "storageType": "AzureFile", "storageName": "uninet-dp-smb",
    "mountOptions": "uid=1654,gid=1654,dir_mode=0700,file_mode=0600"
  },
  "volumeMount": {"volumeName": "dp-keyring", "mountPath": "/mnt/uninet/github-keyring"},
  "envMerge": {
    "GitHub__KeyRingPath": "/mnt/uninet/github-keyring/keys",
    "GitHub__KeyRingCertificatePath": "/mnt/uninet/github-keyring/credentials/dp.pfx",
    "GitHub__KeyRingCertificatePassword": {"secretRef": "APPROVED_NEW_PASSWORD_SECRET"},
    "GitHubApp__Enabled": "false", "GitHubApp__ValidateDeployment": "false",
    "GitHubSync__Enabled": "false", "BackgroundWorkers__Enabled": "false"
  }
}
```

volume/volumeMount/envMerge are plan notation: render ARM template.volumes, the correct existing container.volumeMounts and a merged complete env array. The PFX path is conditional on binary-delivery approval. Review schema/full diff before any write.

Future Phase D CLI form (NOT authorized/executed now):

```bash
# Only after preservation, reviewed full YAML and explicit Phase D approval:
az containerapp update --subscription "$SUB" --resource-group "$RG" \
  --name uninet-backend-api --yaml reviewed-production-files.yaml
```

YAML must contain public settings/secretRefs only and preserve unrelated fields. Submit through a one-attempt durable-journal wrapper; inspect/configure actual transport retries before equating one CLI invocation with one HTTP submission. Phase C secret staging uses protected in-memory controller body; do not put credentials in az secret arguments/history or generated plaintext JSON. No runnable real-key transfer command before its channel/approval is reviewed.

Keep agreed later URL mapping:

- Azure OAuth callback /api/github/oauth/callback; App callback /api/github/app/authorization/callback; App webhook /api/webhooks/github/app.
- GitHub__ReturnTargets__expoWeb=https://uninet-pearl.vercel.app/github/callback.
- GitHubApp__ReturnTargets__web and needed e2e alias=https://uninet-pearl.vercel.app (no callback suffix; alias never authorizes E2E credentials).
- Merge https://uninet-pearl.vercel.app into legitimate Cors__Origins entries, no wildcard/whole-array replacement. No old Render/local callback or Windows path.

## 9. Rollback, costs and unresolved risks

Production is Single revision mode: no assumption old replica/default filesystem survives replacement, no zero-downtime promise, no automatic revision-mode/traffic changes. Preserve keys before risking that source.

Preferred rollback keeps the SAME persistent Files repository, discriminator and certificates with a compatible known-good image. Never restore an older archive over the live share: new keys could be lost and revocations undone. Keep old/new certificate dependencies. Returning to ephemeral path requires the COMPLETE latest ring including post-cutover keys/revocations and proof of decryptability; the original one-key backup is insufficient after rotation. If share unavailable, stop dependent writes and use approved recovery, not blind revision activation.

Remaining gates: effective deployed discriminator/source parity; backup freshness; historical four missing key IDs; XML encryption classification; PFX/PEM delivery and rotation; source writes during transfer; DP concurrency/atomicity on SMB; account/network access; DP share free capacity (not read here); concurrent operators; exposed credentials; independent frontend callback/provider readiness.

Existing probe remains Healthy and may keep incurring compute cost. No scale/delete/cleanup performed. Existing Standard_LRS/Hot/quota unchanged; no new resource or billable mutation created here. No exact new price or actual cost verified. Separate bounded synthetic compute/storage transactions need a scoped cost/cleanup review before creation.

## 10. GO / NO-GO by phase

| Phase | Decision | Gate |
|---|---|---|
| A audit/read-only update | GO — completed | Fresh filtered metadata and source review above |
| B preservation/provisioning preparation | GO — plan prepared | Secure implementation and target-share synthetic crypto execution remain unperformed; separate scopes required |
| C new secrets without bindings | NO-GO for writes now | Rotated confirmed inputs, versioned candidate absent/unreferenced, protected controller/fresh gates and group-specific approval |
| D real-key transfer, bindings, revision | NO-GO | Crypto compatibility, current backup integrity, secure cert delivery, rollback/source parity, final diff and explicit approval |
| E OAuth/App/Sync/master workers | NO-GO | Successful D plus per-feature credentials/dependencies/return route/webhook/smoke evidence and separate activation approval |

**Next concrete step:** prepare a synthetic-only DP compatibility test using the now-proven short options against an approved namespace on github-keyring, validating three purposes, certificates/revocations and replacement. Then review the protected real-key transfer. No Production cutover or reuse of exposed values is authorized by the filesystem results.

## 11. Official references and validation boundary

- [ACA storage mounts](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts).
- [ACA secrets and revision behavior](https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets).
- [ASP.NET DP filesystem/certificate configuration](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0).
- [DP key encryption at rest](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-8.0).
- [Approved backup](UNINET_CURRENT_KEY_RING_BACKUP_RESULT_20261126.md), [historical inventory](UNINET_AZURE_D1_D5_PREPARATION_20261125.md).

Current official documentation/source reviewed; no executable behavior changed and no new mutation test run. Static document/diff validation recorded in delivery. Direct ARM checks corroborate configuration/health; manual CIFS/modes/replacement checks remain explicitly operator-provided evidence. Neither proves Production historical Unprotect.
