# UniNet — Synthetic evidence collection without new logging resources

**READ-ONLY INVESTIGATION COMPLETE. A/B remain NOT RUN. Option C is a design proposal only.**

## CURRENT LOGGING — actual checks

Approved subscription `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, RG `rg-uninet-student`, environment `uninet-env`.

| Check | Result / qualification |
|---|---|
| Environment ARM GET | `appLogsConfiguration` present; `destination=null`; `logAnalyticsConfiguration=null`; no customer ID |
| Environment diagnostic-settings list | Successful native CLI read returned **0 routes** after earlier transport failures |
| RG workspace inventory | Successful scoped resource list returned **[]** for `Microsoft.OperationalInsights/workspaces` |
| Existing persisted destination | **None discovered/configured through the checked environment paths** |
| Workspace outside RG/subscription | Not inventoried globally; no configured environment route references one. Do not claim none exist account-wide |
| Portal | Shared page no longer usable (session/network error); no Portal job-log verification |
| Production health | HTTP **200** |
| Fresh final Production metadata | Read transport failed; **NOT VERIFIED this task**, previous user diagnostic reported unchanged |

No environment logging update, diagnostic setting creation, workspace/storage creation, job deployment/start, key backup access, database operation, production configuration write or image build/push occurred. Existing account/share/registration and the pinned image were preserved. Existing receipt/one-attempt guards unchanged. No tests were run because no executable/source behavior changed in this task; documentation/diff verification only.

Azure documents direct Log Analytics storage, Azure Monitor routing and real-time streaming separately. Real-time console access can exist even when log storage is disabled; this is not retention. A null destination is reported exactly as returned, not relabeled as a verified `none` value. [Logging destinations](https://learn.microsoft.com/en-us/azure/container-apps/log-options).

## Official execution-specific log support

The current official CLI supports:

```bash
# Illustration only: no existing execution is selected or queried by this task.
az containerapp job replica list \
  --subscription 395259d2-88e2-44e1-8d0e-4d0c4973fde7 \
  --resource-group rg-uninet-student --name uninet-dp-rehearsal \
  --execution "$EXECUTION_ID_FROM_START_RESPONSE"

az containerapp job logs show \
  --subscription 395259d2-88e2-44e1-8d0e-4d0c4973fde7 \
  --resource-group rg-uninet-student --name uninet-dp-rehearsal \
  --execution "$EXECUTION_ID_FROM_START_RESPONSE" \
  --replica "$REPLICA_FROM_THAT_EXECUTION" --container synthetic-dp \
  --tail 100 --follow false
