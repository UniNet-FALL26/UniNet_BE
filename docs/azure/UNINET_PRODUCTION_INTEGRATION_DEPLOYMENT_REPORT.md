# UniNet Production integration deployment — 2026-11-27

> Latest approved storage execution: section 19. Dedicated account created and ARM verified Succeeded; initial response parse raised JSONDecodeError, so STOP with no retry. Share/mount/cross-session tests not executed; CLOUD_SHELL_PERSISTENCE_READY is not granted.

> Latest decision preparation: section 18. Official dedicated persistent Cloud Shell storage is preferred; no Windows Coordinator development continued. Live read-only inventory found only the excluded DP account/share. New dedicated 6-GiB share/account proposal prepared; no create/reset/mount/transfer/PATCH.

> Latest storage-blocker proposal: section 17. Three durable-state options compared; Windows coordinator recommended conditionally on a verified live authenticated route. Synthetic protocol model 12 tests PASS; no production-ready transport claim and no Azure operations.

> Shared-session Phase A recheck: section 16. Cloud Shell terminal is accessible, but HOME is ephemeral overlay and no clouddrive exists. Durable-journal prerequisite FAIL; STOP before transfer init/encryption/upload. No PATCH.

> Latest Phase A attempt: section 15. Local bundle/lock checks PASS; Portal tenant discovery failed with connection resets. STOP before Cloud Shell upload/init or actual credential encryption. Phase B remains unapproved; PATCH count 0.

> Latest preparation: section 14. Operator-provided Cloud Shell read preflight PASS is acknowledged. Cloud Shell write adapter and encrypted transfer are implemented/tested locally only; no new Azure write or real-credential transfer. **Gemini NOT_STAGED.**

> Connectivity recovery continuation: **section 13**. Windows authenticated ARM reads are still blocked; no Gemini PATCH submitted. A two-file Cloud Shell **read-only** preflight bundle is prepared, not yet executed in Cloud Shell. A different write transport still requires separate approval.

> Latest execution decision: section 12 records the approved Gemini attempt. **STOP BEFORE PATCH**: fresh ARM preflight was unavailable; zero PATCHes submitted. Prior verified Production metadata below is historical, not fresh confirmation of the blocked attempt.

> Latest continuation: **section 11 supersedes the old requirement to recover a missing historical exception line before preparing new groups**. Cloudinary's intended persisted output is reconciled; the original STOP record remains intact. A separate tested controller and per-group approval proposal are now prepared. No additional Azure writes have been executed.

## 1. Outcome and authorization boundary

**PARTIAL STAGING; RUNTIME ROLLOUT BLOCKED.** This is an execution report, not a claim that all integrations are enabled.

- Target: subscription `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, resource group `rg-uninet-student`, Container App `uninet-backend-api`, environment `uninet-env`.
- Three new Cloudinary secrets are persisted and their values match the selected root local configuration in an in-memory comparison. They are **not bound to container environment variables**.
- The staging controller returned `STOP_RECONCILE_NO_REPLAY`. Its exception type was `RuntimeException`; the exact failing post-write step is **not established**. Do not turn the subsequent successful readback into a claim that every original staging check completed.
- Gemini staging was **NOT ATTEMPTED**. No staging retry, automatic rollback, secret deletion, feature activation or runtime rollout followed the stop.
- Before/after latest and latest-ready revision: `uninet-backend-api--0000003`. Active revision Healthy, existing replica ready/started, restart count 0. Four revision records remain; only baseline active.
- Environment entries remain 16. Secret-name count changed from 3 to 6. No new image, volume, mount, traffic setting or environment binding was deployed.
- All eight protected feature/worker switches remain false. Adjustment execution remains absent/default false.
- Health HTTP 200. Local Expo CORS remains blocked: login and SignalR preflight return 204 without Allow-Origin for `http://localhost:8081`.
- No business/API workflow E2E_PASS is claimed.

## 2. Sources and complete configuration contract

The [existing source inventory](UNINET_ENV_CONFIGURATION_INVENTORY_20261127.json) records 137 runtime/host key families discovered across 520 source files, including aliases, dynamic arrays/maps, defaults, required conditions and source locations. Its 28 tool controls are separate from runtime settings. It is the complete discovered contract for this preparation; not every conditional key is required while its feature is disabled.

The companion [Production mapping](UNINET_PRODUCTION_INTEGRATION_MAPPING_20261127.json) maps every discovered runtime/host family to current Azure presence and a deployment disposition. It contains names, references and conditions only, not credential values. Dynamic array/map families need concrete approved entries before rollout.

References reviewed: [configuration audit](UNINET_ENV_CONFIGURATION_AUDIT_20261127.md), [deployment entry point](../../scripts/azure/deploy-azure-env.ps1), [group planner](../../scripts/azure/azure-deployment-plan.ps1), [ARM/secret helpers](../../scripts/azure/azure-deployment-common.ps1), [Program](../../UniNet.API/Program.cs), and prior D1–D5 handoffs.

Root local environment was inspected in memory; it was not imported wholesale. Known E2E files were used only to detect matching credential values. No selected present credential matched the inspected known E2E values; that comparison alone does not establish provider ownership or Production suitability.

## 3. Credentials, provider evidence and activation matrix

Provider checks below ran from the **local client**, not from an Azure replica. Presence, provider authentication, staging, runtime binding and E2E operation are distinct states.

