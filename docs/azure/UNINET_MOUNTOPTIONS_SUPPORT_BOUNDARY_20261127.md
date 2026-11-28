# Azure Container Apps Jobs mountOptions: support boundary and A/B/C

Date: 2026-11-27. Status: **RESEARCH COMPLETE; EXACT SERVICE SUPPORT MATRIX REQUIRES MICROSOFT CLARIFICATION; LIVE REHEARSAL BLOCKED**.

This is a planning record, not an architecture approval. No authenticated Azure/ARM calls, Azure writes, Job retries, journal changes, image changes, Production key-backup reads, database operations or deployment were performed. Only local source and public Microsoft documentation/specifications/SDK source and public retail prices were read. No tests run: executable code/templates unchanged.

Final support preparation: [eligibility, safe attachments and response decision matrix](./UNINET_MOUNTOPTIONS_SUPPORT_CASE_PREPARATION_20261127.md). Use the [authenticated case](./UNINET_MOUNTOPTIONS_SUPPORT_INQUIRY_20261127.md) only privately and the separate [public-safe inquiry](./UNINET_MOUNTOPTIONS_PUBLIC_INQUIRY_20261127.md) for public channels. None has been sent.

## 1. Evidence and exact conclusion

Operator evidence from the [reconciliation record](./UNINET_SIGNED_JOB_PUT_AND_INSPECT_RECONCILIATION_20261127.md):

- Environment uninet-env Succeeded; workloadProfiles null, consistent with legacy Consumption-only shape.
- Microsoft.App/jobs PUT api-version2024-03-01 rejected with HTTP400, ContainerAppVolumeMountOptionsNotSupported; field mountOptions.
- Correlation79adc1c2-a778-478e-a73b-011731599f9d; failed event2026-11-27T00:39:27.1638785Z.
- Exact job currently absent; A/B not run. No execution-list success can be inferred from executionCount null.
- Production unchanged in available operator checks. Local operation journal no longer found by the supplied home-directory search. Do not recreate it or bypass with another folder.

**Confirmed boundary:** the supplied mountOptions configuration is rejected at control-plane Job creation on this existing environment/API path. This does not identify which individual option, or prove a universal restriction on Jobs, SMB, Consumption-only or this API version.

### Official contract review

Read the actual Microsoft REST specification, not only the generated Bicep reference:

- [Jobs.json 2024-03-01](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/Jobs.json): Job.properties.template references CommonDefinitions.JobTemplate; configuration supports secrets; workloadProfileName is present for Job placement.
- [CommonDefinitions.json 2024-03-01](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/CommonDefinitions.json): JobTemplate.volumes references Volume. Volume.mountOptions is a string of comma-separated options for AzureFile. No environment-type/region/per-option eligibility matrix is encoded there. CPU is number/double; .5CPU is not an integer-schema error.
- [Generated Jobs reference](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/2024-03-01/jobs) also exposes mountOptions. Its field presence establishes syntactic support, not runtime acceptance of this deployment.
- [Storage-mount documentation](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts) describes Azure Files SMB mounting and mountOptions for container apps. It does not establish the precise Jobs2024-03-01 + legacy SEA eligibility matrix. The linked [Azure Files mount guidance](https://learn.microsoft.com/en-us/troubleshoot/azure/azure-kubernetes/storage/mountoptions-settings-azure-files) is Kubernetes storage guidance, not proof that ACA exposes every CIFS option.

### Product-team evidence: important qualification

- [Microsoft member response, 12 July2023](https://github.com/microsoft/azure-container-apps/issues/520#issuecomment-1632774238): a tested **Container App**, not Job, example uses AzureFile and uid/gid mountOptions. Its environment sample uses the older Consumption SKU shape without workloadProfiles. This historical example prevents treating workloadProfiles null as sufficient proof that all custom mount options are universally forbidden. It does not establish current support for this exact Job/options/region.
- [Microsoft member response, 18 September2024](https://github.com/microsoft/azure-container-apps/issues/765#issuecomment-2359053827): points to Container Apps API2024-03-01 or later and UI support. The linked resource is containerApps, not proof for Jobs.
- [Microsoft collaborator response, 10 December2024 UTC](https://github.com/microsoft/azure-container-apps/issues/765#issuecomment-2532786141): described feature as GA and NFS mount options unsupported at that time. This is historical; it must not be generalized into a current NFS support matrix. UniNet uses SMB, so switching to NFS is not a justified fix.

### Findings by proposed cause

| Candidate | Fact | Remaining uncertainty |
|---|---|---|
| Consumption-only | Current shape matches legacy; current Job rejects options | No authoritative statement found that this alone causes the error; historical App counterexample exists |
| Jobs vs Apps | Jobs schema includes the field; App feature has explicit product-team examples | Whether implementation restricts Jobs despite shared schema, and in which environments |
| SMB | AzureFile is the submitted type; official App guidance covers SMB | Exact supported Jobs SMB options/backend requirements |
| Individual options | Reviewed string is valid comma-separated syntax | Which options are allowlisted/reserved/unsupported, or whether the entire field is rejected |
| API/provider/region | Field exists already in2024-03-01; platform returns a service validation code | Required feature registration, rollout, minimum backend/API version or SEA availability |

No unsupported option is silently removed. No conclusion that v2 automatically fixes the issue. No new live probe or permission grant is proposed as a substitute for the support answer.

## 2. Comparison

| Dimension | A: existing environment/filesystem | B: isolated workload profiles v2 | C: Blob key repository |
|---|---|---|---|
| Feasibility now | Current submitted config blocked; supported correction unconfirmed | Conditional candidate only; no proof it solves rejection | Official .NET provider exists; UniNet integration/import unimplemented |
| Retains CIFS/UID/modes contract | Yes, if platform accepts required options | Yes, if verified at runtime | No; replaces filesystem permissions with private blob authorization and key encryption |
| Application change | Possibly none if supported exact configuration found | Synthetic controller/template scope/placement review; Production untouched | Backend provider/config/package changes plus transfer tooling and a new rehearsal |
| New resources | None for research; any feature enablement separately reviewed | New environment + its storage child; reuse existing account/share; synthetic Job after approval | Private blob container/blob; existing StorageV2 account is a candidate; optional identity/RBAC approval |
| Current Production representativeness | Closest to current environment, but a Job test is not the Production process | Does not establish legacy Production mount compatibility | Can avoid mount dependency but requires actual image/config/key compatibility checks |
| Cost | No incremental research cost; future executions + existing Files usage | Consumption compute/Files operations; no Dedicated/LAW/private-network resources in candidate scope | Blob capacity/transactions plus rehearsal compute; no new account inherently required |
| Approval | Evidence-based corrected PUT and explicit lost-journal recovery/A-B scope | Resource/cost expansion, synthetic credential access, revised controller scope and recovery | Architecture/source change, blob resources/auth, separate synthetic execution; later transfer/rollout |

## 3. Option A — preserve the existing architecture first

Required invariants remain: actual CIFS; process UID/GID1654:1654; private directory/file modes0700/0600; read/write/create/flush/readback; no symlink/path escape; exact key IDs and revocations; unchanged effective discriminator and protection purposes; A/B signed receipts plus ARM Succeeded.

Currently there is **no proven supported correction** within the existing environment. A viable path requires Microsoft to identify a supported Jobs API/environment/storage configuration preserving those invariants. If only certain tuning options are disallowed, any proposed subset still needs security review and separate approval; exact reviewed options must not change silently. Removing all mountOptions, using root/chmod0777, setting the image USER alone, or merely receiving Succeeded is not a replacement for the runtime evidence contract.

Do not create a diagnostic Job to test authorization or options. Use the existing failed event and sanitized [support inquiry](./UNINET_MOUNTOPTIONS_SUPPORT_INQUIRY_20261127.md). A provider correction/API upgrade is only a candidate after authoritative confirmation; not a reason to replay the old PUT.

## 4. Option B — conditional plan, NOT a deployment-ready recommendation

Evidence supports that Workload profiles v2 has a Consumption profile, and that Jobs can target workloadProfileName. Evidence does **not** show that v2 accepts this particular mountOptions set. Therefore this plan is conditional on a support answer or equivalent authoritative support matrix, not an approval request to provision now.

Prospective exact scope, names subject to review/name-availability gates only after approval:

| Resource | Proposed configuration |
|---|---|
| Microsoft.App/managedEnvironments/uninet-dp-rehearsal-v2-env | Existing rg-uninet-student; southeastasia; only workloadProfiles [{name:Consumption, workloadProfileType:Consumption}]; no Dedicated/GPU/Express profile |
| Its storages/uninet-dp-smb child | Existing stuninetdp395259d2/github-keyring; ReadWrite; existing approved account-key mechanism resolved in RAM/platform only |
| Microsoft.App/jobs/uninet-dp-rehearsal | Keep existing approved Job resource identity; absent at present; environmentId must change to proposed env only under revised approval; workloadProfileName Consumption; immutable signed image unchanged; .5CPU/1Gi, Manual, retry0, timeout120, parallelism/completion1 |

No new Storage Account/share, Log Analytics, diagnostic route, private endpoint, VNet/NAT, dedicated capacity or Production volume. Do not create a differently named Job/controller directory to bypass the original journal issue. Synthetic namespace selection requires explicit recovery/new-attempt authorization after disposition of the lost journal; no automatic reset.

Region: Microsoft [profile catalogue](https://learn.microsoft.com/en-us/azure/container-apps/workload-profiles-overview) lists standard Consumption in supported regions. Existing SEA resources alone do not establish new v2 quota/policy eligibility. Fresh quota/policy/resource guards are required immediately before any future approved writes, not repeated now.

Isolation: existing Production environment, revision/traffic/secret references remain untouched. The new environment only obtains access to the approved synthetic share scope via its storage definition. An account key has broader underlying authority than the synthetic namespace: registration/test access must be treated as privileged and later removed. Signed receipts do not turn the account key into server-enforced namespace-scoped access.

### Cost observation, not a billing guarantee

Public Retail Prices API read on2026-11-27 for service Azure Container Apps, southeastasia, Consumption price type returned Standard vCPU Active Usage USD0.000034/vCPU-second and Memory Active Usage USD0.000004/GiB-second. [Query](https://prices.azure.com/api/retail/prices?%24filter=serviceName%20eq%20%27Azure%20Container%20Apps%27%20and%20armRegionName%20eq%20%27southeastasia%27%20and%20priceType%20eq%20%27Consumption%27).

For two .5CPU/1Gi executions each using120 billed seconds:120vCPU-seconds +240GiB-seconds = **USD0.00504** before grants/tax/storage/transactions/egress. This is a scenario estimate, not a hard spending cap; startup/platform timing or approved recovery executions can add usage. Subscription-specific student credits, remaining grants and pricing are not verified by the public API.

[Official pricing](https://azure.microsoft.com/en-us/pricing/details/container-apps/) bills Jobs at active rates only while executing, with no request charge. The monthly Consumption grants are shared across the subscription, not per new environment. [Billing guidance](https://learn.microsoft.com/en-us/azure/container-apps/billing) distinguishes Dedicated management fees and chargeable ancillary features: none are included in this candidate scope. Existing Hot SMB share continues its capacity/transaction billing; do not claim the quota is a fixed monthly bill or that the share is free.

Representation limit: a v2 A/B PASS proves that new environment's synthetic path; it **does not** authorize mounting Production or prove that old uninet-env accepts options. Production migration to another environment would be a separate substantial rollout with endpoint, secrets, keys, authentication and rollback planning.

Cleanup/rollback: no Production rollback required because it is not changed. If provisioning/start outcome is uncertain, reconcile instead of deleting/recreating. After approved tests, retain signed receipts/journal/manifest, revoke synthetic job signing secrets/access and delete only the approved synthetic Job/new env storage registration/environment in dependency order under cleanup approval. Never delete existing account/share, original backup, Production env or unidentified namespaces. Removing the whole test environment must not occur while any unexpected resources/deployments are present.

## 5. Option C — alternative architecture only

Official provider: [Azure.Extensions.AspNetCore.DataProtection.Blobs](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-8.0), compatible .NET8 package version to be pinned/reviewed if selected. Configure PersistKeysToAzureBlobStorage via an approved BlobClient/credential; do not implement a custom cryptographic key format. Current [Program.cs](../../UniNet.API/Program.cs) only selects filesystem persistence when configured; it must gain explicit mutually exclusive repository selection and fail closed on unavailable storage, not fall back to empty/ephemeral keys.

### Existing XML and key IDs

The provider's [AzureBlobXmlRepository source](https://github.com/Azure/azure-sdk-for-net/blob/main/sdk/extensions/Azure.Extensions.AspNetCore.DataProtection.Blobs/src/AzureBlobXmlRepository.cs) reads children under a repository document and stores XML elements. Existing per-file key/revocation XML is **semantically reusable**, but uploading an arbitrary single key file as the repository blob or concatenating XML text is not a valid migration procedure. A separately reviewed importer must enumerate all validated original elements, retain IDs/creation/activation/expiration/revocation records and encrypted descriptors, and preserve certificate dependencies. Reject collisions/unexpected content, write with no-overwrite/ETag guards, and verify import/readback/unprotect using synthetic fixtures first. No current backup is accessed here.

### Discriminator and purposes: configuration-dependent risk

- [Program.cs](../../UniNet.API/Program.cs) first calls SetApplicationName(UniNet.GitHubIntegration), optionally filesystem/certificate protection.
- The later Assessor registration calls SetApplicationName(UniNet) and filesystem persistence if AssessorOnboarding:KeyRingPath is nonempty. These are registrations in the same DI container, not demonstrated separate independent providers. A later options registration can affect the effective shared discriminator/repository. Do not blindly unify/rename these during provider migration; preserve the exact effective configuration and test both configured/unconfigured branches.
- [GitHubTokenProtector](../../UniNet.API/Services/GitHubTokenProtector.cs) purpose UniNet.GitHubOAuth.Token.v1.
- [AssessorContractSecrets](../../UniNet.Application/Services/AssessorContractContracts.cs) purpose UniNet.AssessorOnboarding.Credentials.v1.
- [AssessorOnboardingService](../../UniNet.Application/Services/AssessorOnboardingService.cs) and [AssessorContractTasks](../../UniNet.Application/Services/AssessorContractTasks.cs) also use UniNet.AssessorOnboarding.Profile.v1; do not ignore profile ciphertext during compatibility review.

Azure's current effective keys/configuration are not probed in this task. Current key backup cannot recover four previously unmatched historical Assessor key IDs. Preserve all six historical ciphertexts and keep that compatibility gap explicit under A/B/C alike.

### Protection, auth, concurrency

Azure Storage encryption at rest is distinct from Data Protection XML encryption. [Microsoft guidance](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-8.0) warns that explicit persistence can disable default key encryption; retain the approved certificate wrapping and old decryption certificates as needed. A PFX is not a key ring, and DPAPI encryption of the local backup envelope does not by itself determine whether XML inside it is portable. Never drop descriptor encryption to achieve compatibility.

Prefer explicit ManagedIdentityCredential with a reviewed identity and container-scoped Storage Blob Data Contributor role. These identity/RBAC writes require approval; do not create them now. Existing shared-key auth can work but has wider authority and must be separately accepted; no unreviewed SAS/connection-string logging/credential fallback. Container public access disabled; key blob not returned by APIs. Option C replaces filesystem-mode controls with private storage authorization, application-layer protection and transport policy; it is a different security contract, not a CIFS rehearsal PASS.

The reviewed SDK repository uses ETag IfMatch/IfNoneMatch and bounded conflict retries when storing elements. That supports optimistic concurrent repository updates, not application-level key-transfer atomicity or proof of zero data loss. Test concurrent key creation/revocations, new blob initialization conflicts, unavailable storage, stale caches, retries and replica replacement. A directory-backed ring and blob-backed ring must not remain independent active writers during migration.

### Migration / rollback / cost

Plan only: synthetic import and compatibility -> approve private container/auth -> protect existing current key with established transfer procedure -> freeze competing protected writes during one-time verified import -> validate complete key/revocation membership -> approved candidate with explicit same discriminator/purposes/certificate references -> guarded cutover and checks. Never assume creating an empty repository preserves current ciphertexts.

Rollback must preserve any keys created since cutover: either a known-good business image that still uses the same Blob repository, or a separately approved fenced reverse import of all keys/revocations into a compatible persistent filesystem. Returning to the old ephemeral ring/template is not a safe rollback. Blob versioning/soft delete can help operational recovery but can also reintroduce a stale revocation state if restored blindly; enabling them has cost/approval implications. No automatic fallback, new identity, PFX rollout or business-image build authorized here.

Existing StorageV2 account is a candidate; no new account inherently required. New private container/blob storage and transactions, synthetic compute, optional versioning/retention, image rollout and engineering/testing costs remain. No honest fixed monthly quote without chosen access tier, usage, retention and subscription pricing. No mount/env migration is inherently necessary, but Production revision replacement still needs restart safety, key import/compatibility proof and separate approval.

## 6. One recommended next action

**Ask Microsoft to resolve the exact Jobs2024-03-01/SMB/legacy SEA mountOptions support boundary using the prepared sanitized inquiry.** It includes the failed correlation and precise option string; request a supported configuration retaining UID/GID/private modes and whether v2 changes the result. No repeated generic preflight, new diagnostic Job or resource creation is required for this inquiry.

The inquiry is prepared, **not sent**. Submit through an authenticated support channel; do not attach full templates with secrets, request bodies, key material, raw Activity Logs or journal. Any operator-only subscription metadata should be supplied privately through the support case, not public issue text. If support confirms a supported fix in A, review it first. If support establishes that B is necessary, finalize the conditional cost/resource plan before approval. Keep C as a separately approved fallback only if filesystem requirements cannot be met.

Technical support entitlement/SLA for Azure for Students has not been verified. Do not purchase/upgrade a support plan automatically. If the existing subscription cannot open a technical case, the sanitized draft can be adapted for the official product feedback repository or Microsoft Q&A only with explicit authorization to post; no account identifiers or private configuration should be added to a public post.

No new resource or execution approval is requested now. All existing safety boundaries and lost-journal recovery remain in force.