```

These are **reference commands, not a proposed execution/start**. Never omit execution/replica and accept automatic latest selection. A future runner would capture output in RAM and expose only validated safe markers, not raw logs or authorization tokens. Explicit command timeout is needed because the underlying stream can remain open. CLI support is preview and may depend on an existing extension; no extension installation performed here.

Official documentation explicitly warns that a replica can cease to exist after its job pod is cleaned up. `--tail` returns up to 300 prior lines through an accessible replica; it is **not a guaranteed retained archive** after pod cleanup. [Job log CLI](https://learn.microsoft.com/en-us/cli/azure/containerapp/job/logs), [replica CLI](https://learn.microsoft.com/en-us/cli/azure/containerapp/job/replica).

Read-only review of the [official CLI implementation](https://github.com/Azure/azure-cli-extensions/blob/main/src/containerapp/azext_containerapp/custom.py), `stream_job_logs`, corroborates the mechanism: scoped job console token, job event-stream endpoint, replica lookup, then execution/replica/container `logstream`. It does not obtain retained workspace data. No such token was requested or printed during this task. This is an official-client implementation detail, not permission to invent an unauthenticated endpoint.

Portal near-real-time console streams have the same conceptual distinction from persisted logs. We did not confirm the current job-specific Portal UI in an authenticated usable session. An available Portal button would not remove the replica-lifetime limitation. [Streaming overview](https://learn.microsoft.com/en-us/azure/container-apps/log-streaming).

## OPTIONS

| Option | Current feasibility | Resources / changes | Decision |
|---|---|---|---|
| A. Existing retained logs | No existing configured route/workspace found in checked scope | Would first need an actual existing route and query authorization; none established | Not currently available; do not create a workspace implicitly |
| B. Execution-specific stream | Officially supported while a relevant replica remains accessible | Runner capture logic changes; no new resource/image inherently required | Useful optional corroboration, not reliable sole evidence for the current fast-exit executable |
| C. Durable synthetic result receipt | Feasible design using the already-approved SMB share | New reviewed synthetic executable/image digest, reviewed templates/runner, synthetic-only signing material and readback authorization | **Recommended, subject to separate approval** |

### Why B alone is not the recommended next execution path

The existing seed/verify executable writes its PASS line near exit and does not wait for an observer. The controller receives a start ID, then discovers a replica and attaches the stream. For a short process, pod cleanup can win that race. There is no documented minimum retention guarantee to make post-Succeeded collection dependable. Successful tail output is possible, but not guaranteed; no live latency/retention experiment was performed.

Inference from those documented limits and current code: the present runner cannot promise evidence collection merely by replacing its workspace query with post-completion streaming. Missing stream data would require NOT VERIFIED and no B; it must not trigger another seed. Artificial sleeps or a hold-open/acknowledgment wrapper would change the reviewed job lifecycle and still need bounded failure/handshake review. No such change is implemented or proposed as an unreviewed workaround.

## C — proposed synthetic durable receipt design (NOT IMPLEMENTED)

### 1. Provenance and separate execution binding

- Controller records a fresh random run ID, a separate 256-bit challenge for each phase, approved job/environment IDs, expected namespace/tool version/image digest, and the existing ARM/local operation journal before any start. These are synthetic metadata; never use production backup or credentials.
- A new reviewed synthetic executable reads platform-injected `CONTAINER_APP_JOB_NAME` and `CONTAINER_APP_JOB_EXECUTION_NAME`. Reject missing/invalid values and explicit user overrides of these built-ins in the job template. Azure documents these built-ins for Jobs. [Platform variables](https://github.com/MicrosoftDocs/azure-docs/blob/main/articles/container-apps/environment-variables.md).
- Controller compares the receipt execution name against the **actual returned ARM start response ID**, not a latest-list guess or a self-reported arbitrary ID. It also verifies exact execution template/digest, phase, start/end state and the known synthetic namespace.
- A and B must be distinct ARM execution resources with different IDs. B begins only after A Succeeded and its receipt passes independent validation. A per-process random instance ID is additional metadata, not a substitute for platform execution IDs.

### 2. Do not trust a writable-share JSON `PASS` on its own

- Receipt envelope contains version, run ID, phase challenge, execution name, phase, unique instance ID, check booleans, and a synthetic artifact-manifest digest. It contains **no key XML, protected payload, plaintext challenge payload, credential, OAuth data or production facts**.
- Controller generates a fresh **ECDSA P-256 signing pair per phase**, keeps only the public verification key in its external operation journal, and provides the private signing key through a **synthetic job secret** for that phase. Never put that key in template literals, image layers, share files, console or command-line arguments. No Production secret/reference is reused. Synthetic secret creation/update is part of the future approval scope, not done now.
- Executable signs a canonical receipt only after all required checks complete. Controller verifies with its pre-recorded public key; it must not accept a public key supplied inside the same share receipt. Separate phase keys prevent seed material from authenticating a verify result.
- A random nonce + SHA-256 alone protects freshness/corruption but **does not authenticate PASS** against someone who can rewrite the share. That weaker mechanism is not the recommended verification boundary.
- This is not hardware/container attestation and does not protect against a subscription owner or principal that can read/update job secrets or replace the job. Trust is limited to the reviewed image, controlled job configuration and authorized controller. Limit competing job/share writers and stop on unexpected config/execution drift. Do not claim hostile-admin tamper resistance.

### 3. Atomic persistence and stale-result rejection

- Namespace scoped under `rehearsal/<new-run-id>/`; retain prior namespace and records rather than overwrite them. A fresh namespace does **not** authorize rerunning an uncertain earlier seed: all prior operation journals/executions must first reconcile.
- Each phase writes a bounded receipt named by its actual execution ID, using a private temporary file in that directory, flush/close, and rename with no-overwrite semantics. Validate actual SMB behavior before claiming atomicity. Never overwrite an existing success receipt or delete one to force a retry.
- A signs a manifest over synthetic state/key membership and content fingerprints. B verifies A's signed manifest, then checks the exact persisted artifacts before Unprotect. Synthetic hashes are audit metadata, not production key access. B's signed receipt includes A's validated receipt/manifest digest.
- A receipt must match the external run/challenge, phase key, ARM execution ID, expected image, artifact chain and terminal Succeeded. Time/mtime or execution Succeeded alone is insufficient. Missing, partial, corrupt, stale, unsigned, mismatched or FAIL receipt means NOT VERIFIED/FAIL. A signed receipt written just before a process crash is not enough without ARM Succeeded.
- No auto retry/start/seed. A controller interruption retains intent; reconciliation can later read ARM and existing receipt without new writes.

### 4. Required checks inside the new executable

Move/duplicate actual CIFS validation into the trusted executable so the signed outcome covers it, preserving the existing shell guard as defense in depth:

1. Exact mount point resolves to CIFS in mountinfo/proc; expected share/mount configuration read back from ARM separately.
2. Actual UID/GID 1654, private directory/file mode checks, no symlink/path escape, read/write/create and flush/readback.
3. A freezes synthetic key membership and state. B verifies identical persisted manifest and uses key generation disabled.
4. Both synthetic GitHub and Assessor Unprotect restore the expected synthetic value/hash.
5. Wrong application and wrong purpose each throw the expected cryptographic rejection; unexpected exception types do not count as the intended negative-test PASS.
6. Final receipt is created/signed only after relevant checks; errors cannot reuse a prior PASS.

The old pinned executable does not implement these receipts, execution binding or signing. **A new separate immutable image tag/digest is required for C.** Keep the old digest as historical evidence; no overwrite/republish of it. Application discriminator/purposes used by synthetic tests remain unchanged. New templates need review because digest, namespace/challenge/secret inputs and receipt contract change. Do not patch the current approved payloads in place without recording versions.

### 5. Read-only reconciliation / existing access

- Proposed controller reads only the exact small **receipt files** via authenticated Azure Files data-plane GET, applies signature/context checks in memory and reports safe metadata. It never downloads key XML or `synthetic-state.json` as operator evidence.
- Prefer an existing authorized data-plane read identity or narrowly scoped read-only file SAS. If account-key auth is necessary, resolve it only in RAM/platform credential flow under explicitly approved synthetic scope; no connection string/keys in argv, logs or Git. Do not assume management-plane deployment rights imply data-plane read permission. Verify before A starts; do not silently grant a role or create a new identity.
- File ETag/length/readback checks protect transport/concurrency observations; receipt signature is what authenticates content. Azure Files is not an immutable ledger merely because ordinary code uses no-overwrite.
- Use existing share/account/registration, no reader Container Apps Job and no third execution required. If read authorization cannot be established without new permissions/resources, stop and seek that specific decision.

### Cost / security impact

No additional Azure resource is proposed for C, no new workspace, diagnostics route or logging retention charge. Existing 1-GiB quota remains unchanged. A few small receipts add storage and SMB transactions; signing adds small computation within the already approved job envelope. Existing job execution/network/registry costs remain usage-based, so not described as free or a guaranteed hard cap. No SKU, CPU/RAM, timeout/retry or quota increase is proposed. New synthetic image publishing is an artifact update, not a new paid Azure service.

Synthetic job secrets and data-plane receipt read access are additional controlled credentials/operations requiring review; they must be removed with the test job after completion and before production key transfer. No persistent Azure key-management service is introduced.

## RECOMMENDATION / exact approval boundary

**Prefer C** because it decouples evidence readback from a short-lived replica while preserving no-new-resource/no-Production-change constraints. Direct streams can remain optional troubleshooting/corroboration; retained logs become optional rather than mandatory only when signed durable evidence fully replaces their verification function. This changes the evidence mechanism, not the required runtime checks.

Requested approval for a future implementation would cover only:

1. Synthetic executable receipt/signature contract, fixture checks and controlled failure tests.
2. One new immutable synthetic image tag/digest, keeping the current image unchanged.
3. Versioned reviewed synthetic-only job templates/controller with per-phase signing secrets, platform execution identity and explicit receipt read authorization. No Production secrets/roles/config.
4. Azure execution remains gated: no A/B until local review, fresh resource/Production guards, receipt read authorization, clean/reconciled operation journal and exact image/template/readback checks PASS. Preserve 120s/retry0/0.5CPU/1Gi and exactly two approved executions; no default extra resource/job/retry.

**Not approved or implemented now:** C code/image/template changes, signing secrets, SAS/key acquisition for receipt reads, job deploy/start, diagnostic/workspace creation, Production key transfer or Backend deployment. This report and README link are the only local edits.

## NEXT

- If C is approved, implement only that proposal and prepare a new Cloud Shell bundle for review. Do not run the existing workspace-dependent runner as a workaround.
- If C is declined, B can only be offered with an explicit reviewed evidence-capture/acknowledgment lifecycle and documented failure outcome; the present fast-exit job plus post-Succeeded stream is not sufficient to guarantee collection.
- Before any eventual A/B, reconcile the supplied state (`receiptExists=false`, no job/deployments, no submitted write) again through a reliable client. Do not erase old receipts or retry uncertain operations.
- After A/B PASS, end executions and plan synthetic job/secrets/namespace access cleanup. Retain the share/account/current production backup; production transfer stays separately approved and historical Assessor compatibility remains unresolved.
