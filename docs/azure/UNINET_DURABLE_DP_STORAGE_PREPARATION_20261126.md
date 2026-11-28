# UniNet — Durable Data Protection storage preparation

**PREPARATION READY FOR SCOPED RESOURCE/REHEARSAL APPROVAL. Azure SMB persistence and production restart-safety remain NOT VERIFIED.** No resource/provider registration, production key export/decryption/transfer, app revision/config change or database operation was performed. The [verified current backup](./UNINET_CURRENT_KEY_RING_BACKUP_RESULT_20261126.md) was not repeated or opened.

## 1. Fresh storage readiness

Subscription 395259d2-88e2-44e1-8d0e-4d0c4973fde7, rg-uninet-student, environment uninet-env, southeastasia. App remains latest/healthy uninet-backend-api--0000003, workers OFF, no persistent volume.

- Microsoft.Storage: **NotRegistered**. No Storage Account in target resource group. Prior subscription inventory found none; this task does not infer ownership of any account outside this group.
- Provider advertises Southeast Asia for storageAccounts. Resource policy sys.regionrestriction explicitly includes southeastasia. Four inherited/applicable assignments were read; sys.mfa-write/sys.mfa-delete also apply. Fresh write authorization/MFA and complete policy evaluation must still pass at execution.
- Environment has **no custom VNet subnet**. Do not claim a private endpoint path or NSG/445 test already passed. Existing publicNetworkAccess field is null, not proof of a custom network restriction.
- Actual existing container UID/GID **1654:1654** verified through read-only metadata. No key material exported.
- Account name availability, subscription SKU/quota and actual creation remain unverified until approved provider registration/preflight. Do not silently select another name/region/tier or increase quota.

## 2. Architecture and exact resources

[Approval plan JSON](./DURABLE_DP_STORAGE_PLAN_20261126.json) lists exact resources/operations:

| Resource | Proposal |
|---|---|
| Storage Account | stuninetdp395259d2, StorageV2 / Standard_LRS / southeastasia |
| Classic share | github-keyring, SMB / Hot / HDD pay-as-you-go, 1 GiB quota |
| ACA environment storage definition | uninet-env/uninet-dp-smb, ReadWrite |
| Synthetic test job | uninet-dp-rehearsal, manual only, 0.5 vCPU / 1 GiB, timeout 120s, retry limit 0, two sequential executions |
| Synthetic image | Separate docker.io/trangtanduoc/uninet-dp-rehearsal, approved immutable digest; no production image/tag rewrite |
| Future production mount | /mnt/uninet/github-keyring, UID/GID 1654:1654 |

ACA requires a **classic** Microsoft.Storage/storageAccounts/fileServices/shares share, not a Microsoft.FileShares resource. Existing [provisioning script](../../scripts/azure/provision-keyring-storage.ps1) remains preview by default and only covers account/share; it does not register an environment mount, create the test job or move keys. Those are separate approval operations. It does not change production app template.

### Network / permissions

The minimal plan uses an authenticated public Storage endpoint, secure transfer, minimum TLS1.2, anonymous blob access disabled, shared-key SMB authentication. Public endpoint does **not** mean an anonymously readable share; however its internet reachability and storage-key authentication must be explicitly accepted. No private endpoint/VNet cost or changes are hidden in the plan.

Storage key is resolved only in RAM for the approved platform storage-definition call, never printed, stored in public template or passed as CLI plaintext. Do not copy Neon/JWT/Docker registry secrets. New mount definitions are an environment-level change and must be approved; application mount still requires its own revision.

Force SMB3.1.1 with proposed options:

    uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1

These are **proposed, not yet mount-tested**. Non-root synthetic execution must verify read/write/create, modes and cross-execution visibility. Do not run main app as root or add broad 0777 permissions to force PASS. SMB needs reachable TCP445; custom VNet/firewall policies would require separate network review. A strict private-only topology would require VNet/private endpoint/DNS planning beyond this minimal existing environment, not an automatic fallback.

Microsoft currently documents managed-identity SMB mounting as preview; this plan does not silently adopt a new auth/provider model. Stable account-key mounting is the proposed reviewed baseline; minimize storage-definition access and job-start permissions.

## 3. Estimated cost — refreshed retail data 26/11/2026

SEA Files v2 / Hot LRS / Consumption USD: data **0.0276/GB-month**, metadata **0.0286/GB-month**, read/other **0.0052/10K**, write/list **0.065/10K**.

Illustration only: 1 billed GB data + 0.01 GB metadata + 10K read + 10K other + 1K write + 1K list ≈ **USD 0.051286/month**. With 1 billed GB metadata ≈ **USD 0.0796/month**. Quota is not a guaranteed bill/cap. HDD pay-as-you-go has no provisioned-capacity minimum; do not confuse it with the 32 GiB minimum of provisioned v2. No Premium/provisioned tier fallback is authorized.

SEA ACA Standard active rates: **0.000034/vCPU-second**, **0.000004/GiB-second**. Two 120-second executions at 0.5 vCPU/1 GiB illustrate **USD 0.00504** before grants. This is not a cost cap: image pulls/startup, logs, build/registry, network transfer, backups, taxes and any additional attempts/resources are excluded. Student credits/free grants may reduce actual charges but are not assumed. Later Multiple revision overlap adds temporary app compute, separately approved.

