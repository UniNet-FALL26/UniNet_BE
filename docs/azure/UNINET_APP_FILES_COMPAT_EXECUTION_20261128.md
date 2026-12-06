# Regular Container App Files compatibility — execution STOP

> **Latest outcome: REGISTRY_VERIFICATION_PASS; regular Container App PUT rejected HTTP 400 / ContainerAppVolumeMountOptionsNotSupported. Test app absent; A/B NOT RUN. Production unchanged by same-API baseline comparison; Healthy/health 200.** Earlier registry-blocked sections below are historical. No retry or cleanup mutation followed rejection.

## Final approved attempt: exact mount configuration rejected

Operation ID: `c13ca9e28ce24abcba5eedbc257e8803`.

Exact image verified and used:

`docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:0be54b8a28d15bf47beb5b8daaf80803babbb5aa73a086a5bd46f836028fd2b2`

Registry checks executed in authenticated Cloud Shell but using **anonymous Docker Hub pull scope**, no Docker credentials. Manifest body SHA-256 matched registry digest header; config digest and all seven compressed layer digests matched; digest-addressed manifest GET succeeded. Linux/amd64, UID/GID1654:1654, entrypoint `dotnet /app/DpAppFilesCompat.dll` verified. App DLL matched publisher assembly hash. Layer filename scan excluded env/private key/DP key/backup/production app patterns; PEM/key content scan rejected private-key headers. Public CA certificate files supplied by the base image are not private signing keys. This inspection is bounded artifact verification, not a universal forensic proof that no arbitrary secret could be hidden in any binary.

Fresh Azure preflight succeeded before the single test-app PUT:

- Correct Enabled subscription and exact RG/resource URLs.
- Explicit test-app ResourceNotFound before creation; fixed operation journal absent.
- uninet-dp-smb points at stuninetdp395259d2/github-keyring, ReadWrite; environment Succeeded.
- Production latest/ready revision0000003, active Healthy, health200; required GitHub/master flags OFF.
- Complete RG deployment list, no nonterminal operations; Production template/configuration re-read equal immediately before PUT.
- Only synthetic signing key created in RAM and injected in test app secret body over TLS. Public verification key/challenge/run/image/baseline digest recorded durably in Cloud Shell intent before PUT; no private signing key or production credential in argv/history/report.

Controller result:

```json
{"status":"STOP_RECONCILE_NO_RETRY","stage":"PUT_ONCE","type":"RuntimeError","writeMayHaveBeenSubmitted":true,"safeError":"HTTP_400_ContainerAppVolumeMountOptionsNotSupported"}
```

The submitted type was **Microsoft.App/containerApps**, API2024-03-01, not Jobs. Target `uninet-dp-files-compat`; no ingress; .5CPU/1Gi; exact reviewed mount options unchanged:

`uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1`

No second PUT, fallback profile/SKU/options, image rebuild/publish or other resource was attempted.

### Read-only reconciliation and Production preservation

ARM GET for the exact test-app returned explicit **ResourceNotFound**, confirming durable app absence. No replica/container or synthetic namespace could be created by this rejected app. Seed A and Verify B are **NOT_RUN**; actual CIFS, mode enforcement and cryptographic persistence are **NOT_TESTED**.

Production latest-ready remains **uninet-backend-api--0000003**, revision **Healthy**, public health **200**. The initial reconciliation compared SDK-normalized `az containerapp show` data to raw ARM baseline and returned a nonmatching hash. This was not accepted as proof of actual drift. Repeating only the read with the **same ARM API2024-03-01 representation** returned `sameApiProductionDigestMatches=true` for full template/configuration/revision. The representational mismatch and its resolution are preserved here; no mutation was used to repair it.

Cloud Shell public intent/STOP records remain in `.uninet-app-files-compat-20261128`; original old Job/Cloudinary journals untouched. No production keys/backup/ciphertexts read or moved. No secret values listed from Production; baseline used metadata only.

### Test/result table

