# Phase B — Azure Blob Data Protection migration preparation

Date: 2026-11-28. Status: **DESIGN PREPARED; PRODUCTION CUTOVER BLOCKED**.

## 1. Decision and evidence boundary

Use the official Azure Blob Data Protection provider as the proposed durable repository. Pause the current Azure Files mountOptions approach. Preserve existing Files resources and failed-operation journals.

The [regular App execution report](UNINET_APP_FILES_COMPAT_EXECUTION_20261128.md) records HTTP 400 `ContainerAppVolumeMountOptionsNotSupported`, explicit test-app absence and no seed/verify execution. The earlier Job failed similarly. This establishes rejection of the reviewed configuration in this environment/API; it is not a universal claim that Azure Files cannot work.

This task reviewed source and official provider documentation/source. It did **not** read Production key XML, DPAPI backup, ciphertext or credentials; access the database; create resources; publish images; transfer keys; change Production; or retry Files. No fresh Azure runtime attestation is claimed. Prior runtime observations below retain their dates and limitations.

Only this preparation document is added. Backend registration is intentionally not changed before the deployed discriminator and migration prerequisites are established. Synthetic tests are specified below, **not executed**; no Azure compatibility PASS is claimed.

## 2. Existing source contract

| Concern | Source evidence | Consequence |
|---|---|---|
| Initial registration | [Program.cs](../../UniNet.API/Program.cs#L24): `SetApplicationName("UniNet.GitHubIntegration")` | Explicit application discriminator; preserve it if this is the effective deployed value |
| Filesystem override | [Program.cs](../../UniNet.API/Program.cs#L25): `GitHub:KeyRingPath`, resolved against content root | Without an explicit repository, platform defaults apply |
| Certificate protection | [Program.cs](../../UniNet.API/Program.cs#L34): current certificate and previous certificates | Current PFX/password and any historic decrypting certificates remain dependencies |
| Later global override | [Program.cs](../../UniNet.API/Program.cs#L138): Assessor path sets filesystem repository and application name `UniNet` | This is the same global provider, not an independent Assessor ring. Nonempty path causes the override even when Assessor feature is disabled |
| GitHub purpose | [GitHubTokenProtector.cs](../../UniNet.API/Services/GitHubTokenProtector.cs#L10) | `UniNet.GitHubOAuth.Token.v1` |
| Assessor credentials purpose | [AssessorContractContracts.cs](../../UniNet.Application/Services/AssessorContractContracts.cs#L53) | `UniNet.AssessorOnboarding.Credentials.v1` |
| Assessor profile purpose | [AssessorOnboardingService.cs](../../UniNet.Application/Services/AssessorOnboardingService.cs#L160), [AssessorContractTasks.cs](../../UniNet.Application/Services/AssessorContractTasks.cs#L26) | `UniNet.AssessorOnboarding.Profile.v1` |
| Startup guard | [GitHubDeploymentReadiness.cs](../../UniNet.API/Services/GitHubDeploymentReadiness.cs#L14) | App enable/validation currently requires absolute existing filesystem path and certificate |
| OAuth runtime guard | [GitHubOAuthService.cs](../../UniNet.Application/Services/GitHubOAuthService.cs#L296) | Requires KeyRingPath and Directory.Exists; adding Blob configuration alone cannot make OAuth ready |
| Assessor startup guard | [Program.cs](../../UniNet.API/Program.cs#L100) | Enabled contracts outside Development require Assessor KeyRingPath; must become repository-aware |

All three purposes must remain byte-for-byte unchanged. ApplicationName is part of the cryptographic boundary; matching key IDs alone is insufficient.

The last runtime evidence identifies `/home/app/.aspnet/DataProtection-Keys`, UID 1654, revision `uninet-backend-api--0000003`, no mounted repository. The source suggests `UniNet.GitHubIntegration` when no Assessor path exists. Exact deployed source/image parity and effective options must still be attested before migration; do not choose an ApplicationName from a guess or set Assessor KeyRingPath to satisfy validation.

The [approved backup result](UNINET_CURRENT_KEY_RING_BACKUP_RESULT_20261126.md) records one key, zero revocation files, DPAPI/ACL/byte restoration PASS. It is a point-in-time backup, not proof that the live ring has not changed since. Its private manifest contains identifiers; this task did not reopen it or reproduce key IDs. Future authorized comparison must use exact IDs, descriptor/encryptor types, certificate identifiers, revocations and content fingerprints in a protected manifest.

Historical [D1–D5 evidence](UNINET_AZURE_D1_D5_PREPARATION_20261125.md): six Assessor profile ciphertexts reference four key IDs not found in the inspected rings; GitHub protected columns were empty at that read. Neither observation is a current database inventory. Migrating the one known current key does not repair those six records. Missing keys remain an independent compatibility blocker; preserve records and continue authorized archive/old-runtime discovery. Do not reset records, infer permanent loss or silently ignore failures. Future checks of historical records require separate authorization and output only aggregate success/failure, never plaintext.

## 3. Proposed repository and authentication

```text
UniNet API / IDataProtectionProvider (same application discriminator/purposes)
  -> official Azure Blob XML repository over certificate-validated HTTPS
  -> existing stuninetdp395259d2 / private container uninet-dp-keys / keyring.xml
```

Proposed endpoint:

`https://stuninetdp395259d2.blob.core.windows.net/uninet-dp-keys/keyring.xml`

This is a **proposal**, not an existing verified container/blob. Reuse the existing StorageV2/Standard_LRS account in southeastasia. No SMB mount, Files share change, Cloud Shell storage, new storage account or workload-profile change is required by this architecture.

Use a dedicated user-assigned managed identity (proposed name `uninet-dp-blob`) for a stable principal across candidate/rollback images. Creation, assignment to an app, and RBAC are separate approval items. Prefer explicit ManagedIdentityCredential in Production; do not silently fall back to developer credentials, account keys or SAS. Local synthetic tests use emulator-only credentials, never root env or E2E credentials.

Private container: anonymous access disabled; TLS and existing secure-transfer requirements retained. An authenticated public endpoint is not anonymous access. Existing network policy must permit the candidate to reach Blob; no firewall/private endpoint/VNet changes are assumed. Confirm account Blob capabilities, encryption/network settings and policy before provisioning.

Least privilege proposal: custom data role with blob `read` and `write` DataActions, scoped to this container, no delete/listKeys/role-management permissions. Validate the pinned provider's actual requests in synthetic tests before finalizing the role. Runtime does not create the container. Microsoft documents container-scoped roles; the built-in Storage Blob Data Contributor is a simpler alternative but includes delete and is broader, so it requires an explicit trade-off approval. Management Contributor alone is not Blob data permission. Operator/importer and runtime permissions must be separate and time-bounded where appropriate.

Use a different private synthetic container (`uninet-dp-synthetic`) and separate probe identity for Azure rehearsal so the probe cannot read the Production ring. Both are new resources/permissions requiring approval, not implicitly covered by the previous Files probe approval.

### Encryption and certificate compatibility

Azure Storage SSE encrypts data at rest by default. It does not stop a principal with Blob read access from reading unwrapped key XML. Preserve existing XML encryption descriptors and required private certificates. Retain the current certificate loader and previous-certificate support; verify certificate availability inside Linux without exposing bytes/passwords. A PFX is not a key ring and an old Windows-DPAPI-wrapped XML element is not portable merely because it is stored in Blob.

Explicit repository selection must be accompanied by an explicit key-at-rest protection decision. Prefer the existing compatible PFX mechanism for newly generated DP keys, after certificate delivery and restart recovery are proven. Do not automatically rewrap imported keys or change their material. If existing XML is unencrypted, importing it unchanged preserves that condition beneath SSE; document and approve that security posture or design a separately tested rewrap step. Key Vault wrapping is an optional later design, not part of the minimal plan; it adds resources, permissions, operations and key-version retention dependencies.

## 4. Official package integration and source changes

`Azure.Extensions.AspNetCore.DataProtection.Blobs` **1.5.5** advertises .NET 8 and netstandard2.0 targets. Use the official `PersistKeysToAzureBlobStorage` overload with a BlobClient or URI/TokenCredential. Pin and restore dependencies in an isolated build before modifying the deployment image; choose/pin Azure.Identity based on the resolved compatible package graph.

The versioned 1.5.5 repository implementation stores first-level XML elements under a `repository` root. Updates use ETag preconditions and bounded conflict retries. Consequently, copying one filesystem key XML as the entire blob is incorrect. The initial importer must preserve every element, including revocations, and must not depend on reflection into the internal provider class.

| Backend file / proposed component | Minimum intended change |
|---|---|
| [UniNet.API.csproj](../../UniNet.API/UniNet.API.csproj) | Pin Blob provider and Azure.Identity; inspect transitive dependencies and container publish output |
| [Program.cs](../../UniNet.API/Program.cs) | Centralize DP registration; preserve legacy filesystem behavior for existing local/E2E configs; reject conflicting selectors in Blob mode; prevent late Assessor override |
| New API repository options/registration helper | Validate HTTPS account/container/blob allowlist, selected managed identity, nonempty imported ring and expected discriminator; no automatic filesystem fallback |
| [GitHubDeploymentReadiness.cs](../../UniNet.API/Services/GitHubDeploymentReadiness.cs) | Replace filesystem-only readiness with provider-aware validation while retaining certificate/credentials checks |
| [GitHubOAuthService.cs](../../UniNet.Application/Services/GitHubOAuthService.cs) + new Application interface | Consume provider-neutral repository readiness; Application layer must not depend on Azure SDK |
| Assessor validator in [Program.cs](../../UniNet.API/Program.cs) | Require verified persistent provider, not a fabricated Assessor filesystem path |
| Isolated migration/test tooling | Validate/import/export synthetic XML, protected manifests, conditional initial upload and read-only reconciliation |

Proposed **new** configuration contract, not presently bound by Backend:

- `DataProtection__Repository=AzureBlob`
- `DataProtection__BlobUri=<proposed endpoint>`
- `DataProtection__ManagedIdentityClientId=<approved identity client ID>`
- Expected discriminator and imported key-membership manifest supplied through reviewed migration configuration; never default to a new name on mismatch.

Keep existing GitHub certificate configuration until a separately approved replacement exists. Do not turn off automatic key generation indefinitely as a substitute for correct persistence. For the initial compatibility check, use read-only/no-generation validation so a missing imported ring cannot silently initialize an unrelated ring. The stock provider can treat a missing blob as empty, so an explicit migration-start guard is necessary.

No protector purpose, domain model, business policy, EF migration or Frontend change is needed. New source means a new immutable Backend image is required; env-only deployment cannot install this provider or repair filesystem-specific guards.

## 5. Synthetic test specification and acceptance

All cases start with synthetic random payloads, ephemeral test certificates and a unique test namespace. No Production key, root env, DB, OAuth consent or provider business data. Local emulator test harness must reject non-loopback endpoints. Azure tests require their own approved scope, receipts and bounded compute lifetime.

| Case | Required evidence | Current status |
|---|---|---|
| FS → Blob → FS | Original keys/IDs/descriptors/revocations preserved; three-purpose Unprotect across independent processes in each direction | NOT_RUN |
| Linux restart | Two actual containers, same synthetic blob and discriminator, old ciphertext readable | NOT_RUN |
| Revocations | Import/export revocation elements; revoked key rejected by normal Unprotect; never use dangerous bypass to count PASS | NOT_RUN |
| Certificate fixtures | Unencrypted + PFX-encrypted keys; current/previous cert; wrong/missing cert fails; original encrypted descriptor preserved | NOT_RUN |
| Isolation | All three purposes positive; wrong purpose/application fails specifically with CryptographicException | NOT_RUN |
| Concurrent generation | Independent providers create keys concurrently; no lost keys/revocations after ETag conflict/reload; all resulting payloads decrypt | NOT_RUN |
| Import safety | Duplicate conflicting ID, malformed XML, DTD/entity, unexpected element, oversized input, partial upload, wrong endpoint rejected | NOT_RUN |
| No empty-ring fallback | Missing blob/403/network error prevents candidate readiness; no local replacement repository or accepted fresh ring | NOT_RUN |
| Recovery/rollback | Transport interruption before/after import, stale ETag, competing writer; read-only reconcile; export latest union and decrypt post-cutover synthetic payloads | NOT_RUN |
| Authorization | Synthetic identity denied Production container, delete and role changes; intended read/write succeeds | NOT_RUN |

Local Azurite tests with the real pinned provider can prove wire-format/ETag behavior to emulator fidelity; they do not prove Azure managed identity, network policy, billing or service durability. A pure mock or filesystem wrapper is insufficient to claim Blob PASS. Azure rehearsal must bind safe receipts to actual image digest, revision/replica IDs, phase, challenge and manifest hash; never log key XML/protected payloads. Two process IDs alone do not prove two Azure replicas.

No synthetic test or build ran in this preparation task. Prior filesystem tests remain filesystem evidence only.

## 6. Production migration procedure — separately approved, not executed

1. Complete local tests, source/security review and isolated Azure synthetic rehearsal. Build immutable candidate **and Blob-aware rollback image** from reviewed source; retain digest/source manifests. Keep feature and worker switches OFF.
2. Fresh preflight: exact subscription/app, healthy revision, image parity, all replica identities, competing deployments, storage/RBAC/network, cert availability. Metadata-only attestation of effective discriminator/repository from the deployed process must match the plan. A local lock does not exclude other Azure operators.
3. Establish a controlled writer-quiescence window. DP consumers include enabled core functionality, not just GitHub flags. Determine actual consumers before asserting no writes. Avoid two active repositories with independent key generation.
4. Under separate key-access approval, restore the existing DPAPI archive in protected RAM, compare it with live key/revocation membership/fingerprints. If drift occurred, STOP for an updated approved capture; do not deploy a stale backup. Never output XML or place plaintext in shared Cloud Shell HOME/image/artifacts. Maintain a protected portable recovery escrow in addition to Windows-user-bound DPAPI.
5. Construct the Blob repository document using safe XML parsing (DTD prohibited, no resolver, bounded size); preserve original elements, key material/IDs, activation/expiration, encryptor metadata and all revocations. Keep original byte-for-byte archive separately; XML reserialization may change formatting without changing cryptographic content. Reject duplicate/conflicting IDs or unknown semantics.
6. Persist intent and protected source manifest before one conditional initial Blob upload (`If-None-Match: *`). Use TLS and approved importer identity. Existing target is a STOP/reconciliation condition, never overwrite it automatically. Timeout/unknown write outcome: read-only GET/ETag/manifest comparison, no blind retry.
7. Read back and compare semantic element manifest in RAM; verify expected IDs/cert descriptors/revocations. Candidate must not auto-generate keys during this check. Perform synthetic canary Unprotect against the restored repository with the attested discriminator. Testing real historic ciphertext requires separate authorization and does not replace the missing-key gate.
8. Only after explicit rollout approval, attach identity/configuration and deploy the reviewed immutable image. Preserve Neon/JWT/registry refs, callbacks, origins and all OFF flags. Do not combine this cutover with GitHub activation. Health alone is insufficient: verify provider identity, imported membership, canary and survival across a separately approved candidate replacement.
9. Reconcile source and destination membership again after the transition; any new source key/revocation requires a controlled reviewed union, never last-write-wins replacement. Record authoritative repository and stop old writers before ending the window.

## 7. Rollback

Preferred rollback keeps the **same Blob repository, identity, certificates, discriminator and purpose strings** and uses the prebuilt compatible rollback image. Do not roll the blob back to an older version: doing so can lose newly generated keys or resurrect revoked keys. Blob versioning/soft delete may help forensic recovery but require separate account-level setting/cost review; they are not an approved change here.

The original `:1.0` image is not a safe automatic rollback once Blob creates new keys. Returning to filesystem requires: quiesce all writers; read the latest authoritative Blob under approved access; validate the complete union of keys and revocations; export to a private supported filesystem repository; verify synthetic payloads created both before and after cutover; provide all old/new cert dependencies; then perform the separately approved transition. An ephemeral filesystem target is not the desired steady state. Never discard newly created keys merely to match the old backup.

Before the new image serves writes, a failed candidate can be abandoned only if the original revision/ring is still intact and no new protected data depends on the candidate. After writes, use the shared-repository rollback. Do not promise zero downtime: current revision mode and preservation of the old replica during replacement must be explicitly planned and approved. Losing that replica before preservation is proven remains a blocker.

## 8. Costs and resource scope

Reuse `stuninetdp395259d2`; no new storage account or Files quota change. Proposed objects: private production Blob container and one key-ring blob; isolated synthetic container and probe identity/app during testing; managed identity and RBAC after approval. No Key Vault, private endpoint, LAW or Cloud Shell resource is included.

Prior public southeastasia Hot LRS block-blob pricing observation: approximately USD 0.020/GB-month, 0.05/10,000 writes and 0.004/10,000 reads. Illustrative 1 GB + 10,000 writes + 10,000 reads ≈ USD 0.074/month, excluding extra operations, bandwidth, versions/backups, tax and compute. Actual DP ring size is normally much smaller, but request volume must be measured. This is a planning estimate, not an offer-specific quote or spending cap; refresh Retail Prices and Azure for Students eligibility before provisioning. Existing Files charges continue while its resources are retained.

The attempted fresh Retail Prices API read in this task returned “Too many requests”; no fresh price verification is claimed and no retry was issued. The estimate above remains historical planning evidence.

SSE has no separate encryption surcharge. MI/RBAC avoid storing an account key; temporary test app compute and any retained Blob versions/backups are additional billable usage. No actual new cost/resource was incurred by this task.

## 9. Approval boundaries and next step

1. **Next recommended step:** implement the isolated local Blob migration harness using the pinned provider and Azurite; prove all three purposes, certificate/revocation preservation and reverse export before wiring Production registration. This requires no Azure resource or Production key access.
2. Approve exact Azure synthetic scope separately: container, identity, container-scoped custom role, bounded test app/image, network assumptions and cleanup limited to owned synthetic artifacts. Previous Files approvals do not authorize these objects.
3. Approve production private container, stable identity/role and certificate delivery only after synthetic PASS and final source/config diff.
4. Separately approve protected archive/live-ring comparison, migration import, compatibility verification and portable recovery escrow. Historical missing keys remain unresolved; obtain/verify them before claiming full Assessor readiness.
5. Separately approve immutable Backend image rollout, writer coordination and rollback. GitHub credential binding/enablement is a later gate; Sync and business workers remain OFF.

Preserve agreed Azure callbacks. Later return-target mapping remains OAuth `expoWeb` → `https://uninet-pearl.vercel.app/github/callback`, App `web`/needed `e2e` alias → `https://uninet-pearl.vercel.app` (no callback suffix); merge CORS for the Vercel origin. These are pending configuration proposals, not changes applied here. Frontend route readiness and GitHub credentials are independent remaining gates.

### Readiness

```text
BLOB_ARCHITECTURE=PROPOSED_SUPPORTED_PROVIDER
SOURCE_CONTRACT_AUDIT=COMPLETE_FOR_REVIEWED_SOURCE
DEPLOYED_DISCRIMINATOR_ATTESTATION=NOT_VERIFIED
LOCAL_BLOB_SYNTHETIC_TESTS=NOT_RUN
AZURE_BLOB_COMPATIBILITY=NOT_TESTED
HISTORICAL_ASSESSOR_COMPATIBILITY=BLOCKED_MISSING_KEYS
PRODUCTION_RESTART_SAFETY=NOT_VERIFIED
PRODUCTION_CUTOVER=NOT_APPROVED_NOT_EXECUTED
GITHUB_ACTIVATION=BLOCKED
AZURE_WRITES_THIS_TASK=0
```

## 10. Official references reviewed

- [Provider 1.5.5 / supported frameworks](https://www.nuget.org/packages/Azure.Extensions.AspNetCore.DataProtection.Blobs/1.5.5).
- [Version-pinned XML repository implementation](https://github.com/Azure/azure-sdk-for-net/blob/Azure.Extensions.AspNetCore.DataProtection.Blobs_1.5.5/sdk/extensions/Azure.Extensions.AspNetCore.DataProtection.Blobs/src/AzureBlobXmlRepository.cs): repository document, ETags and conflict handling.
- [ASP.NET Core Data Protection configuration](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0).
- [Key storage providers](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-8.0).
- [Blob data access role scopes](https://learn.microsoft.com/en-us/azure/storage/blobs/assign-azure-role-data-access).
- [Storage service-side encryption](https://learn.microsoft.com/en-us/azure/storage/common/storage-service-encryption).
- [Azure Retail Prices API](https://learn.microsoft.com/en-us/rest/api/cost-management/retail-prices/azure-retail-prices).