## 4. Synthetic rehearsal implementation and results

New [standalone console project](../../scripts/azure/DpPersistenceRehearsal/Program.cs) references ASP.NET Core Data Protection only, no Backend/EF/Npgsql. [Narrow-context Dockerfile](../../scripts/azure/DpPersistenceRehearsal/Dockerfile) uses USER 1654:1654; its ignore file permits only source/project/Dockerfile, never root .env, backup or production keys. No test image was built/pushed because Docker is unavailable and image publication is not approved.

It enforces a synthetic-only mount namespace /mnt/uninet/github-keyring/rehearsal/<id>. Phase seed creates synthetic keys and protected payload state; phase verify runs in another process/container, disables automatic key generation, loads the same persisted state and validates:

- Correct GitHub and Assessor purposes Unprotect the synthetic payload.
- Key-file membership remains unchanged.
- Wrong purpose and wrong application name fail.
- File read/write/create works; Linux mode also checks UID/GID and private modes.

Neither keys, protected payloads nor unprotected contents are logged. No production backup reader or credentials exist in this image. Re-running seed against existing state fails; no silent overwrite.

Local commands:

    dotnet build scripts/azure/DpPersistenceRehearsal/DpPersistenceRehearsal.csproj --artifacts-path "$env:LOCALAPPDATA/UniNetDpRehearsalBuild"
    ./scripts/azure/test-dp-persistence-local.ps1 -RehearsalDll "<isolated DLL path>"
    ./scripts/azure/test-dp-rehearsal-plan.ps1

Results: build **0 warnings/0 errors**; seed and verify in two separate Windows processes **2 PASS**; offline plan/guards **4 PASS**. Synthetic local files were ACL-protected and removed by a validated fixture-only cleanup. **This proves cross-process DP logic, not SMB, Linux modes or container replacement.** Azure rehearsal is NOT RUN, not PASS.

[prepare-dp-rehearsal.ps1](../../scripts/azure/prepare-dp-rehearsal.ps1) is a pure local plan/template generator, has no Azure client or Apply operation, rejects mutable tags/invalid digest syntax. Default preview reports ImageDigestSyntaxValid=false and RegistryDigestVerified=false. It validates shape, not registry existence or image provenance. Generate actual job/verify templates only after a real approved digest has been independently verified; never submit fixture digests or placeholders.

### Approved Azure rehearsal procedure — future only

1. Fresh preflight of app/backup receipt metadata and policy/MFA, approve/register provider and create the exact account/share; inspect durable resource status before retry after any uncertain write.
2. Approve environment storage registration using storage key held in RAM, without patching production app.
3. Build/review/publish the synthetic-only immutable image and verify its digest. Create the manual job with no ingress, app env, database/JWT credentials, schedules or business workers. If a private image is selected, approve job-local registry auth separately; do not reuse/alter production registry credentials implicitly.
4. Start seed execution A exactly once. Wait for persisted Succeeded and safe synthetic PASS output; capture execution ID. Fail/timeout stops the sequence, no unbounded retry.
5. Confirm A has ended. Start execution B with the complete verified execution template overriding phase to verify, same ID/path/mount. Microsoft job overrides replace the whole execution template, so preserve container resources and volume configuration. Do not start seed again and call it replacement verification.
6. Verify B is a distinct fresh container/execution, reads persisted key membership/state, checks UID/GID/modes, and Unprotects both synthetic payloads. Record durable Succeeded and production revision/worker/reference fingerprints unchanged.
7. Review output for permission/network errors. No automatic loosening permissions, share reset, retries, tier changes or production fallback. After PASS, obtain/execute agreed cleanup of the test job/synthetic namespace before any production transfer; never delete the share/current backup or production files as test cleanup.

Account-key storage definition grants share access, not just a subdirectory security boundary. Therefore rehearsal happens while no production key has been transferred, and test execution access must be removed before production seeding. No user with test job override permission should be able to read production secrets through a leftover job/mount.

## 5. Production key transfer procedure — design only

After Azure rehearsal PASS and **separate transfer approval**, use the already verified DPAPI backup, not another export:

1. Original Windows user verifies encrypted artifact checksum and private ACL; unprotect archive in RAM only. Preserve its encrypted original/receipt and recovery dependencies.
2. Validate exact regular-file names, bounds, no traversal/symlinks. No plaintext XML extraction into Git/image/logs/console/unprotected temporary folder.
3. With production not mounted and all test access removed, exclusively verify target root is empty/expected. Use an official Azure Files SDK over HTTPS with in-memory streams; auth via approved storage credential in RAM. Future transfer tool must enforce reviewed no-overwrite/race guards and fail on any unexpected existing file, not overwrite a live ring.
4. Upload original key/revocation bytes unchanged. Do not rekey, reserialize XML, change key IDs, wrap old keys with a new certificate or fabricate missing keys.
5. Download bytes into memory and compare hashes/bytes against the approved archive; emit boolean/count metadata only. No key material in public receipts.
6. Before production traffic, run separately approved compatibility checks with the restored current key and synthetic payloads under verified actual image/discriminator/purpose. This is not permission to decrypt the six production Assessor records.