| Group | Canonical deployment inputs | Credential/source evidence | Current outcome / remaining gate |
|---|---|---|---|
| Cloudinary | `Cloudinary:CloudName`, `ApiKey`, `ApiSecret` | Present; authenticated Admin ping HTTP 200 | PROVIDER_AUTH_VERIFIED locally; three secrets persisted but unbound; no upload or Azure workload verification |
| GitHub OAuth | `GitHub:ClientId`, `ClientSecret`, `CallbackUrl`, `ReturnTargets:{name}`, `Scopes:{index}`; shared key-ring/certificate settings | Client credentials present; Azure callback already correct | Credential pair/token exchange NOT_VERIFIED; DP/return-target/array-binding gates remain; not staged or activated |
| GitHub App | `GitHubApp:AppId`, `ClientId`, `ClientSecret`, `PrivateKeyPem` **or** `PrivateKeyPath`, `WebhookSecret`, `CallbackUrl`, `ReturnTargets:{name}`; Enabled/ValidateDeployment | Root PEM signs JWT; GET `/app` HTTP 200 and configured App ID matches; name not suggestive of E2E | App JWT provider auth verified locally, not OAuth-client-secret or per-installation access; flags remain OFF; no PEM/PFX deployment |
| GitHub webhook | `GitHubApp:WebhookSecret`, optional separate legacy `GitHubWebhook:Secret`; payload limits | App secret present; legacy secret absent | GET `/app/hook/config` HTTP 200: actual provider webhook URL **does not match** Azure URL. No settings changed; no test event/delivery |
| GitHub Sync | `BackgroundWorkers:Enabled`, `GitHubSync:Enabled`, ManualEnqueueEnabled, ScopedManual fields, polling/batch/lease/retry/reconciliation settings | Source supports bounded scoped/manual execution; root flags unsuitable for wholesale import | Remains OFF. Need DP-ready App/grants, explicit project/repository/job test scope and separate activation approval; no jobs created |
| LiveKit | `LiveKit:Url`, `ApiKey`, `ApiSecret` (legacy `LIVEKIT_*` also read) | No local canonical or legacy credentials found | BLOCKED_BY_PROVIDER_CREDENTIAL. Supply service WSS origin/key/secret securely; secret >=32 bytes. No room/token test |
| PayOS | `PayOS:ClientId`, `ApiKey`, `ChecksumKey`; `Payments:ReturnUrl`, `CancelUrl`, LinkExpirationMinutes | Legacy `PAYOS_*` credentials present; return/cancel URLs local | Provider auth NOT_VERIFIED. Need approved return/cancel flow and non-billable test scope; no order/payment/webhook-confirm request. Do not invent a deployed FE domain |
| Gemini | `Gemini:ApiKey`, `Model`, `PortraitModel`; portrait/extraction/moderation options in inventory | Model-list HTTP 200; both configured models listed | PROVIDER_AUTH_VERIFIED locally; no generation/business data sent. Secret staging not attempted after controller stop; no Azure binding |
| Firebase | `Firebase:ServiceAccountJson` **or** `ServiceAccountPath` | Neither configured locally | BLOCKED_BY_PROVIDER_CREDENTIAL. Supply authorized service account/project through secure local store and decide secret/file source; no identity/RBAC created |
| Google authentication | `Google:ClientIds:{index}` | Approved client-ID array absent | BLOCKED_BY_PROVIDER_CREDENTIAL/APP_CONFIGURATION. Supply approved web/mobile OAuth client IDs; no fabricated audience and no token/consent test |
| Assessor | MailProvider, Brevo/SMTP settings, PublicBaseUrl, company/representative/terms, TemplatePath/Version, FontPath, StoragePath, shared KeyRingPath | Brevo selected and credentials present; SMTP alternative present; required business/contact/terms/filesystem inputs incomplete | Brevo account/senders GET both 403 permission_denied; cause not confirmed. DP + private contract storage + business facts + sender permission gates. Enabled remains false; no mail/contract created |
| CORS/infrastructure | `Cors:Origins:{index}`, environment/skip flags, existing DB/JWT refs, ingress and health | Azure callbacks correct; core refs resolve; localhost:8081 not allowed | Proposed exact local-development origin below; rollout needs DP restart proof and separate approval |

### Assessor inputs that must not be invented

Review the individual required conditions in the inventory for `CompanyName`, `CompanyAddress`, `CompanyTaxCode`, `CompanyEmail`, `CompanyPhone`, `RepresentativeName`, `RepresentativePosition`, `SignatureStatement`, `MinimumWithdrawalAmount`, `PaymentProcessingDays`, `TemplatePath`, `TemplateVersion`, `FontPath`, `StoragePath`, `KeyRingPath` and mail-provider fields.

`AssessorOnboarding:PublicBaseUrl` is the **Backend public origin**, because the implementation constructs backend-served contract/activation routes. Prepared value:

`https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io`

This value was not deployed. No company facts, representative details or contract terms were synthesized.

## 4. Secret-staging execution and reconciliation

