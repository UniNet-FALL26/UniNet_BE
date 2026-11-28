# Option A — Azure Files Data Protection compatibility and migration gate

## Decision and work actually completed

**Option A remains preferred; Azure runtime compatibility is NOT VERIFIED.** The existing Job configuration was rejected; that is not proof that a regular Container App cannot safely mount the same storage. Do not abandon Files based on a broader claim than the evidence supports.

This continuation:

- Fresh read-only ARM lookup verified `uninet-env/uninet-dp-smb` → account `stuninetdp395259d2`, share `github-keyring`, access `ReadWrite`.
- Re-read current official mount documentation and issue #1906: no new technical answer establishes the rejected Job's support boundary.
- Built existing synthetic-only .NET 8 executable: **0 warnings / 0 errors**.
- Ran seed and verify as **two separate local Windows processes: PASS/PASS**, read/write/create, same persisted synthetic key membership, GitHub/Assessor credential-purpose Unprotect, wrong-purpose and wrong-application CryptographicException rejection. ACL-protected temporary fixture, no production inputs; owned fixture cleaned by existing helper.
- Identified a concrete gap: the signed synthetic executable requires Job execution identifiers. It cannot be relabeled as a regular Container App probe without a reviewed evidence-binding change. No fabricated Job execution variables or altered image were used.
- No Azure resource creation, Job retry, real key transfer, Backend revision/image/mount change, DB access, FE change, sync, consent or worker activation.

Build output: outside repo under `D:/uninet/artifacts/dp-files-compatibility-20261128/bin`. Commands: `dotnet build scripts/azure/DpPersistenceRehearsal/DpPersistenceRehearsal.csproj -c Release -o <artifact-bin>`; `test-dp-persistence-local.ps1 -RehearsalDll <artifact-bin>/DpPersistenceRehearsal.dll`.

**Limits:** these tests use Windows storage, not Azure SMB; no UID1654/CIFS/mode claim. They cover synthetic `UniNet.AssessorOnboarding.Credentials.v1`, not historical `Profile.v1` ciphertexts, certificate decryption or current production key bytes. PASS is not a production migration proof.

## Mount boundary — current evidence

| Dimension | Verified | Not yet proven |
|---|---|---|
| Environment storage definition | Existing correct Files identity and ReadWrite | Application mount/access correctness |
| Existing environment | Legacy shape: workloadProfiles null in latest reads | Which exact options API/provider accepts for regular Apps |
| Jobs API2024-03-01 | Previous PUT rejected `ContainerAppVolumeMountOptionsNotSupported` | Whether individual options, resource kind or environment caused rejection |
| Container Apps | Microsoft docs show AzureFile mountOptions on app volumes | Current legacy SEA app runtime acceptance of the exact reviewed string |
| Production | Last read 0000003 Healthy; no mount; one default-ring file metadata observed in prior task | Key survival after replacement, precise deployed discriminator/source parity, historical decryptability |
| Cloud Shell mount | Separate Cloud Shell share works, reports 0777/noperm | Irrelevant to App UID/private-file guarantees; do not substitute Cloud Shell share |

Exact previously reviewed options remain:

`uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1`

Process UID/GID must actually be 1654:1654. `USER` in image and mount uid/gid solve different layers. Modes must be observed on files/directories; chmod success on CIFS alone is not proof. Mount modes do not exclude an Azure principal possessing the account key. Require both process-level restrictions and trusted storage/management access; no root/0777 workaround.

Current documentation also describes environment managed-identity SMB support via newer preview API; that requires environment/storage/RBAC changes. It is **not** a proven fix for mountOptions and is not silently applied to existing key-authenticated `uninet-dp-smb`.

