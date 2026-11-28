# UniNet — ARM TLS diagnosis and approved rehearsal continuation

**BLOCKED — management transport remains intermittent. Azure rehearsal NOT RUN.**

26 November 2026, checks approximately 22:41–22:50 Asia/Saigon. This continuation made **no Azure writes**, did not rebuild/publish the verified image, and did not read the production key backup. Existing approval for the exact synthetic resources remains applicable; production transfer/deployment is excluded.

## NETWORK — evidence and limits

| Check | Actual result |
|---|---|
| ARM DNS | IPv4 `4.150.240.10`; IPv6 `2603:1030:a0b::10` |
| TCP management.azure.com:443 | Connected |
| WinHTTP proxy | Direct |
| WinINet explicit proxy / PAC | Not enabled / not configured |
| Proxy / SSL certificate override environment variables | None returned |
| Visible active interfaces | Wi-Fi and WSL Hyper-V virtual interfaces; this does not establish an active VPN |
| Registered antivirus | Windows Defender; this does not rule out network-side inspection |
| Azure subscription | `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, Enabled |
| RAM-only token metadata | Unexpired, MFA claim present; no token output |
| Windows curl | 8.22.0, Schannel; intermittent HTTP 400 for unauthenticated ARM root, other calls fail exit 35 / connection reset |
| Controlled TLS 1.2 and IPv4 probes | Each obtained HTTP 400 once with normal verification; subsequent default probes reset. No stable workaround established |
| PowerShell | 7.6.10 / .NET: HttpRequestException → IOException → SocketException |
| Azure CLI | 2.93.0; some authenticated reads succeed, another fails during Python ssl.do_handshake with WinError 10054 |
| Identity endpoint | HTTP 200 |
| Production health | HTTP 200, including final check |
| Portal alternative | Portal opened, redirected to Microsoft sign-in; no authenticated operator session available to the agent |

**Localized failure:** intermittent ARM TLS handshake/transport, reproduced without an access token as well as with one, across three client stacks. No evidence that changing the Container Apps CLI extension would resolve it. DNS/TCP success does not prove TLS success. An ARM HTTP 404 is an application response, distinct from the HTTP 000/no-response transport failures. No HTTP 401/403 or policy denial was obtained in these failing probes.

**Root cause remains unresolved:** local/network path, endpoint behavior, or filtering cannot be distinguished with the available observations. No certificate/hostname validation was disabled; no insecure curl flags, proxy changes, network resets, firewall changes or production restarts. No new modifications to the ARM helper were made in this task. Intermittent read successes are insufficient evidence for reliable guarded provisioning, so no PUT/start operation was attempted.

## STORAGE / JOB — reconciliation

All checks used subscription above and resource group `rg-uninet-student`.

| Exact target | Latest authoritative result in this task |
|---|---|
| `stuninetdp395259d2` | HTTP 404 `ResourceNotFound` |
| `stuninetdp395259d2/default/github-keyring` | Direct share GET transport failed; not independently verified. Account 404 establishes no usable share under that account at that checkpoint |
| `uninet-env/uninet-dp-smb` | Azure CLI HTTP 404 `ManagedEnvironmentStorageNotFound` |
| `uninet-dp-rehearsal` | HTTP 404 `ResourceNotFound` |
| Job execution history | HTTP 404 `ResourceNotFound` |
| Microsoft.Storage registration | Previously Registered; fresh provider GET failed transport, not a new registration-state verification |

No uncertain write occurred in this continuation. Do not interpret failed reads as new evidence of absence or replay earlier provisioning automatically. Re-read these resources through a working authenticated client before any operator write.

## REHEARSAL

- Reused pinned image reference: `docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e`.
- Registry proof remains the existing verified manifest/config/layer/anonymous-pull receipt; no registry reauthentication or republish.
- Execution A: **NOT RUN**. Execution B: **NOT RUN**.
- Actual CIFS mount, Linux UID/GID/modes, SMB persistence and synthetic Unprotect: **NOT VERIFIED on Azure**.
- Generated local reviewed REST job payloads: [seed](./DpRehearsal.seed.20261126.review.json), [verify](./DpRehearsal.verify.20261126.review.json). Both use namespace `rehearsal/synthetic-20261126-transport-resume`, the same share and digest. Payloads contain no secrets.
- [Offline plan tests](../../scripts/azure/test-dp-rehearsal-plan.ps1): **4 PASS / 0 FAIL**, not live Azure evidence. No source change or new image required.

## Exact operator path through Azure Portal

Use a trusted browser/network and sign in yourself; do not send passwords, MFA codes, access keys or tokens to chat. Open the existing subscription and resource group. If Portal also fails ARM requests, use an existing trusted alternate network/client; stop rather than creating another account, share, region, tier or Cloud Shell storage.

### 1. Reconcile and preserve Production first

1. Select subscription `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, RG `rg-uninet-student`.
2. On `uninet-backend-api`, confirm latest/ready revision `uninet-backend-api--0000003`, Single mode, no storage volumes, and existing worker flags false. Do not select Edit and deploy, change traffic, or change secrets.
3. Check exact account, share, environment storage and job names above. Check Activity Log/deployment operations for in-progress or uncertain prior operations. If present, compare properties before proceeding; do not overwrite incompatible resources.
4. Check Microsoft.Storage registration and existing allowed-region/SKU/quota policies using Portal. Region must remain southeastasia. Stop on any required cost/configuration deviation from the approved plan.

### 2. Create only the approved Storage Account and classic share, if absent

