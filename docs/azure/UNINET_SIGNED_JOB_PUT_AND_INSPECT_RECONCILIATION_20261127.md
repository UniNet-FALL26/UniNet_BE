# Signed v1: Job PUT400 and inspect FileREST404 reconciliation

## Decision / live evidence boundary

Follow-up research and conditional A/B/C comparison: [mountOptions support boundary](./UNINET_MOUNTOPTIONS_SUPPORT_BOUNDARY_20261127.md). Sanitized [Microsoft inquiry draft](./UNINET_MOUNTOPTIONS_SUPPORT_INQUIRY_20261127.md) is prepared but not sent. Jobs2024-03-01 schema includes mountOptions; official App examples do not prove this Job's support matrix. No v2 migration/provider switch has been selected or authorized.

### Operator follow-up: exact validation code confirmed

Latest operator ARM environment GET (2024-03-01): provisioningState Succeeded, workloadProfiles null. This is consistent with the legacy Consumption-only environment shape; null alone is not independent proof that environment type is the specific cause of the mountOptions rejection. Do not claim the share, credentials or storage registration failed, and do not infer that a new API version or v2 environment necessarily resolves the rejection. No more repeated generic preflight is needed to establish the existing blocker.

#### Bounded paths forward (proposal only)

1. **Retain filesystem/CIFS contract:** establish the provider's exact mountOptions support restriction for Jobs/environment using authoritative support details. If a supported isolated environment is required, prepare its exact resource/cost/template proposal before asking approval or provisioning. Consumption workload profile is different from a Consumption-only environment. A separate-environment synthetic PASS would not by itself validate the current Production environment/mount or authorize migration. Do not alter existing environment or production app in place.
2. **Alternative durable key provider:** consider the supported ASP.NET Core Azure Blob key repository within the existing StorageV2 account, avoiding a filesystem mount dependency. This requires a separately reviewed source/provider change, package/auth/at-rest-protection design, private blob container approval, synthetic compatibility and concurrency tests, explicit key-transfer/import design preserving key IDs/revocations/application discriminator/purposes, and mount-independent rollout/rollback. It does not satisfy the approved CIFS rehearsal contract and cannot be relabeled as its PASS. No implementation/resource/auth/key transfer is authorized here. Historical Assessor key IDs remain unresolved with either path.