| Item | Result |
|---|---|
| Original exact image registry verification | PASS |
| Anonymous digest-pinned pull / DLL match | PASS / PASS |
| Regular App create submission | One PUT, **REJECTED HTTP400** |
| Test app durable state | ABSENT, explicit ResourceNotFound |
| Reviewed mount configuration acceptance on current environment/API | **FAIL — rejected by control plane** |
| Runtime SMB / UID / modes | NOT_TESTED |
| Seed A / Verify B | NOT_RUN / NOT_RUN |
| Three-purpose Azure DP persistence | NOT_TESTED |
| Cleanup | No delete executed; evidence retained. No created app/share artifacts to clean |
| Production template/config/revision baseline | PASS same-API comparison |
| Production health | Healthy + HTTP200 |
| GitHub OAuth/App/Sync enablement | NONE |

### Cost and next boundary

No running test app/replica was created, so there is no observed test workload runtime to bill. Azure invoice was not queried; do not assert an exact monetary zero across registry/network/storage metadata operations. Existing Files capacity costs continue independently. The earlier .5CPU/1Gi bounded compute estimate was not incurred as an observed A/B execution.

**Confirmed:** exact mountOptions configuration is rejected for both the prior Job and this regular Container App in the current environment/API. **Not established:** which individual option/provider/environment restriction causes it, whether another environment/API would support it, or that all Azure Files usage is impossible. Do not remove options, chmod0777, use root or migrate environments to manufacture PASS.

Production Files cutover remains blocked. Preserve exact keys/ApplicationName/purposes and the existing protected backup. The next decision is either Microsoft-supported correction of this support boundary (with separately approved synthetic retest) or the separately reviewed Blob repository plan in [compatibility report](UNINET_AZURE_FILES_DP_COMPATIBILITY_20261128.md), including old XML IDs/revocations/certificate preservation, source/provider change, synthetic migration/rollback and explicit resource/RBAC approval. No Blob resources or production changes are performed. A support follow-up containing this new sanitized regular-App failure can be prepared; posting requires explicit messaging authorization.

## Continuation: registry VERIFIED; approved Azure create intent

Cloud Shell anonymous read-only registry verification completed PASS for the original tag. Exact image: `docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:0be54b8a28d15bf47beb5b8daaf80803babbb5aa73a086a5bd46f836028fd2b2`.

Manifest/config/all seven layer hashes verified; linux/amd64, User 1654:1654, entrypoint `dotnet /app/DpAppFilesCompat.dll`; actual DLL matched publisher SHA-256 `8246a82ec68c9d72a7a73af80a65e81e9d7235e6da025b96b2dac0f4b588d424`. Anonymous digest-pinned GET succeeded. Layer inspection detected none of the prohibited application/private-key artifacts; public base-image CA certificates are distinguished from private PEM keys. Original publisher did not contain a registry digest, so the registry-derived digest is new verified evidence, not a value inferred from that receipt.

Prepared one-attempt regular-App creation using exact options and image, no ingress/.5CPU/1Gi/min=max1. Synthetic signing key generated in Cloud Shell memory; only public key/challenge/operation metadata persisted before PUT, no production secrets. Target only uninet-dp-files-compat. Preflight rejects existing resource or journal, verifies environment storage and Healthy pinned Production baseline, checks deployments and health, then rechecks Production. No retries on PUT/parse/transport uncertainty. Bounded observation/cleanup must follow a successful create; failure preserves evidence and stops per user instruction. No test-app create result is asserted by this intent.

## Scope and result

Approved target: only `uninet-dp-files-compat` in existing `rg-uninet-student/uninet-env`, .5 CPU/1Gi, no ingress, existing uninet-dp-smb, exact mount options and synthetic-only namespace. No Production cutover authorized.

**STOP before Azure resource creation: registry verification unavailable.** The new synthetic image publish returned success, but independent anonymous manifest/config/application-layer digest verification failed due HTTPS transport. No app PUT was submitted. No mount acceptance/runtime conclusion can be drawn.

## Completed source and local checks