The SDK transfer tool is not implemented/executed in this task; complete and review it against rehearsal results before asking for production transfer. The JSON/key backup is not opened to simulate transfer. DPAPI is tied to the original Windows user profile; a separately protected recovery escrow decision is still needed for machine-loss resilience.

## 6. Discriminator / historical compatibility

Current source sets global application name **UniNet.GitHubIntegration**. Purposes remain **UniNet.GitHubOAuth.Token.v1** and **UniNet.AssessorOnboarding.Credentials.v1**. Do not change them. Do not set AssessorOnboarding__KeyRingPath casually: it overrides shared path and application name to UniNet even when the feature is OFF.

Proposed persistence binding is GitHub__KeyRingPath=/mnt/uninet/github-keyring; it changes repository location without changing the existing source discriminator. Keep existing certificate/decryptor dependencies; any new certificate/provider design requires explicit compatibility review. Azure storage encryption/access control does not re-encrypt key XML with a certificate.

Four historical IDs are still unresolved. Retain six Assessor ciphertexts unchanged. Current key backup and synthetic persistence do not prove legacy decryptability, eligibility to discard records, or full global compatibility.

## 7. Concrete later rollout and rollback

No production revision created here. After storage/transfer/compatibility PASS:

1. Fresh target/revision/activity preflight; verify immutable actual baseline image digest/source parity, all secret refs, legacy schema compatibility and current backup dependencies. Existing tag 1.0 alone is insufficient.
2. Prepare a mount-aware full template cloned from baseline: add uninet-dp-ring volume referencing uninet-dp-smb, mount /mnt/uninet/github-keyring with verified options, set GitHub__KeyRingPath and exact Cors__Origins__0=http://localhost:8081. Preserve unrelated env, Neon/JWT/registry and OFF flags. No callbacks/enablement/migration changes.
3. Recommended safety option: **separately approve Single→Multiple** and bounded extra compute, keep old revision serving, start candidate at zero traffic. This is a new scope, not silently performed. Generic current env apply supports Single only and is not a mount-aware migration runner.
4. Validate mount/readiness/health and approved synthetic compatibility before traffic. Verify browser OPTIONS exact Allow-Origin/methods/headers and then authorized login/refresh/SignalR without logging tokens. Keep all protected-data-producing features OFF during rollback window.
5. After approved traffic switch, observe both state and share. Do not delete old revision, keys/share/certificates or backups early; do not claim zero downtime without evidence.
6. Rollback must preserve key state. **Do not blindly run old rollback restoring an unmounted ephemeral template.** Before production protected writes, an approved Multiple-mode traffic return can retain the old still-running ring. Otherwise use a separately verified rollback template with baseline business image plus the same persistent ring/path. If SMB is unavailable, a tested, explicitly approved restore fallback is required; never silently start with an empty ring. Do not delete new persisted keys during rollback.

Single-mode rollout is an alternative only with an approved maintenance/disruption window and mount-aware restoration rehearsal. No generic rollback script was represented as sufficient for this migration.

## 8. Approval boundaries and remaining blockers

**Next recommended approval:** exact provider/account/share + environment storage definition + synthetic immutable image/manual job/two executions and cleanup, per JSON. Includes explicit public endpoint/shared-key exposure and estimated cost acceptance. Does **not** authorize production key transfer, production app/mode/traffic changes, CORS deployment, database changes or feature enablement.

Still pending: provider/name/SKU/quota/MFA final preflight, real synthetic image digest, Azure SMB network/mode/persistence/replacement test, recovery escrow, separately implemented/reviewed production transfer, actual image/provider compatibility and mount-aware rollback. No new production keys or ciphertexts were generated.

Final preservation read: latest/healthy 0000003, **3 existing secrets / 16 env / 0 volumes**, health **200**, workers OFF. PowerShell AST and git diff --check PASS. Existing uncommitted changes retained. No backup read/re-export, provider registration, account/share/job creation, production key transfer, app mode/revision change, migration or commit/push.

## Sources

- [ACA classic shares and mount options](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts)
- [Azure Files scaling/minimum capacity](https://learn.microsoft.com/en-us/azure/storage/files/storage-files-scale-targets)
- [Manual jobs and execution override semantics](https://learn.microsoft.com/en-us/azure/container-apps/jobs)
- [Storage regional retail query](https://prices.azure.com/api/retail/prices?$filter=serviceName%20eq%20%27Storage%27%20and%20armRegionName%20eq%20%27southeastasia%27%20and%20productName%20eq%20%27Files%20v2%27%20and%20skuName%20eq%20%27Hot%20LRS%27%20and%20type%20eq%20%27Consumption%27)
- [ACA regional retail query](https://prices.azure.com/api/retail/prices?$filter=serviceName%20eq%20%27Azure%20Container%20Apps%27%20and%20armRegionName%20eq%20%27southeastasia%27%20and%20type%20eq%20%27Consumption%27)