References: [environment types](https://learn.microsoft.com/en-us/azure/container-apps/environment-type-consumption-only), [storage mounts](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts), [ASP.NET Core key storage providers](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-10.0). This follow-up changes documentation only; no new Azure calls, source change or test rerun. Existing 87-check result remains the last local verification.

Subsequent Cloud Shell read-only Activity Log inspection found a Started/Failed BadRequest pair for `Microsoft.App/jobs/write`, correlation `79adc1c2-a778-478e-a73b-011731599f9d`, terminal event `ded6dde2-5690-4ef0-9159-0bfb23410959`, `2026-11-27T00:39:27.1638785Z`. Exact validation code: **ContainerAppVolumeMountOptionsNotSupported**, field mentioned: **mountOptions**. Current job absent; Production metadata unchanged in operator checks. Home-directory search found the script but no operation JSON/pending journal. Do not recreate the journal or reinterpret absence as a fresh-attempt authorization.

This supersedes the earlier "exact Azure reason unconfirmed" status below: the rejection is now localized to mountOptions. The deeper support boundary (job/environment/API/particular option) is not established by the code alone. Official storage-mount docs describe mountOptions generally; they do not prove this exact job/environment accepts it. Do not assume an API bump or Workload profiles environment will solve it without further evidence. Do not drop UID/GID/private-mode options, run root, chmod0777, create resources, change Production environment or retry PUT to probe support.

Diagnostics allowlist now recognizes this exact observed code; new regression test first failed then passed. New total: 83 Python tests +4 template checks =87 PASS, no failures/skips. Pinned image, executable and reviewed templates remain unchanged. Original 86-check result and bundle checksum below describe the earlier delivered bundle; no replacement bundle published in this follow-up.

Next read-only investigation: retrieve sanitized support-related facts from the matching error message and environment properties; distinguish missing platform support from an unsupported option. If the contract requires a different environment/resource or a storage-provider redesign, prepare a separately approved plan and cost review. No automatic replay or same-journal recovery is available, especially while the original journal cannot be located. The failed control-plane event plus present absence is useful rejection evidence, not proof of executed synthetic checks or recoverability of the lost local journal.

**BLOCKED for corrected PUT/replay; read-only diagnostic bundle ready.** No Azure calls/writes, job starts, image build/push, cleanup or Production/database/key-backup operation performed by this task. Live state is operator-supplied evidence; Cloud Shell journal is not available in this checkout and Portal session is expired.

Operator reports: capabilities/preflight PASS, CONFIGURE_SEED HTTP400, mutation intent saved, journal exists, Production unchanged. Inspect and CLI show job absent (ResourceNotFound), executionCount null; no synthetic deployments in history. Null means the parent job is absent, not a successfully queried empty execution list. Current absence does not establish historical absence of every side effect.

## Root causes

### PUT400: exact Azure reason unconfirmed

The old HTTP transport discarded the rejection body. Its journal retained intent but not validation code, correlation or time. HTTP400 establishes a rejection response, not a safe retry authorization. Need matching terminal failed Activity Log event and safe error code/field to identify the correction. Missing logs/permission errors remain unresolved, not PASS.

Actual generated request reviewed against [Microsoft.App/jobs 2024-03-01](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/2024-03-01/jobs):

| Field | Actual request / assessment |
|---|---|
| Envelope | location + properties; ARM template type/name/apiVersion removed before PUT |
| configuration.secrets | one name/value pair in schema-supported properties.configuration location; value injected in RAM |
| Manual config | Manual, timeout120, retry0, parallelism1, completion1 |
| Env secretRef | matches receipt-signing-seed / receipt-signing-verify |
| environmentId | exact approved uninet-env resource ID |
| volume/mount | AzureFile, uninet-dp-smb, approved path and exact mount options |
| container | reviewed immutable image, .5CPU/1Gi, reviewed command/args |
| API/region | 2024-03-01 / southeastasia |

No proven structural error identified. Schema-compatible structure does not prove provider/policy acceptance. **No speculative PUT/template/image correction was made.**

### Inspect404: confirmed control-flow/stage defect; service error code pending

After reading an existing journal with no execution IDs, inspect still listed:

`GET https://stuninetdp395259d2.file.core.windows.net/github-keyring/rehearsal/<journal-run-id>/receipts?restype=directory&comp=list`

Its stage incorrectly remained RECEIPT_SHARE_METADATA_READ from the successful capability probe. This call targets the receipt directory, not share metadata. No successful Seed had created this namespace. ResourceNotFound/ParentNotFound is consistent with a missing run/receipts parent; that response cannot distinguish which ancestor is missing. ShareNotFound, auth failures and arbitrary proxy404 must remain failures.

## Changes and safety

- [Controller](../../scripts/azure/cloud-shell-signed-dp-rehearsal.py): correct inspect stages; narrow pre-execution missing-directory handling; future HTTP rejections retain safe metadata while preserving prior operation entries. No recovery/replay/start mode added.
- [Transport](../../scripts/azure/signed_dp_transport.py): bounded response parsing; allowlisted Azure codes/field paths only, never raw messages/bodies/secret values; FileREST404 must carry recognized XML ResourceNotFound/ParentNotFound for scoped receipt paths. Share/auth/arbitrary404 rejected.
- [Read-only reconciler](../../scripts/azure/cloud-shell-reconcile-signed-dp.py): journal SHA and safe intent summary, exact ARM job/deployment reads, filtered job write/start/delete Activity Log, final Production/health check. ARM wrapper prohibits PUT/start/other POST; only existing listKeys semantic credential read allowed in RAM.
- [Regression fixtures](../../scripts/azure/test_signed_dp_reconciliation.py): 21 added cases.

Missing receipt-directory allowance requires no execution/status/verification facts, exactly one recognized CONFIGURE_SEED intent/outcome, explicit ARM job absence, both legacy deployment absences, Production and no-competing-deployment guards. It permits read-only inspection, not replay. Missing receipts after recorded executions still fail. Unknown transport outcomes never prove absence. Journal is read without rewriting; hash rechecked after inspection.

## Tests

- Existing signed37 + new reconciliation21 + legacy runner24 = **82 PASS / 0 FAIL / 0 SKIP**.
- Legacy template checks **4 PASS**; **86 unique checks total**.
- Python syntax, signed template canonical fingerprints, generator parity and bundled default self-check PASS.
- git diff --check PASS with existing LF/CRLF warnings; unrelated work preserved.
- Executable/image unchanged. Cross-language tests use previously built DLL. All tests are offline fixtures, not Azure CIFS/runtime PASS.

## Bundle and exact next commands — read-only

ZIP outside repository: `D:/uninet/artifacts/dp-signed-local-20261127/cloud-shell-signed-dp-v1-reconcile-20261127.zip`.

SHA256 `9273ea010cca5d913b9e7c16ef2bb84e1308e5e4102693f021135f54c61acc33`.

Nine flat files, no journal, pending journal, credentials or key backups. Prior bundles remain intact. Templates and signed image unchanged:

`docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:13a9da8c40ef5bc785076a17cc94b6a09bbb822c695a72c68dee9c2ed215dcff`

Upload ZIP into existing Cloud Shell. Extract into the **same existing runner directory**, preserving journal and pending files:

```bash
sha256sum "$HOME/cloud-shell-signed-dp-v1-reconcile-20261127.zip"
python3 -m zipfile -e "$HOME/cloud-shell-signed-dp-v1-reconcile-20261127.zip" "$HOME/uninet-dp-rehearsal"
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-signed-dp-rehearsal.py"
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-reconcile-signed-dp.py" --start-time 2026-11-27T00:00:00Z
```

Use existing venv interpreter if required. Start time must precede original PUT; adjust UTC if the attempt was earlier. >=1000 events rejects incomplete window. Reconciler reports safe metadata only, never raw statusMessage/request bodies. Unrecognized codes/free-text-only errors intentionally remain undisclosed and need secure operator review. No need to rerun capabilities because output was missing; fresh guards here serve durable-state reconciliation.

## Recovery plan / required approval

1. Preserve journal and prior evidence. Download journal privately if needed; do not paste raw journal into chat.
2. Obtain matching terminal failed write event using original attempt UTC/correlation. Check any unexpected start/delete/write events. Explicit job absence is distinct from queried execution history.
3. If Activity Log evidence is absent, ambiguous, denied or truncated, stay blocked. Do not infer safe replay from current absence alone.
4. Prepare smallest evidence-based payload correction and regression test. This bundle deliberately preserves the original payload and must not be used to retry it.
5. Only after the rejected write's durable outcome is established, implement/review an explicit same-journal recovery action. Preserve original intent/public-key/challenge history and append approval-bound attempt facts. Aborted process private keys are gone; new keys/challenges require a versioned recovery record, not journal deletion or a new folder.
6. Obtain separate approval for exact corrected PUT and any subsequent A/B execution. No recovery mutation is implemented or authorized here. Unknown write/start outcomes always require reconciliation; never auto-repeat START.

Production key transfer, Backend deployment, CORS, migrations, Neon/JWT/registry, Assessor data and workers remain outside scope.
