# UniNet — Fresh Docker Hub login resolved; image verified; Azure transport blocked

**PARTIAL: registry/image steps completed; Azure persistence rehearsal NOT RUN.** No production change, production key/backup access, database operation, CORS update, worker enablement or Backend deployment.

## Requested results

| Item | Result |
|---|---|
| Fresh local credential authentication | **PASS**, Docker Hub token endpoint HTTP 200 |
| Publisher | **trangtanduoc**, current Windows desktop credential helper |
| Pull/push scope on synthetic repository | **PASS / PASS** |
| Daemonless build/publish | **PASS**, no Docker engine start |
| Registry digest / anonymous pull | **VERIFIED / PASS** |
| Storage | **NOT CREATED at last authoritative account GET (404)** |
| Execution A / B | **NOT RUN / NOT RUN** |
| Azure SMB persistence | **NOT VERIFIED** |
| Production unchanged | **YES**, final baseline/reference checks PASS |

## 1. Authentication and image evidence

Read current Windows .docker/config.json metadata and fresh docker-credential-desktop output in RAM. No Docker config override or inline auth/identitytoken was present. Helper returned expected publisher and a PAT-shaped secret, not an identity-token username. No stored credential payload/token/password was printed or modified. New HttpClient/process requested repository pull,push scope and received HTTP 200 with both actions. Prior 401 state is resolved; no need to ask the user to log in again for the same diagnosed issue.

Used official .NET SDK PublishContainer instead of starting Docker Desktop/daemon. Reviewed standalone code/runtime matched the approved synthetic-only project; no EF/DB/app configuration references or production backup content was supplied.

- Repository: docker.io/trangtanduoc/uninet-dp-rehearsal
- Unique tag: rehearsal-20261126-151128-9973fc32a1-3ebf9e
- Verified digest: **sha256:7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e**
- Reusable pinned image: docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e
- Registry anonymous manifest/config/application-layer downloads succeeded; manifest, config and app-layer SHA256 matched their descriptors.
- Actual image config: Linux amd64, user **1654:1654**, expected synthetic executable entrypoint. No protected credential env names were present.
- Five application-layer entries inspected; synthetic executable found, no .env, appsettings, production API assembly, PEM/PFX, DPAPI backup or key XML entry.
- Production repository/tag 1.0, Azure registry credentials and local credential store were not changed.

Image verification receipts are outside Git in the protected operational metadata area. The next attempt must reuse the verified digest; no image republish is required unless reviewed source changes.

## 2. Storage fresh preflight and reconciliation

Approved subscription/RG unchanged. Microsoft.Storage already **Registered**, so registration was not repeated. Fresh SKU data: StorageV2/Standard_LRS SEA match, no returned restrictions; storage quota 0/250. Region policy continued to include southeastasia; six Hot LRS retail rates matched approved values. Resource inventory initially confirmed target account absent.

Provisioning repeatedly stopped at **read preflights** due Windows TLS connection resets. Added safe stage messages to identify the failed read without logging any secrets. No tier/region/quota/name fallback, TLS certificate bypass or root/0777 workaround.

One account create PUT was submitted after successful guards but returned an uncertain/rejected outcome through the .NET transport. No blind repeat of that write occurred. Reconciliation read the resource inventory as absent, then a separate Windows curl GET with default certificate validation and no session caching returned **HTTP 404** for the exact account URI. This is the authoritative absence checkpoint for that write attempt. Later provisioning attempts stopped before any new write at production/provider read preflight.

Final inventory read attempt was itself transport-blocked, so no newer account-presence claim is made. No account writes occurred after the explicit 404 checkpoint. Share creation, storage account-key retrieval, environment storage registration and job creation/start were never reached. No paid storage/job resource is verified created by this task.

Read transport investigations used full TLS handshakes (.NET AllowTlsResume=false) and a Windows curl variant. Two diagnostic .NET reads passed but subsequent resets persisted; these experiments did not establish a permanent fix or root cause. Certificate/hostname validation remained default throughout. curl successfully established the account 404 but later provider reads also failed. Do not interpret transport failures as Azure policy rejection or resource absence without an actual response.

## 3. Rehearsal state and guarded continuation

No job resource/execution IDs exist from this attempt. UID/GID, SMB modes/access, key persistence and synthetic Unprotect **have not been tested on Azure**. Previous local fixtures and a published image are not live rehearsal PASS.

Prepared job template now adds a fixed non-root shell guard that requires the actual mount filesystem to be **cifs** before launching the existing reviewed executable. It logs only a boolean mount check, reads no production data and does not loosen permissions. Verify phase retains the same volume/path and only starts after A Succeeded.

When management TLS is stable (or through an existing trusted Azure client/network), first reconcile exact account/share/environment/job state and current Production baseline. Then resume only the already approved resources, using the verified image digest. Do not blindly rerun writes, change names/tier/region/quota, create an alternative registry/resource, restart Production or disable certificate validation. An existing authenticated Portal can be an operator fallback for exact reviewed resource operations; do not create new Cloud Shell backing resources implicitly.

No renewed registry credential or broader deployment approval is requested. Original unchanged synthetic approval persists. The remaining blocker is **Azure management transport**, not Docker authentication.

## 4. Production preservation

Final successful Production read and baseline comparison:

- Latest/healthy **uninet-backend-api--0000003**, mode **Single**.
- **3 secrets / 16 env / 0 volumes**, workers-off guard PASS, health **200**.
- Neon/JWT secret references and registry metadata matched this resume baseline.
- No app/revision/traffic/mode/CORS write, migrations or business jobs.
- No DPAPI backup read, production key export/transfer, Assessor ciphertext decryption/query/update.

Production preservation is independently verified even though the final separate storage inventory read failed. No unapproved cleanup, account deletion or provider unregister was performed.

## 5. Scripts and checks

- [Registry verifier](../../scripts/azure/verify-dp-rehearsal-image.ps1): anonymous manifest/config/layer digest and content checks, no production credential fallback.
- [ARM transport helper](../../scripts/azure/azure-deployment-common.ps1): sanitized HTTP/code reporting, optional stdin-only Windows curl transport retains scope/write guards; never places credentials/body in argv or plaintext files. No automatic write retry.
- [Storage provisioner](../../scripts/azure/provision-keyring-storage.ps1): safe stage diagnostics and optional validated Windows client.
- [Job template generator](../../scripts/azure/prepare-dp-rehearsal.ps1): actual CIFS mount guard before executing synthetic test.
- Offline plan checks **4 PASS**, deployment guard regression checked at close; AST/diff checks recorded separately. These do not validate actual Azure SMB.

## NEXT: production transfer remains blocked

Before any production transfer: both Azure executions must PASS, end, and test access/namespace cleanup must be reviewed. A separate production approval must cover restoring the existing encrypted backup in memory, exact byte transfer/readback to an exclusive share, unchanged discriminator/purpose and private access. Four historical Assessor IDs remain unresolved. Actual image/provider compatibility, backup recovery dependencies and a mount-aware rollback plan remain prerequisites for Production mounting/CORS/revision changes.

No automatic progression to production transfer/deployment after this report.

References: [approved resource plan](./DURABLE_DP_STORAGE_PLAN_20261126.json), [Microsoft SDK daemonless publishing](https://learn.microsoft.com/en-us/dotnet/core/containers/sdk-publish), [TLS resumption property](https://learn.microsoft.com/en-us/dotnet/api/system.net.security.sslclientauthenticationoptions.allowtlsresume).