Sources: [Microsoft ACA mount guide](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts), [current support issue](https://github.com/microsoft/azure-container-apps/issues/1906), [prior exact schema/product-response analysis](UNINET_MOUNTOPTIONS_SUPPORT_BOUNDARY_20261127.md). Issue still Needs: triage with no substantive resolution in this read.

## Concrete next synthetic probe — separate approval required

Use the **same existing environment**, but a new **regular Container App** to test the resource kind used by Production. This is not a disguised replay of `uninet-dp-rehearsal`: the old failed Job/journal remain untouched and their outcome stays documented. New resource scope must be explicitly approved before creation:

| Field | Proposal |
|---|---|
| Resource | `Microsoft.App/containerApps/uninet-dp-files-compat` in existing rg-uninet-student/uninet-env, southeastasia |
| Ingress | None; no custom domain, public callback or production traffic |
| Capacity | 0.5 CPU / 1 GiB, min/max 1 during bounded test; no Dedicated profile |
| Identity/secrets | No Production credentials or DB connection; no new identity/RBAC; optional synthetic-only signing secrets after review |
| Volume | Existing `uninet-dp-smb`, exact reviewed options, `/mnt/uninet/github-keyring` |
| Writes | Only fresh reviewed synthetic subdirectory `rehearsal/<operation-id>`; no production ring files enumerated/read/modified |
| Image | New immutable **synthetic-only** revision of probe supporting actual app revision+replica binding; no Backend image change; no old tag overwrite |
| Evidence | Actual ARM app/revision/replica + verified receipt/check outputs; same namespace, different replica/container in B; no fake Job ID |
| Execution | A seed once, B verify once after controlled replacement of **test app only**; no automatic seed retry |
| Window | 30-minute target test window; actual billing not capped by a command timeout; monitor/reconcile if control plane unavailable |
| Cleanup | Separately included scope should stop/delete only this test app and synthetic signing access after capturing evidence; no share/account/environment deletion or old-journal deletion |

Why new image/source review is necessary: [signed probe](../../scripts/azure/DpSignedRehearsal/Program.cs#L35) requires `CONTAINER_APP_JOB_EXECUTION_NAME` and job name. A regular App must bind receipts to actual revision/replica via inspected ARM metadata, independent phase-specific verification key and challenge. Add all three current purposes (GitHub tokens, Assessor credentials and Assessor profile), positive persistence, wrong-app/purpose and certificate fixtures, no-symlink ancestor validation, durable page/manifest receipt writes. Do not turn every exception into a negative crypto PASS.

Acceptance: deployment validation and readback retain exact options; actual CIFS; UID/GID1654; read/write/create/fsync/readback; 0700/0600 observed; signed receipt/manifest matched; A/B different containers; persisted original synthetic IDs/revocations; Unprotect all synthetic purposes; wrong-purpose/app rejected with CryptographicException. If options rejected or private access fails, **STOP** and reconcile/retain artifacts; no automatic mount-option reduction or different SKU/environment. ARM Succeeded alone insufficient.

Costs: no new storage account/share/LAW is proposed, but test app compute and Files transactions cost money. Prior SEA rates were 0.000034 USD/vCPU-second + 0.000004 USD/GiB-second: 30 minutes at .5CPU/1Gi ≈ **$0.0378 active-rate scenario**, before grants/transactions/tax. This is a prior public-rate estimate, not fresh offer-specific quote or hard cap; refresh pricing before resource approval execution. A running app left beyond the window continues billing. No resource was provisioned here.

## Production key preservation — gates, not assumptions

1. Pin actual current revision/replica/image digest and effective DP registration before any transfer. Existing source sets application `UniNet.GitHubIntegration`; later Assessor path registration can set `UniNet`. Verify the effective deployed value; do not change either merely to standardize names.
2. Purposes remain exactly `UniNet.GitHubOAuth.Token.v1`, `UniNet.AssessorOnboarding.Credentials.v1`, `UniNet.AssessorOnboarding.Profile.v1`. Old ciphertext requires matching original key IDs/material, wrapping dependencies, application discriminator and purpose chain. An ID match alone is insufficient.
3. Previously approved backup: 1 current key, zero revocations, DPAPI/ACL/byte restoration PASS at its captured time. This task did not reopen it or read key XML. Prior read-only DB inventory found zero GitHub protected values then and six Assessor ciphertexts with four different IDs. Those are historical facts, not a current proof of absence/compatibility.
4. Before transferring real keys, perform separately approved metadata inventory and protected-byte comparison of current ring vs backup; no overwrite or assumption the old backup is still complete. If new keys/revocations exist, capture a newly approved protected backup before proceeding. Preserve old keys including expired/revoked elements.
5. A fresh read-only protected-column/key-ID inventory can establish coverage but cannot prove decryption. Rehearse import with synthetic keys and approved samples/Unprotect comparison in an isolated protected process, output booleans only. Do not mutate/resave records or expose plaintext. Missing historical IDs remain a blocker, not a reason to reset Assessor data.
6. Copy to an approved isolated production-ring subdirectory with no-overwrite/manifest guards only after separate key-transfer approval. Never mount an empty directory over the running key location, concatenate XML blindly or let auto-generation create a replacement ring before validating completeness.

## Cutover and rollback — only after compatibility PASS and approval

**Prepare:** supported access controls + successful test-app persistence; authoritative effective provider/name/purposes; fresh complete protected backup; keys/certificates and readonly inventory coverage; immutable baseline image identity; preserved DB/JWT/registry metadata; maintenance/exclusive write window. No business workers enabled.

**Stage real repository:** guarded restore from verified backup into the chosen Files subdirectory; validate file manifest/IDs/revocations/encryptors in protected memory; preserve certificates needed for existing encrypted keys. Protect future keys with the reviewed existing certificate if compatible; adding a certificate is not evidence old keys decrypt. This is a separate approval, not performed now.

**Candidate:** environment-only revision if current binary supports the validated filesystem path/certificate binding. Add the mount and point only the correct existing GitHub ring setting to it; do not introduce Assessor KeyRingPath that changes ApplicationName. Preserve callbacks and Vercel target plan. Validate startup/health, synthetic cryptographic roundtrip and approved old-data readback without plaintext output. No OAuth consent/link/sync/scoring. Do not rebuild Backend merely for path/env settings; source parity must still be verified.

**Rollback prerequisites:** a revision restart cannot restore ephemeral files. Before cutover, make the rollback configuration/image able to access the same complete persistent ring and decrypt all original and any newly generated keys. If candidate generated a new key, do not revert to an incomplete old backup; retain the union of valid keys/revocations. Certificate history retained. Prefer a replica plan tested separately; no zero-downtime claim in current Single mode. If health/crypto validation fails, stop new operations and use explicitly approved rollback with compatible repository—not blind traffic switch or key deletion.

**Rollout now:** BLOCKED. Runtime setting updates, real key movement and Production replacement are not authorized/attempted by this report.

## Blob fallback if the regular-App Files probe fails

Do not conclude Files universally unsupported yet. If exact private mount cannot be accepted/proven, propose:

- Existing DP StorageV2 account, private blob container `uninet-dp-keys`, repository blob `keyring.xml`; no Cloud Shell share reuse or new account inherently needed.
- `Azure.Extensions.AspNetCore.DataProtection.Blobs` provider; app identity with minimum scoped Blob data access; optional X.509 key encryption using reviewed certificate. New identity/RBAC/container/provider/image changes all require separate approval. No SAS/secret in public URL.
- This is source/provider migration, so new immutable Backend image and changes to readiness's current filesystem-path requirement are necessary. Keep application name/purposes unchanged. Do not fake Directory.Exists to satisfy the old validator.
- Import every original XML key/revocation element through a reviewed repository-aware importer; no-overwrite/ETag guards, stable IDs/material/encryptors; synthetic filesystem→Blob→filesystem compatibility and concurrent-writer tests. Preserve full XML semantics, not concatenated text or a new empty ring.
- Rollback must include Blob-generated keys when returning to filesystem, under a controlled key-write window; keeping only the pre-cutover file backup is insufficient. No record rewriting needed/allowed merely to migrate storage. Missing historical keys stay missing until recovered.

Fresh public Retail API query for SEA General Block Blob v2 Hot LRS (non-HNS) returned data $0.020/GB-month at initial tier, writes/list-create $0.05/10K, reads/other $0.004/10K; later capacity tiers also returned and must not be substituted for initial-tier small storage. Example 1 GB + 10K writes + 10K reads ≈ **$0.074/month** excluding other operations/tax/compute; real ring storage is far smaller, but transactions/rehearsal and any Key Vault service cost extra. Public retail is not student-credit billing proof. No Blob resource or policy was created.

References: [Microsoft DP key repositories](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-8.0), [configuration and key access protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0), [Retail API](https://prices.azure.com/api/retail/prices).

## GitHub continuation preserved

Keep Azure OAuth callback `/api/github/oauth/callback`, App callback `/api/github/app/authorization/callback`, webhook `/api/webhooks/github/app` unchanged. Proposed return maps stay:

```text
GitHub__ReturnTargets__expoWeb=https://uninet-pearl.vercel.app/github/callback
GitHubApp__ReturnTargets__web=https://uninet-pearl.vercel.app
GitHubApp__ReturnTargets__e2e=https://uninet-pearl.vercel.app
```

After DP PASS only: fresh Azure preflight; securely stage/root-only credential refs (no E2E); merge Vercel CORS without overwriting valid origins; validate PEM/certificates/App ID/client pairing and webhook secret; then separate guarded enablement. Keep global/manual/scoped Sync and master workers false. App flag also gates webhook receiving, so enabling must explicitly account for incoming delivery writes even while processing workers are off. Account OAuth FE callback 404/build gap remains a separate owner fix; no FE edits here.

## Final readiness and requested next scope

```text
EXISTING_ENV_STORAGE_IDENTITY=VERIFIED
LOCAL_SYNTHETIC_CROSS_PROCESS_DP=PASS
AZURE_FILES_CIFS_UID_PERMISSION_COMPATIBILITY=NOT_VERIFIED
PRODUCTION_KEY_ID_AND_DECRYPTION_COMPATIBILITY=NOT_VERIFIED
PRODUCTION_RESTART_AND_ROLLBACK_SAFE=NO
GITHUB_RUNTIME_ENABLEMENT=BLOCKED
```

Next concrete approval: prepare/publish the **App-compatible synthetic probe**, then create only `uninet-dp-files-compat` in existing environment with exact options/no ingress/.5CPU/1Gi, run bounded A/B, and stop/remove only test resource under an included cleanup scope. No real keys, production revision, database, old Job replay or backend image change. This proposal moves the investigation to the correct resource kind; it does not claim the unsupported Job can now run or that probe permission is implied by choosing Option A.