- New [DpAppFilesCompat](../../scripts/azure/DpAppFilesCompat/Program.cs): derived synthetic tool uses actual `CONTAINER_APP_NAME`, `CONTAINER_APP_REVISION` and `HOSTNAME`, no Job execution variables. Schema 2 receipts bind revision, replica, process instance, phase/run/challenge/image and manifest.
- Separate phase ECDSA signing keys; verify phase requires prior signed receipt/manifest and different revision/replica. Three purposes checked: GitHub token, Assessor credential and Assessor profile. Wrong purpose/app must produce the expected cryptographic rejection.
- Mount CIFS, UID/GID1654 and exact private modes required before synthetic namespace write; no production key read. No relaxed mount options/root fallback.
- Build PASS, 0 warnings/errors. [Two local unittest methods](../../scripts/azure/test_app_files_compat.py) PASS, including two-process seed/verify, cross-language signature verification, wrong phase key rejection, duplicate phase rejection, three-purpose compatibility, unchanged manifest and different process/revision IDs. Windows fixtures are not Azure CIFS tests.
- Existing Job source/image/journal left unchanged. No Backend/Frontend source edits.

## Image operation

Repository: `trangtanduoc/uninet-dp-rehearsal`.

New tag: `app-files-v1-20261128-002012-1671c9e1ac-29ba66`.

Local publisher auth and push scope were checked using existing credential store in memory, new tag absence checked before publish. .NET SDK daemonless publish returned `PUBLISHED_REQUIRES_REGISTRY_VERIFICATION`. Publish intent and receipt retained outside Git under the user's protected application-data location. No registry credential value or token was printed; no production image/tag was overwritten.

Independent registry verification:

1. PowerShell HttpClient verifier failed with TLS connection error.
2. A read-only Python HTTPS verifier also failed with URLError; no credential changes, insecure TLS flags or write retry.

**Immutable digest: NOT VERIFIED. Anonymous pull: NOT VERIFIED for this new image.** Do not invent or infer a digest from the source/tag. Publisher receipt alone is not the required registry readback. No duplicate publish was attempted.

## Azure/runtime status

| Item | Result |
|---|---|
| New Azure resources created by this attempt | NONE |
| Test app PUT | NOT SUBMITTED |
| Seed A / Verify B | NOT RUN / NOT RUN |
| Actual CIFS mount / UID/GID/private modes | NOT_TESTED |
| Azure cryptographic persistence | NOT_TESTED |
| Synthetic share artifacts from this operation | NONE |
| Cleanup | NOT_APPLICABLE — no test app/artifacts created remotely; image/receipts retained as evidence |
| Production changes / real-key access | NONE / NONE |
| GitHub/App/Sync/workers enabled | NO |

No new billed Azure workload was created. Actual registry/network billing was not queried. Approved compute estimate applies only if a future bounded app rehearsal is actually provisioned; do not report it as incurred spend now.

## Resume and compatibility limits

Resume at **read-only verification of the exact existing tag**, not image build/publish. A trusted client must compare registry manifest digest, Linux amd64 UID config, application-layer assembly hash against publisher receipt and content exclusions. Only a verified immutable digest may enter the reviewed ARM template.

Before any Azure PUT: reconcile test-app absence, environment storage identity, fresh Production baseline, complete no-competing-operation checks, durable one-attempt intent and secure synthetic signing-key transport; review bounded stop behavior. The executable's 20-minute observation wait is not an Azure billing cap: platform restarts/retained replicas can continue costing until the approved test resource is stopped/removed. On runtime failure retain evidence and report; do not automatically alter resource strategy. Cleanup after PASS must enumerate and delete only this operation's own namespace/files and test app after evidence capture, never account/share/environment/old artifacts.

Production preservation plan remains [Files DP compatibility and rollback](UNINET_AZURE_FILES_DP_COMPATIBILITY_20261128.md): verified synthetic App A/B first, separately approved secure key inventory/restore/compatibility proof, then reviewed Production mount/cutover and rollback. Neither current local fixtures nor this published-but-unverified image establish Production restart safety. OAuth/App/Sync remain unchanged and blocked; no Blob fallback decision is justified by a registry network failure.