Azure documents application-scoped secret storage separately from revision-scoped container references: adding secrets does not create a revision; wiring environment references does. See [Microsoft secret management](https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets) and [revision scope](https://learn.microsoft.com/en-us/azure/container-apps/revisions).

Preflight before the attempted staging checked exact target, fresh Healthy baseline, worker-off switches, fully enumerated revisions, no nonterminal RG deployment, new names absent and unused by all enumerated revision templates/configuration, and pre-deploy health. Intent and metadata backup were written **outside Git** before the secret PATCH.

| Secret name | ARM name readback | In-memory match against selected local source | Runtime secretRef |
|---|---|---|---|
| `uninet-cloudinary-cloudname-20261127p1` | Present | PASS | None |
| `uninet-cloudinary-apikey-20261127p1` | Present | PASS | None |
| `uninet-cloudinary-apisecret-20261127p1` | Present | PASS | None |
| `uninet-gemini-apikey-20261127p1` | Absent / not attempted | Not applicable | None |

One Cloudinary secret PATCH was attempted. The request merged existing secrets with new names in RAM. Secret values traveled only in the authenticated HTTPS request body, not command arguments, generated deployment JSON, repository, report or console. Existing secret values were read by the authorized deployment helper solely for preservation/comparison in memory.

**Important verification limitation:** the controller's generic exception handler preserved exception type but not a safe stage/error category. Original completion of its old-secret-value comparison cannot be attested. The original pre-write values were intentionally not persisted, so their before/after equality cannot be reconstructed from the metadata backup. Existing Neon/JWT/registry **references**, presence, template and running workload metadata are verified unchanged; do not label old-value equality VERIFIED. No credential rotation was requested or intentionally performed.

Reconciliation performed only semantic secret read and metadata GETs, plus read-only Activity Log lookup. It confirmed exactly the three expected new names and matching values, no Gemini name, six names total, stable baseline and worker-off state. The narrow Activity Log read returned no events; this is not proof that a PATCH did not occur. Persisted secret readback is the durable evidence.

The original `STOP_RECONCILE_NO_REPLAY` intent remains intact. Do not delete/reset it, rerun the wrapper, issue a blind PATCH or automatically delete secrets. Before further staging, improve safe stage diagnostics and complete explicit reconciliation; further groups were halted as designed.

## 5. Proposed runtime diff — NOT APPLIED

No environment variables or feature switches were deployed in this task.

First candidate groups, after restart safety and explicit rollout approval:

```text
+ Cors__Origins__0 = http://localhost:8081
+ Cloudinary__CloudName -> secretRef uninet-cloudinary-cloudname-20261127p1
+ Cloudinary__ApiKey -> secretRef uninet-cloudinary-apikey-20261127p1
+ Cloudinary__ApiSecret -> secretRef uninet-cloudinary-apisecret-20261127p1
```

Gemini would be a separate group after reconciled staging, using a versioned secretRef and the provider-listed model settings. No secret value belongs in the diff.

Preserve existing Azure OAuth/App callback literals, DB/JWT/registry references, all eight OFF switches, existing volume/traffic/image settings. Exclude root Render callbacks, Windows PEM/PFX/key-ring paths, local/E2E DSNs, synthetic signing keys and root App/Sync ON flags.

Adding `Cors__Origins__0` does not by itself remove source hardcoded allowed origins. Any goal to remove legacy origins needs a source policy change, tests, immutable image and separate rollout review. No wildcard origin is proposed.

FE is still local at `http://localhost:8081`; no Production FE HTTPS domain is assumed or requested. OAuth/App return-target validation and a possible HTTPS frontend tunnel remain separate decisions; do not substitute an arbitrary Backend URL as a frontend return target.

## 6. Source/readiness issues retained for a tested future rollout

1. [Program initial registration](../../UniNet.API/Program.cs#L24) uses `UniNet.GitHubIntegration`; [later Assessor registration](../../UniNet.API/Program.cs#L138) can change shared repository/application name when its path is configured, even with onboarding OFF. Do not bind a path or unify names before compatibility proof.
2. OAuth scopes and mobile redirect arrays can append source defaults during binding. Desired scopes/redirect allowlist must be explicit and covered by tests; no automatic scope expansion/reduction.
3. App startup readiness and request-time return-target validators differ for loopback HTTP. Retain security guards; resolve policy/source consistency before enablement.
4. Explicit PEM/PFX paths may trigger eager loading even when features are OFF. Linux-readable secret-file deployment must preserve binary PFX semantics and protect file access. No path/volume was deployed.
5. LiveKit legacy alias precedence differs from PayOS canonical precedence. Use one canonical Production representation; avoid empty shadowing aliases. Runtime requires WSS even though a deployment planner accepts HTTPS.
6. Existing mutable image tag `1.0` is not source/digest parity proof. Full rollout needs approved immutable candidate and independently verified rollback digest.

Application source was not modified in this task. No scoring, business policy, ownership, published result or workflow was changed.

## 7. Data Protection gate and rollback

Restart safety is **NOT VERIFIED**. Existing current-ring encrypted backup remains undisturbed. Four historical Assessor key IDs remain unresolved; current key backup does not establish their compatibility. No production key XML, DPAPI backup or ciphertext was accessed.

Azure Files exists but the synthetic Jobs mountOptions request was rejected. No synthetic execution PASS or production mount is claimed. Do not change provider, discriminator, purposes, mount or key path to work around this gate.

Before any container replacement: approved durable repository plan; secure preservation of current keys; compatibility evidence for effective application/purposes; explicit handling of unresolved historical compatibility; test persistence on the actual supported architecture; candidate/baseline image attestation; protected reference checks; rollback procedure that retains key availability across both revisions; fresh target/revision preflight and specific rollout approval.

Rollback of runtime binding is not needed now because no binding/revision changed. Do not remove staged unused secrets automatically. A later approved cleanup must enumerate dependencies across all revisions and preserve operation evidence. Switching back an image alone does not restore lost ephemeral keys.

## 8. Tests and production verification

| Check | Result | Scope / limit |
|---|---|---|
| Existing deployment unit/fixture suite | 19 PASS | Local mocked/fixture calls, no Production mutations |
| Existing deployment workflow suite | 7 PASS | Local mocked real-script paths, including uncertain writes and preservation guards |
| Cloudinary authenticated ping | HTTP 200 | Local provider auth, no upload |
| Gemini complete model list | HTTP 200; configured models listed | Local provider auth, no generation |
| GitHub App JWT + GET `/app` | HTTP 200; App ID match | No OAuth exchange/install token/sync |
| GitHub provider webhook configuration read | HTTP 200; Azure URL mismatch | Read only, settings unchanged |
| Brevo account and senders reads | HTTP 403 permission_denied | Not evidence of an invalid key or send permission; no message |
| Azure post-stage semantic read | Three Cloudinary values match; six total names | Secrets never output/persisted |
| Azure revision/readiness | Baseline 0000003 active Healthy; latest/ready unchanged | Four revisions total |
| Replica | Same existing replica; ready/started; restart count 0 | Observed metadata, not an assertion about all historic restarts |
| Public health | HTTP 200 | Liveness only; not whole-module readiness |
| Expo login/SignalR CORS | FAIL for localhost:8081 | OPTIONS 204, missing Allow-Origin |
| Core DB/JWT/registry secret references | Present and unchanged | Original value equality not attested after controller stop |
| Integration end-to-end workflows | NOT RUN | No E2E_PASS claimed |

The prior configuration audit build/static/serialized configuration-test evidence is retained; no redundant full integration suite or production DB test was run. No migration, seed/reset, OAuth consent, email, payment, GitHub activity, scoring, publication or provider-account creation occurred.

## 9. Required next actions and approvals

1. **Local/controller work first:** retain the staging intent and safe backup metadata, add stage/category diagnostics and tests, and explicitly reconcile the stopped operation. No automatic replay. Cloudinary persistence and unchanged current workload are already established.
2. **Provider owner actions:** configure missing LiveKit, Firebase and approved Google IDs in a secure local store; confirm PayOS return/cancel handling for local FE testing; investigate Brevo key permissions/sender and IP restrictions in provider console without sending mail; provide real Assessor business facts/terms/private-storage requirements. Do not send credentials in chat.
3. **GitHub:** separately review the observed provider webhook URL mismatch. Any Developer Settings change, consent, installation verification or test event requires its own scope; current Azure callbacks need no rewrite.
4. **DP:** resolve the supported persistent-key architecture and compatibility/rollback proof before requesting runtime rollout. No additional generic approval can substitute for the missing technical evidence.
5. **Specific later rollout:** once gates pass, request approval for an exact immutable image/revision and one group at a time: local CORS, then Cloudinary, then Gemini. GitHub/Assessor and worker enablement are separate later changes with scoped E2E inputs.

Current authorization was used for the safe staging attempt only. No further approval for a risky runtime write is requested here because restart prerequisites are not met. All services being fully operational remains **BLOCKED**, not completed by adding secret names.

## 10. Root credential authority continuation — 2026-11-27

The user explicitly confirmed root `.env` as the authoritative credential source. This continuation read **only that file** for credentials. No E2E or example file was used to fill, replace or choose a credential. Root credentials do not override the separately mandated preservation of running Neon/JWT/registry credentials, Azure callbacks or worker-off configuration.

### 10.1 Fresh verification and exact states

- Root contains **47 effective variables**, no duplicate names detected by the mapping reader, and all 47 resolve to source-documented configuration families.
- [Root-variable mapping](UNINET_ROOT_ENV_PRODUCTION_MAPPING_20261127.json) records every actual root variable, canonical key, Azure name, sensitivity, source, conditional requirement, current binding presence and deployment disposition. [Read-only mapper](../../scripts/azure/map-root-env-production.py) never reads E2E files or calls Azure; sensitive values stay in RAM and only names/statuses are serialized.
- Fresh Azure metadata: latest/latest-ready revision `0000003`, active Healthy, health 200, six secret names, 16 environment entries, no new volume/mount, worker-off flags unchanged. No Azure write was submitted in this continuation.
- Fresh Cloudinary semantic secret read verifies all three persisted values match **current root `.env`**. No secret or protected-payload value was printed or recorded.
- Fresh provider checks from root: Cloudinary ping 200; Gemini model list 200 with configured models listed; GitHub App JWT GET `/app` 200 with App ID match; App webhook URL mismatch persists; both Brevo reads remain 403 `permission_denied` with underlying reason unconfirmed.

| Group | Root input state | AZURE_SECRET_STAGED | AZURE_ENV_BOUND for required credentials | PROVIDER_AUTH_VERIFIED | FEATURE_ENABLED by this deployment | E2E_PASS | Gate |
|---|---|---|---|---|---|---|---|
| Cloudinary | ROOT_ENV_PRESENT, all three | YES, three, current root match | NO | YES, local read-only ping | NO | NOT RUN | BLOCKED: controller reconciliation and runtime restart safety |
| Gemini | ROOT_ENV_PRESENT, key/model configuration | NO | NO | YES, local model list | NO | NOT RUN | BLOCKED: no new stage before historical controller stop is explained |
| PayOS | ROOT_ENV_PRESENT via PAYOS_* | NO | NO | NOT VERIFIED | NO | NOT RUN | BLOCKED: provider/test scope and return/cancel handling; alias mapping confirmed |
| GitHub OAuth | ROOT_ENV_PRESENT client credentials | NO | NO; callback alone already bound | NOT VERIFIED | No activation performed; no universal OAuth flag exists | NOT RUN | BLOCKED: shared DP, return-target/scope contract, current stop |
| GitHub App/webhook | ROOT_ENV_PRESENT credentials/PEM path | NO | NO for credentials; callback already bound | YES for App JWT only | NO; App flags false | NOT RUN | BLOCKED: DP, Linux secret-file deployment, provider webhook mismatch, grant verification |
| LiveKit | ROOT_ENV_MISSING | NO | NO | NOT VERIFIED | NO | NOT RUN | BLOCKED_MISSING_ROOT_ENV_CREDENTIAL |
| Firebase | ROOT_ENV_MISSING credential source | NO | NO | NOT VERIFIED | NO | NOT RUN | BLOCKED_MISSING_ROOT_ENV_CREDENTIAL; JSON/path are alternatives |
| Google | ROOT_ENV_MISSING approved client IDs | NO | NO | NOT VERIFIED | NO | NOT RUN | BLOCKED_MISSING_ROOT_ENV_CREDENTIAL |
| Assessor/Brevo | ROOT_ENV_PRESENT Brevo/SMTP; business/storage inputs ROOT_ENV_MISSING | NO | NO | NOT VERIFIED; account/senders HTTP 403 | NO; onboarding false | NOT RUN | BLOCKED: provider permissions, actual business inputs, private storage and DP |

`AZURE_ENV_BOUND` is distinct from value equality: existing feature flags or callback names do not prove a credential is bound. No staged Cloudinary credential currently has a container secretRef. No function is reported fully deployed merely because its secret exists.

### 10.2 Alias mapping verified against source

| Actual root variable | Canonical key | Planned Azure variable | Evidence |
|---|---|---|---|
| PAYOS_CLIENT_ID | PayOS:ClientId | PayOS__ClientId | [PayOS provider](../../UniNet.Application/Services/PayOSPaymentProvider.cs#L26) |
| PAYOS_API_KEY | PayOS:ApiKey | PayOS__ApiKey | [PayOS provider](../../UniNet.Application/Services/PayOSPaymentProvider.cs#L27) |
| PAYOS_CHECKSUM_KEY | PayOS:ChecksumKey | PayOS__ChecksumKey | [PayOS provider](../../UniNet.Application/Services/PayOSPaymentProvider.cs#L21) |

The other 44 root names use the documented hierarchical representation already. They still require per-value Production suitability checks: recognized names alone do not make Windows paths, root callback URLs or activation flags suitable for Azure. No PayOS credential was substituted from E2E. No new URL, client ID, key or business fact was invented.

### 10.3 Controller investigation: confirmed and unconfirmed

**Confirmed:** the previous mutation's intended Cloudinary outputs are now present and match root; there is no Gemini secret; the original intent and metadata backup remain intact. Current read-only invocation of the original wrapper's runtime/replica comparison functions completes successfully: both current snapshots match and repeated serialization of the same object has one form. No current repeatable failure was found in those functions.

**Confirmed diagnostic defect:** the original wrapper catch persisted only exception type and overwrote its transient state with a generic STOP. It did not preserve failing source line, execution stage, safe category or whether the inner deploy script returned its success object. This prevents attribution of the historical stop to a precise post-write check from the retained evidence.

**NOT CONFIRMED:** a TLS/read transient, provider failure, secret-preservation comparison failure, metadata drift, or wrapper comparison error as the original cause. None is promoted from hypothesis to root cause. Current successful checks do not retroactively prove the original old-value comparison finished. Original old credential values were intentionally not backed up, so their historical equality cannot be reconstructed from names/reference metadata.

Accordingly, **no subsequent group was staged**: the user's explicit prerequisite to determine the controller stop cause remains unmet. The original staging script was not rerun; intent was not deleted, changed to PASS or bypassed with a new directory/version. No recovery mutation or approval to waive this requirement is implied by making root authoritative.

Safe next work is to preserve the old operation, retain the separate current-state reconciliation, and require any future approved recovery controller to persist safe stage/source-line/write-intent diagnostics before another mutation. Recovering more detail requires original process/error evidence if available; it cannot be manufactured from a successful current GET. Any proposal to continue despite the unrecoverable historical diagnostic gap must be presented as an explicit recovery decision, not silently treated as a fixed root cause.

### 10.4 Validation and remaining owner inputs

- Mapper Python syntax and local fixture checks PASS: three PayOS aliases; concrete index/map matching; rejection of unrecognized keys; missing-root handling; no synthetic secret values in serialized output; no Azure calls or permission to stage.
- JSON mapping generation PASS: 47 variables, zero unrecognized, no values emitted. Fresh read-only provider and Azure checks described above; no claimed Azure E2E.
- Needed root inputs: LiveKit WSS/API credentials; Firebase authorized service-account JSON **or** path; approved Google client IDs; Assessor company/representative/contact/storage/font configuration, with other business terms reviewed before enablement. Configure these securely outside chat; no request to copy/paste secrets.
- Provider action: investigate Brevo permissions/sender/IP policy and the GitHub App webhook mismatch. No email, payment, OAuth consent, installation token or webhook event was generated.
- Runtime binding remains a separate approved rollout after DP preservation/compatibility/rollback proof. No restart, revision deployment, key-repository/discriminator change, production backup access, DB change, migration, scoring, CORS write or worker activation occurred.

## 11. Separate recovery for NEW groups — prepared for approval

### 11.1 Reconciled Cloudinary, immutable original evidence

Fresh semantic read confirms exactly three previously staged Cloudinary values match current root `.env`; six secret names total; no Cloudinary runtime references. Current revision remains `uninet-backend-api--0000003`, Healthy, health 200, worker-off checks PASS. The original intent and pre-write metadata backup were not modified or replayed.

**Resolved outcome:** intended Cloudinary secrets exist with correct current contents. Nothing requires rewriting or deleting these secrets.

**Unresolved history:** exact original exception location, whether every original post-write check completed, and original old-secret value equality. Those cannot be reconstructed from the retained metadata. Additional original process evidence could help if it exists; absent that evidence, do not claim a specific root cause. A current healthy workload/reference check is not proof of historical secret-value equality.

The latest user request permits designing a separate recovery path. New-group approval explicitly acknowledges this narrow historical diagnostic gap and relies on a **new in-memory baseline** of every existing secret. It does not revise the old journal to PASS, retry Cloudinary, or assert a lost historical fact.

### 11.2 Controller and safety boundaries

New files:

- [prepare-new-secret-staging.ps1](../../scripts/azure/prepare-new-secret-staging.ps1): default is read-only preview; root `.env` is the only credential source. Fixed allowlisted groups/versioned names; no Cloudinary route. No env/image/traffic/volume/feature mutation branch.
- [secret-staging-recovery-core.ps1](../../scripts/azure/secret-staging-recovery-core.ps1): create-only operation lock; sequential create-only event files; flushed durable intent before exactly one submit; safe error stage/type/source-line/certainty; no raw response or error text.
- [test-secret-staging-recovery.ps1](../../scripts/azure/test-secret-staging-recovery.ps1): isolated synthetic tests without Azure credentials or network.

Preview reads app, revisions, replicas and RG deployments; verifies one active Healthy latest/ready revision, health 200, unchanged OFF flags, complete enumerations and candidate names absent/unreferenced. It neither reads secret values nor creates a mutation journal.

Apply requires matching `ApprovedGroup`, fresh `ExpectedHealthyRevision`, `ExclusiveDeploymentConfirmed` and `AcceptHistoricalDiagnosticGap`. The last switch represents the new, explicitly approved recovery decision, **not** a claim that Cloudinary failed or should be retried. A fixed per-group local journal refuses another invocation once its lock exists. Do not change account/machine/journal directories to evade it.

Before write, read old secrets in RAM, merge only absent new names, repeat production/secret comparison, then flush intent. One PATCH updates only `properties.configuration.secrets`; existing secrets are carried forward, not rotated. No values in argv, generated files, logs or reports. After write, re-read secrets and require complete content equality plus unchanged configuration/template/revisions/replica readiness/restart metadata and health. Any transport interruption, mismatch, incomplete read or drift stops; no retry, rollback or second group runs automatically.

The existing ARM helper has no write retry. Serial JSON comparisons are deliberately conservative and may STOP on representation differences; such a STOP requires read-only reconciliation, not bypass. No claim of distributed atomic exclusion is made: Azure external changes can race between reads and PATCH when no usable ETag is available. The explicit exclusive deployment window and immediately repeated checks remain mandatory. A local lock alone cannot exclude another Azure operator.

If a future invocation stops: preserve all events/lock; read app/secret names/values in RAM and compare with root/recorded intended names; inspect active revisions and Activity Log where available; never rerun `-Apply`, choose a fresh version, delete the lock, or auto-remove a secret. If the process lost its old in-memory values, mark historic equality unverified. A further recovery needs a specific decision on the observed durable state.

### 11.3 Exact candidate writes, each separately approved

All writes target only the existing Container App through API `2024-03-01`. Each row is **one PATCH**, with the existing complete secret collection preserved plus the listed new entries. No env binding accompanies these writes.

| Group | Exact NEW secret names | Source in root / validation | Recommendation |
|---|---|---|---|
| Gemini | `uninet-gemini-apikey-20261127r1` | `Gemini__ApiKey`; fresh model-list auth 200 | First group to approve: 1 secret |
| PayOS | `uninet-payos-clientid-20261127r1`, `uninet-payos-apikey-20261127r1`, `uninet-payos-checksumkey-20261127r1` | Current root `PAYOS_CLIENT_ID`, `PAYOS_API_KEY`, `PAYOS_CHECKSUM_KEY`; canonical `PayOS__*` wins if present, even empty, matching source | 3 storage-only candidates; provider auth NOT VERIFIED; return/cancel gate affects binding/use, not passive storage |
| GitHubOAuth | `uninet-github-clientid-20261127r1`, `uninet-github-clientsecret-20261127r1` | Root `GitHub__ClientId/ClientSecret`; no consent/token exchange performed | 2 storage-only candidates; explicit approval can stage without enabling OAuth; DP/return-target gates remain |
| GitHubApp | `uninet-githubapp-clientid-20261127r1`, `uninet-githubapp-clientsecret-20261127r1`, `uninet-githubapp-webhooksecret-20261127r1` | Corresponding root `GitHubApp__*`; PEM JWT auth 200 establishes App key/App ID only, not OAuth client-secret validity | 3 storage-only candidates; no App activation; provider webhook mismatch remains |
| AssessorBrevo | `uninet-assessor-brevo-apikey-20261127r1` | Root `AssessorOnboarding__Brevo__ApiKey`; both allowed reads 403 permission_denied | Defer until provider permissions clarified, or explicitly approve unverified credential storage only |
| AssessorSmtp | `uninet-assessor-smtp-username-20261127r1`, `uninet-assessor-smtp-password-20261127r1` | Root SMTP Username/Password; SMTP auth NOT VERIFIED; selected provider is Brevo | Alternative only, do not stage both mail providers by default |

App ID, sender addresses, model names, return URLs and business data are not secret-staging mutations. The App PEM is present via root path and provider-verified, but **not included in this text-credential controller**; a separate secret-volume/inline-PEM review and transport-size/file-handling proposal is still needed. PFX certificate/password and DP key repository are deliberately outside these candidates. This proposal does not pretend the above three App entries complete its cryptographic deployment.

Read-only preflight succeeded for all six candidate groups (Gemini, PayOS, GitHubOAuth, GitHubApp, AssessorBrevo and AssessorSmtp) against `0000003`. Candidate existence/reference checks cover all enumerated revision templates, not just the active one. Previews never establish provider validity for untested client secrets. Brevo and SMTP are alternatives; this is not a proposal to stage both by default.

### 11.4 Explicit state distinctions and missing inputs

- ROOT_ENV_PRESENT: Cloudinary, Gemini key, PayOS credentials, GitHub OAuth/App credentials and root PEM path, Brevo and SMTP credentials.
- ROOT_ENV_MISSING: LiveKit URL/API key/API secret; Firebase service-account JSON or path (alternatives); approved Google ClientIds; Assessor company/representative/contact/private-storage/font inputs identified in section 10. Do not mark Brevo credentials missing merely because API authorization failed.
- PROVIDER_AUTH_VERIFIED: fresh local Cloudinary ping, Gemini model-list and GitHub App JWT/App ID checks. No Azure-workload E2E proof.
- PROVIDER_AUTH_FAILED: **not established for credential validity**. Brevo protected reads are denied (403 permission_denied), but invalid key vs permission/IP restriction is unconfirmed. PayOS, SMTP, OAuth token exchange and App client secret remain NOT_VERIFIED.
- CONFIGURATION_INCOMPLETE: GitHub actual webhook URL mismatch, DP persistence/compatibility, return-target validation; PayOS approved return/cancel behavior; Assessor real business/storage details and sender authorization.
- AZURE_SECRET_STAGED: Cloudinary three only. AZURE_ENV_BOUND: none of these integration credentials. FEATURE_ENABLED by this deployment: none. E2E_PASS: none.

### 11.5 Four independent gates

**A — Passive secret staging:** application-scoped unreferenced new names; no runtime template change. DP persistence is not required to store an unused Gemini/PayOS credential. The same applies to passive OAuth/App/email secret storage, while their later usage still needs DP/feature readiness.

**B — Runtime binding:** separate revision-changing approval. Minimal first binding proposal remains the three existing Cloudinary secretRefs and separately `Cors__Origins__0=http://localhost:8081`. Gemini would bind its newly staged ref only after stage verification. None applied now.

**C — Activation/E2E:** requires provider contracts, narrowly approved test identities/events/data, and authorization for any email/payment/webhook/sync side effect. No blanket worker activation.

**D — DP restart safety:** current backup is not persistence/legacy compatibility proof. No key-ring/discriminator/provider path change, mount, production key transfer or Backend restart is included. Resolve compatibility and rollback before B/C where runtime replacement/protected data is involved.

### 11.6 Approval requested, not executed

Recommended first approval: **one Gemini secret-only PATCH**, adding `uninet-gemini-apikey-20261127r1` from root `.env`, preserving all six current secrets and all runtime settings. Explicitly accept that the old Cloudinary exception location cannot be established, without replaying or amending that operation. Fresh preflight and the operation lock must still pass at execution time.

After that approval, the reviewed invocation is:

```powershell
pwsh -NoProfile -File scripts/azure/prepare-new-secret-staging.ps1 `
  -Group Gemini -Apply -ApprovedGroup Gemini `
  -ExpectedHealthyRevision uninet-backend-api--0000003 `
  -ExclusiveDeploymentConfirmed -AcceptHistoricalDiagnosticGap
```

The revision argument must match fresh preflight; do not silently update it on drift. Other rows require their own group approval; no loop applies all rows. This command has **not been run**. No additional Azure writes were submitted during this preparation.

Local checks: recovery orchestration **21 PASS**, existing deployment helpers **19 PASS**, existing real-script mocked workflow **7 PASS**: **47 PASS total**. These cover intent durability, existing-lock refusal, prewrite guard errors, uncertain submit, postwrite failure, interruption and secret-error redaction; existing suites cover protected refs, core-secret drift, no restart proof and stale revision. They are fixture results, not successful Azure PATCH evidence for the new controller. Adapter preview was exercised live read-only; its Apply path awaits approval and actual staged readback.

## 12. Approved Gemini staging — STOP before mutation

User approved exactly one Gemini secret-only PATCH, preserving six existing secrets, with mandatory fresh preflight and STOP on any failed prerequisite. No other group was authorized.

Fresh attempt at `2026-11-27T14:41:13Z`:

- Read-only Azure metadata helper verified subscription authentication, then returned `azureMetadataVerdict=NOT_VERIFIED`, `readErrorCategory=TLS_OR_TRANSPORT_FAILURE`, `exceptionType=AuditError`.
- Public `/health` returned HTTP 200. This does not establish ARM configuration, revision or secret state.
- In accordance with the explicit STOP condition, **the Apply command was not invoked**. PATCH count: **0**. No write outcome is uncertain because no write was submitted.
- Additional read-only controller preview (`-Group Gemini`, no `-Apply`) also stopped at `PREFLIGHT`, `RuntimeException`, reported source line 98. No raw exception/body was emitted. This generic controller error does not independently establish a TLS root cause; the separate metadata helper supplied the transport category.
- Gemini operation lock and journal directory are absent. No intent or alternative operation directory was created. The original Cloudinary STOP journal remains present and unchanged; it was not replayed.
- Fresh candidate absence, exact six-secret collection, current revision, competing deployment state and current worker/runtime metadata are **NOT VERIFIED for this attempt**. Earlier verified observations remain historical evidence only.
- No secret staged, env bound, feature enabled, revision deployed, replica restarted/scaled, traffic changed, database accessed, production key material accessed or later group attempted.

Next: restore a trusted ARM read client or use authenticated Cloud Shell with a reviewed compatible adapter. Do not disable certificate validation. Fresh preflight must establish all approved prerequisites before any new execution decision. No mutation retry is justified by health 200 alone. This STOP record does not consume an actual PATCH, but the user-mandated stop is respected for this attempt; no automatic continuation after the failed precondition.

## 13. Windows ARM connectivity diagnosis and Cloud Shell fallback

### Confirmed observations

| Probe | Result |
|---|---|
| Azure CLI | 2.93.0; containerapp extension 1.3.0b4 |
| Authentication context | Expected subscription ID; Enabled. Cached account context alone does not prove ARM connectivity |
| PowerShell | 7.6.10 |
| Standalone Python | 3.13.1 / OpenSSL 3.0.15 |
| CLI bundled Python | 3.14.10 / OpenSSL 3.5.9; requests uses its certifi bundle |
| DNS | management.azure.com resolves to IPv4 4.150.240.10 and IPv6 2603:1030:a0b::10 at observation time |
| WinHTTP proxy | Direct access |
| Process overrides | HTTP_PROXY, HTTPS_PROXY, ALL_PROXY, REQUESTS_CA_BUNDLE, SSL_CERT_FILE, CURL_CA_BUNDLE and AZURE_CLI_DISABLE_CONNECTION_VERIFICATION absent |
| Standalone Python default validated TLS handshake | ConnectionResetError; no peer certificate obtained for chain inspection |
| Python urllib HTTPS | URLError |
| Azure CLI authenticated metadata GET | TLS_OR_TRANSPORT_FAILURE; fresh runtime metadata NOT_VERIFIED |
| PowerShell HTTPS request | HttpRequestException |
| Windows curl unauthenticated ARM root | HTTP 400 with ssl_verify_result=0; no insecure option. Demonstrates that one validated HTTPS exchange completed, not that authenticated ARM GET works |
| Existing WindowsCurl helper authenticated app GET | STOP / RuntimeException; sanitized response omitted. No mutation |
| Backend public health | HTTP 200 |

**Root cause: NOT_VERIFIED.** Failure affects multiple clients; not established as exclusively Azure CLI or urllib. Different runtimes/trust providers exist, but that is not proof of a CA mismatch. Standalone Python on Windows can load OS certificates; a null default cafile does not mean no trusted CAs. The reset prevented observing that peer's certificate chain. HTTPS interception, VPN, network filtering, protocol negotiation and intermittent service/network behavior remain hypotheses. Process proxy/WinHTTP absence does not exclude all system/browser/network intermediaries.

No certificate store, proxy, CLI extension, TLS validation, firewall, backend configuration or application revision was changed. No root cause was inferred merely from curl's successful root request.

### Trusted-read fallback bundle

Prepared [cloud-shell-gemini-preflight.py](../../scripts/azure/cloud-shell-gemini-preflight.py) and the existing [sanitized metadata reader](inspect-env-production-readonly-20261127.py) in `cloud-shell-gemini-readonly-preflight.zip` outside Git. SHA-256:

`9e3a600ec31676694c4dcf76d5ee2d3836d2e559db1c94778712e02a7a8f7612`

The adapter is read-only and compatible with Bash/Python/Azure CLI in Cloud Shell. It checks exact six secret names; candidate absence and no references across revisions; one active Healthy baseline/latest-ready revision; one ready/started replica with restart count 0; OFF flags; no volumes; health 200; complete deployment listing with no running deployment; final metadata stability. Raw ARM responses and stderr are captured in RAM, not printed. It does not call listSecrets/listKeys, retrieve/export tokens, read root `.env`, or offer a write mode.

Local validation: Python syntax PASS; **8 fixtures PASS** (valid baseline, candidate exists, worker enabled, wrong revision, restarted replica, failed health, transport unavailable and competing deployment). Fixtures are not Cloud Shell/Azure PASS. Cloud Shell authentication/TLS and live preflight remain **NOT VERIFIED** until operator execution. The Portal session previously exposed to the agent is expired; no active Cloud Shell control is assumed.

Upload the zip using Cloud Shell's authenticated private upload, then run:

```bash
sha256sum "$HOME/cloud-shell-gemini-readonly-preflight.zip"
python3 -m zipfile -e "$HOME/cloud-shell-gemini-readonly-preflight.zip" "$HOME/uninet-gemini-readonly-preflight"
python3 "$HOME/uninet-gemini-readonly-preflight/cloud-shell-gemini-preflight.py"
```

The hash must match before extraction/execution. No credentials are included in the zip. Do not create Cloud Shell storage or other resources as part of this fallback. A STOP is not permission to change flags, rename the secret or bypass a journal.

### Secret transfer design — proposal only, not implemented or performed

Root `.env` remains on Windows. Do not upload it or assume it exists in Cloud Shell. Proposed secure transfer for a separately approved Cloud Shell write adapter:

1. In the authenticated private Cloud Shell session, generate a dedicated ephemeral RSA wrapping key, restrict private file/directory access to 0600/0700, and export only its public key and fingerprint. Do not use production DP keys or existing credentials.
2. Verify that public-key fingerprint through the authenticated session. A local Windows helper reads only root Gemini__ApiKey in RAM, encrypts it with a random AES-GCM key and nonce, wraps that key with RSA-OAEP-SHA256, and authenticates exact subscription/app/secret name plus one-operation ID as associated data. No plaintext secret in console, arguments, history or files.
3. Upload only the encrypted envelope via the authenticated private channel. Cloud Shell unwraps in RAM, verifies associated data, and transmits the approved PATCH over validated TLS with an in-memory authenticated HTTP client. No az --body plaintext argv or plaintext request file.
4. Preserve operation intent and compare six prior secret values in RAM before/after. Require a fixed create-only operation lock and exactly one submission; no transport write retry. Keep only sanitized receipts. Securely remove ephemeral transport artifacts only after terminal reconciliation, with scoped cleanup authorization; never remove the original Cloudinary journal.

This design needs implementation and tamper/target/nonce/journal/failure-path tests before mutation approval. It is **not** an available write command, and generating/uploading an envelope has not occurred. No secrets were transferred. No new Azure identity/RBAC/SAS/Key Vault/storage is proposed.

### Exact mutation diff and approval boundary

Unchanged from the existing approved content: one PATCH to the existing Container App `properties.configuration.secrets`, carrying forward all six existing entries exactly and adding only `uninet-gemini-apikey-20261127r1` from root Gemini__ApiKey. No template/env/image/traffic/volume/scale path, no activation. New transport execution requires the user's separate approval **after** its adapter/security review/tests and fresh trusted read preflight PASS. Windows controller approval is not silently extended to Cloud Shell or WindowsCurl writes.

Current outcome: **STOP / PATCH submission count 0 / Gemini NOT_STAGED**. Gemini local lock remains absent; Cloudinary original STOP journal remains intact. Production was not mutated by this work; current ARM runtime invariants remain NOT_VERIFIED, health 200 only. No next integration group attempted.

## 14. Cloud Shell secure Gemini write adapter — ready for review, not execution

User supplied actual `CLOUD_SHELL_READ_PREFLIGHT_PASS` for baseline 0000003, exact six secrets, candidate absence/unreferenced, no competing deployments, workers OFF and health 200. This is accepted as operator evidence at that time; it is not secret staging or a replacement for fresh execution-time checks.

Implemented the [secure transport runbook](UNINET_CLOUD_SHELL_GEMINI_WRITE_PREPARATION_20261127.md), [Cloud Shell CLI](../../scripts/azure/cloud-shell-gemini-write.py), [crypto/journal core](../../scripts/azure/gemini_secure_stage.py), [Windows root-only sealing helper](../../scripts/azure/seal-root-gemini.py) and [synthetic tests](../../scripts/azure/test_gemini_secure_stage.py).

Design: RSA-3072/OAEP-SHA256 wrapped AES-256-GCM envelope, independently pinned request fingerprint and ciphertext digest, exact destination/operation/challenge/expiry binding; private Cloud Shell transport files; fixed operation lock; fsynced append-only event files; keyed preservation proof for six old secrets; at most one PATCH with no retries/redirects. Read-only inspect can reconcile a lost response without replay or overwriting history. Root file is never uploaded; no actual root credential was read by the sealing helper during this task.

Local result: **25 tests PASS**, including nine subcases covering actual transport guard responses; syntax checks and secret-redaction fixture checks PASS. Actual HTTP adapter tested through a synthetic opener for one-submission timeout and target/body/redirect rejection. No live Cloud Shell write test; Linux private-filesystem behavior and dependency availability still require the bundled self-check/real init. No Production API request was made by these fixtures.

Exact candidate mutation remains one app-scoped secrets PATCH preserving all six entries and adding only `uninet-gemini-apikey-20261127r1`. No binding, restart, revision, scale, traffic, volume, worker flag, DP or database change. No later group. Approval must explicitly cover Cloud Shell transport/init/encrypted transfer and one Gemini PATCH. The fixed operation is not initialized during preparation; original Cloudinary journal is untouched.

The companion runbook contains upload list, fingerprint/hash verification, Windows sealing, fresh preflight, future one-shot execution, read-only recovery and limitations. Stop for user review now; **PATCH count 0, encrypted real-secret transfers 0, Gemini NOT_STAGED**.

Prepared bundle `cloud-shell-gemini-write-prepared.zip` SHA-256: `a7a7732e230150eb965c9abe2ddd5e2fd58d63cb1983f08a508413f0c2e64c2e`. It contains the two Cloud Shell runtime modules, fixture tests and runbook only. Windows sealing helper remains local in the repository. No real transfer keys, requests or credential envelopes are bundled.

## 15. Approved Phase A — Portal connectivity STOP

The user approved upload/self-check/fresh read preflight, filesystem persistence validation, private transfer initialization and encrypted transfer, but explicitly **did not approve execute or PATCH**.

Local checks completed:

- Bundle SHA-256 equals the reviewed `a7a7732e230150eb965c9abe2ddd5e2fd58d63cb1983f08a508413f0c2e64c2e`.
- Windows Gemini operation.lock absent.
- Original Cloudinary journal still `STOP_RECONCILE_NO_REPLAY`; no journal mutation/replay.

Agent opened Azure Portal using the integrated browser. Home rendered an authenticated account menu but reported **Error fetching tenants**. Observed browser request failures: GET `management.azure.com/tenants` and Portal batch requests returned `net::ERR_CONNECTION_RESET`. The displayed directory could not establish the approved subscription context. No resource write/deployment action was clicked. Portal's own tenant/batch discovery is metadata activity, not the approved secret PATCH.

As requested, STOP on error: no Cloud Shell upload, no Cloud Shell synthetic tests, no fresh Cloud Shell ARM preflight, no filesystem/persistence validation, no init/transfer request, no root-key sealing, no envelope upload, no listSecrets read, no execute/PATCH. Existing remote operation artifacts were not accessed or reset. Earlier user-supplied read-preflight PASS remains historical and is not promoted to this attempt's success.

Resume requires the user's working authenticated Cloud Shell browser session shared with the agent, or operator execution of the reviewed Phase A read/test commands. Do not create new Cloud Shell backing storage, reset transfer state or relax TLS. Once accessible, verify existing state/persistence before init; do not assume HOME is persistent merely because tests can create files. Phase A is incomplete, so no ready-to-execute certification is issued. Phase B remains separately unapproved.

## 16. Shared Cloud Shell verified accessible; persistence gate failed

After the user shared the current Portal tab, the agent accessed the existing Cloud Shell terminal. Screen-reader mode exposed the actual terminal output. The session banner states: `Your Cloud Shell session will be ephemeral so no files or system changes will persist beyond your current session.`

Read-only terminal commands confirmed:

```text
findmnt -T "$HOME" -o TARGET,FSTYPE
TARGET FSTYPE
/      overlay

test for "$HOME/clouddrive": UNINET_NO_CLOUDDRIVE
```

This confirms the current fixed journal/key directory under HOME cannot be relied on across Cloud Shell session replacement. It does not imply any Azure Files resource is missing: the approved application keyring share is a different resource and was not accessed or repurposed.

STOP before creating the transfer state, wrapping/HMAC keys, real envelope or uploading credentials. No bundle/test upload or execute occurred in this resumed attempt. No Azure PATCH, production change, journal reset, Cloud Shell restart or backing-storage provisioning was performed. The earlier user-provided ARM preflight PASS remains historical; fresh runtime state is not established by these filesystem checks.

Next decision: use an existing approved persistent Cloud Shell backing mount if one is available, or separately approve a reviewed durable-journal alternative. The current adapter fixes state under HOME, so a different storage location or encrypted external recovery design needs implementation/review before use; do not simply symlink an arbitrary mount or reuse the production DP share. Creating backing resources or changing the write recovery model is outside this Phase A execution approval. No additional transport preparation can turn ephemeral overlay into persistent storage without that decision.

## 17. Ephemeral blocker — durable-state architecture prepared

See [comparison, coordination protocol, costs, limitations and tests](UNINET_GEMINI_DURABLE_JOURNAL_OPTIONS_20261127.md).

Compared official Cloud Shell Azure Files persistence, Windows authoritative journal with ephemeral ARM executor, and encrypted external recovery bundle. Recommend Windows coordinator to avoid new Azure resources **only if** a live authenticated coordination route is verified. Offline ACK files or ephemeral local locks do not establish live durable coordination. No such transport was implemented or assumed available. A dedicated supported Cloud Shell backing share is the simpler operational fallback if live-channel complexity is excessive; resource/cost/mount approval is separate. The Data Protection share must never be reused.

Prepared a synthetic-only protocol model with durable consumed authorization before one mock dispatch, session/challenge/target-bound authenticated ACK, read-only recovery and no replay after uncertainty. **12 fault-injection tests PASS**, including all eight requested failure categories plus lost/tampered ACK and duplicate grants. No real credential, Azure API, init, envelope transfer, PATCH, journal reset or deploy. Old Cloudinary artifacts and existing bundles remain unchanged.

Limitations explicitly retained: no Azure idempotency key/CAS proof, external operator race between read and write, no atomic coordinator-liveness/Azure-dispatch guarantee across network partitions. Windows lock is not exclusion of Portal/CLI operators. Missing implementation gates: live private route, DPAPI/ACL checkpoint persistence and actual cross-session recovery tests. This is READY FOR ARCHITECTURE REVIEW, not READY FOR PATCH. Gemini remains last verified NOT_STAGED; no fresh Production correctness assertion from fixtures.

## 18. Dedicated official persistent Cloud Shell storage proposal

User chose official Cloud Shell persistence instead of continuing Windows Coordinator. See [complete resource/cost/setup/adapter-review and persistence plan](UNINET_DEDICATED_CLOUD_SHELL_STORAGE_PREPARATION_20261127.md) and [regional public pricing evidence](UNINET_CLOUD_SHELL_STORAGE_RETAIL_PRICES_20261127.json).

Live Cloud Shell read-only inventory: subscription Azure for Students Enabled; only account `stuninetdp395259d2`, only share `github-keyring` (SMB/Hot/1 GiB). Both excluded from Cloud Shell use. Microsoft.Storage Registered; Southeast Asia quota 1/250; observed location policy permits Southeast Asia. Effective RG management permissions include actions `*` without exclusions; data-plane/mount access and all denies are not established by that alone.

Propose new account **stuninetcs395259d2**, existing RG, southeastasia, StorageV2 Standard_LRS; single-user Classic SMB Hot HDD pay-as-you-go share **uninet-cloudshell**, quota **6 GiB**. Account-name availability pending; never silently substitute a name/region/tier/quota. No new RG, paid optional service, VNet or ACA mount. Approximate retail data storage $0.1656/month for 6 API billing units; illustrative transaction scenario totals $0.306/month plus metadata/transfer/tax. Not an invoice, quota-based charge or spending cap; final offer/credit review needed.

Setup after approval: create/read back exact resources, separately Reset User Settings and select the exact existing dedicated account/share in Cloud Shell. Reset may lose ephemeral files/session but does not restart Backend. Prove synthetic marker/append-only lock/events and private modes across a new Cloud Shell session before transfer initialization. Keep Gemini state in persistent HOME image; reject ephemeral/wrong/DP mount, validate ancestors and strengthen parent-directory fsync before live adapter use. Existing adapter/bundle not modified by this preparation.

No listKeys, secret values, DP data, real credential transfer, Cloud Shell preference reset, mount, resource create, Gemini init/PATCH, production runtime mutation or Windows Coordinator development. Reconnected existing ephemeral Cloud Shell only to run metadata reads. READY FOR DEDICATED STORAGE APPROVAL; Gemini remains last verified NOT_STAGED and Phase B unapproved.

## 19. Approved dedicated storage provisioning — partial success, STOP

See [execution intent, actual readback and remaining stages](UNINET_DEDICATED_CLOUD_SHELL_STORAGE_EXECUTION_20261127.md).

Fresh checks passed: exact proposed account name available, correct Enabled Azure for Students subscription, Storage Registered, regional quota 1/250, policy permits southeastasia, RG management permissions include `*`, public retail prices unchanged from approval.

Exactly one PUT dispatched for **stuninetcs395259d2**. Response parsing raised JSONDecodeError, so all subsequent write steps stopped. Read-only ARM reconciliation confirmed **Succeeded**, StorageV2 / Standard_LRS / southeastasia, HTTPS-only true, minimum TLS1_2, anonymous blobs false, shared-key true, public network Enabled/default Allow/bypass None, HNS/SFTP false. NFS is not enabled (readback null). No cause for the non-JSON/empty response is asserted.

Resource ID: `/subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.Storage/storageAccounts/stuninetcs395259d2`.

No retry/delete or alternative resource. Share creation NOT ATTEMPTED; Cloud Shell settings reset/mount NOT RUN; synthetic sessions A/B NOT RUN. No DP account access, Backend mutation, Gemini transfer state, API key transfer or Gemini PATCH. Persistent readiness remains **NOT VERIFIED / CLOUD_SHELL_PERSISTENCE_READY=NO**. Resume must reuse the confirmed account and reconcile share state, not rerun account creation.