Storage Accounts → Create:

- RG `rg-uninet-student`; name `stuninetdp395259d2`; region **Southeast Asia**.
- Account kind **StorageV2**, performance **Standard**, redundancy **LRS**. No Premium, geo redundancy or provisioned v2 fallback.
- Secure transfer required, minimum TLS **1.2**, anonymous blob access disabled, shared-key access enabled for the approved SMB registration. Authenticated public endpoint as approved, no public anonymous file access.
- Tag `uninet-purpose=github-keyring`. Review pricing/configuration before Create; do not enable unrelated paid options.

Account → Data storage → File shares → Add classic file share:

- Name **github-keyring**, protocol **SMB**, **Hot HDD pay-as-you-go**, quota **1 GiB**.
- Do not use the separate Microsoft.FileShares resource model. If Portal cannot specify the exact approved quota/model, stop and use an existing authenticated Cloud Shell/ARM client; do not accept a larger default.

### 3. Register storage on the existing environment only

Container Apps environment `uninet-env` → Settings → Azure Files → Add:

- Storage registration name `uninet-dp-smb`.
- Account `stuninetdp395259d2`, share `github-keyring`, access **ReadWrite**.
- Supply the account access key only directly within the authenticated Portal/platform definition. Do not copy it into logs, shell arguments, templates, chat or job environment variables.
- This is an environment storage registration, **not a Production app volume mount**. Do not modify `uninet-backend-api`.

### 4. Create the manual synthetic job with the reviewed payload

Container App Jobs → Create, name **uninet-dp-rehearsal**, existing environment **uninet-env**, same RG/region. Trigger **Manual**, CPU **0.5**, memory **1 GiB**, replica timeout **120 seconds**, retry **0**, parallelism/completion count **1**. No schedule, ingress, identity, production secrets or production registry credential.

The [seed payload](./DpRehearsal.seed.20261126.review.json) is the exact **REST job resource body**, not a complete ARM deployment template. Its `properties.template` contains the full container, guarded command/args, volume and mount options. Use those exact values in the Portal configuration. Do not run the job with a missing mount or substitute the container entrypoint without its reviewed args.

If Portal does not expose all required mount options, use Portal **Deploy a custom template → Build your own template**. Wrap the reviewed payload as the sole resource, adding `type: Microsoft.App/jobs`, `apiVersion: 2024-03-01`, and `name: uninet-dp-rehearsal` to that resource. Use the normal deployment template schema/contentVersion with a one-element `resources` array; keep the reviewed `location` and `properties` unchanged. Include no deployment scripts, outputs, extra resources, production app or credentials. Review the Portal validation/what-if before deploying; stop on any unexpected operation.

Mandatory mount: `dp-share`, AzureFile storage `uninet-dp-smb`, path `/mnt/uninet/github-keyring`, options:

```
uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1
```

### 5. Execute A, then B conditionally

1. Before Run now, re-read job configuration and confirm the pinned digest, seed phase and exact synthetic namespace; verify no other execution is running.
2. Run A **once**, record its actual execution ID, and follow Execution history and safe application logs to **Succeeded/Failed**. No blind retry if the request outcome is uncertain; inspect execution history.
3. Require A **Succeeded** plus `CifsMountVerified=true` and synthetic PASS/mode checks. A failure or timeout stops the procedure. Do not run as root or relax modes.
4. After A ends, update **only the synthetic job** to the complete [verify payload](./DpRehearsal.verify.20261126.review.json), or supply its full execution template through an existing authenticated client. Do not change the synthetic namespace/storage/digest. Then Run B once, record its distinct execution ID.
5. Require B Succeeded and synthetic payload/key persistence, both Unprotect checks and wrong-purpose/application rejection. A Succeeded alone is not persistence proof. No production key or DPAPI backup is involved.
6. If no existing usable Cloud Shell exists, do not accept a prompt to create backing storage. Portal/manual instructions are the fallback, not permission to provision additional resources.

Official references: [manual job execution](https://learn.microsoft.com/en-us/azure/container-apps/jobs), [classic Azure Files environment storage/mounts](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts), [job resource contract](https://learn.microsoft.com/en-us/rest/api/resource-manager/containerapps/jobs/get?view=rest-resource-manager-containerapps-2024-03-01).

## PRODUCTION preservation

Final successful metadata check:

- Latest/ready **uninet-backend-api--0000003**, mode **Single**.
- **3 secrets / 16 env / 0 volumes**; workers-off guard PASS.
- Neon/JWT secret references and registry reference metadata match the prior operation baseline. Secret values were not fetched or modified by this task; reference equality is not a claim of secret-value fingerprint verification.
- Final `/health` **200**.
- Production key transfer **NO**; backup read **NO**; app/revision/traffic/CORS changes **NONE**; database operation **NONE**.
- No evidence of a production change in compared fields. This read-only task cannot establish that no unrelated external actor exists beyond the observed state.

After an operator completes the synthetic executions, verify the same Production metadata/health, record execution IDs and safe PASS outputs, and confirm both executions ended. Prepare removal of the synthetic job/test namespace and revocation of its test access before requesting separate production-transfer approval. Do not delete the share or current key backup. Four historical Assessor key IDs remain unresolved; synthetic success does not resolve that compatibility question or authorize Production mounting/deployment.

## Files changed in this continuation

This report, the two reviewed synthetic REST payloads, and a README continuation link only. ARM helper/provisioner, synthetic executable/image, Backend, database and Production configuration unchanged.
