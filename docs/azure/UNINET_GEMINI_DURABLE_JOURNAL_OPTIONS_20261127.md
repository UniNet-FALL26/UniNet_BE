# Durable journal for ephemeral Cloud Shell — architecture proposal

## Decision

**Recommend a Windows durable coordinator with Cloud Shell as a one-attempt ARM executor, provided a live authenticated coordination channel is implemented and verified first.** No new Azure resources are intrinsically needed. This task establishes a protocol and synthetic evidence, **not an executable production transport**. The previous Cloud Shell write adapter remains blocked on ephemeral HOME and must not be used unchanged.

Do not solve this by moving a lock alone or downloading a backup after the request. Before any future PATCH, Windows must durably store the complete encrypted recovery checkpoint and consume the single submission authorization; Cloud Shell must verify that authorization and coordination availability. If no acceptable existing private live channel is available, choose supported dedicated Cloud Shell persistent storage through a separate resource/cost approval rather than weakening coordination.

Current state is unchanged: user-reported prior read preflight PASS; latest observed Cloud Shell HOME overlay/no clouddrive; Gemini last verified NOT_STAGED; no secret transfer, init, Azure call, PATCH or deploy performed by this investigation. Original Cloudinary operation artifacts are untouched.

## Comparison

| Option | Resources / cost | Production impact | Session-loss recovery | Replay/concurrency | Assessment |
|---|---|---|---|---|---|
| Official Cloud Shell persistent storage | Choose an eligible existing dedicated account/share, or separately approve new account/share. Azure Files storage and transactions billed; Cloud Shell compute free. No priced quote or existing eligible share is assumed | No Backend template change; Cloud Shell preference/mount changes only after approval | Cloud Shell persists HOME image/share; must verify actual mount, private access, fsync and replacement readback | Fixed durable operation lock + journal; not an Azure operator lock or server idempotency key | Least custom protocol. Current shell has no such mount; using a new dedicated share needs approval. Never use github-keyring |
| Windows authoritative journal + ephemeral Cloud Shell executor | No new Azure resource inherently. Existing Windows disk and existing approved private authenticated communication path. A tunnel/relay service must not be assumed available/free | No Backend changes; Windows coordinator and executor tooling only | Encrypted checkpoint on Windows survives entire shell loss; replacement shell can perform read-only ARM reconciliation | Coordinator durably consumes one permit before ACK, session/challenge-bound ACK; never reissues. External operators still need an exclusive deployment window | Preferred resource-minimizing architecture, but live coordination transport and Windows DPAPI persistence are implementation gates |
| Encrypted recovery bundle on approved external durable storage | No new Azure resource if an already authorized Windows protected location is used; remote destination cost/availability/access require explicit verification | No Backend change | Recovery possible only if complete bundle persisted and verified **before** mutation | Offline encrypted bundle alone does not prevent replay. Requires durable single-use coordinator or same persistent lock, and explicit uncertain-outcome handling | Useful checkpoint mechanism within Windows option, not a standalone solution to the live-coordination requirement |

Microsoft documents choosing existing/new Azure Files resources for persistence and describes HOME's disk image plus clouddrive. It also warns HOME may contain sensitive data. [Official persistence mechanism](https://learn.microsoft.com/en-us/azure/cloud-shell/persisting-shell-storage). Cloud Shell host usage is free; regular storage costs apply. [Official Cloud Shell pricing description](https://learn.microsoft.com/en-us/azure/cloud-shell/overview). No resource discovery, billing change or Cloud Shell preference reset was performed here.

An existing Data Protection account/share is not automatically eligible or approved for Cloud Shell user data. **Do not mount or write to the github-keyring share**, its synthetic namespace or production keys to solve this problem. A symlink into overlay does not provide durability.

## Proposed Windows coordinator protocol

### Trust and state

1. Fixed Windows operation registry keyed by exact subscription/app/secret name; no arbitrary version/directory override. Include the previous Windows Gemini lock and original Cloudinary journal in preflight. Take an exclusive local coordinator lock; this protects only this coordinator, not Azure globally.
2. Protect recovery state with CurrentUser DPAPI and a restrictive NTFS ACL outside Git. Record machine/user recovery requirements; Windows profile loss remains a separate backup concern. Validate ACL and byte restoration using synthetic data first. No production DP backup is involved.
3. Bind a fresh operation UUID and Cloud Shell process/session nonce to exact target, expected revision, candidate, source-envelope hash, package fingerprint and deadline. Pin verification/signing keys through the existing authenticated operator channel. Authentication keys are not exposed as command arguments or journal values.
4. Live channel must support authenticated request/reply and channel/session binding. No publicly exposed unauthenticated Windows HTTP listener, SAS, public upload, insecure websocket or automatic tunnel creation. **No suitable live route was discovered or exercised in this task.** Existing browser terminal access alone is not a tested RPC implementation.

### Pre-mutation checkpoint

5. Cloud Shell performs fresh validated ARM reads, obtains six existing values in RAM, candidate absence/references, runtime/revision/replica/health and no competing deployments. Windows credential envelope still derives only from root Gemini__ApiKey; no whole env upload.
6. Construct recovery checkpoint: exact pre-mutation runtime snapshot, old-secret preservation HMAC/key (or encrypted old values if separately approved), destination/request/envelope bindings and process nonce. Transport keys needed to decrypt/inspect after shell loss must also be recoverable. Encrypt to Windows coordinator and transfer through the private route. No plaintext old value or transfer private key is logged or written to unprotected disk.
7. Windows validates, DPAPI-encrypts and writes checkpoint **durably**, flushes file, verifies reopening/restoration and ACL, records sequence/checkpoint digest. Only then returns authenticated `CHECKPOINT_PERSISTED`. Missing disk, ACL failure, incomplete/corrupt state, lost response or unknown durability => STOP, no PATCH permit.

### One authorization and one dispatch

8. Cloud Shell immediately repeats ARM drift/secret comparison and sends a fresh authenticated challenge to the live coordinator for exactly one submission grant.
9. Coordinator checks operation/session/checkpoint and operator-approved window, exclusively claims the grant, durably records **MAY_HAVE_SUBMITTED / NEVER_REISSUE**, flushes/verifies it, then authenticates a very short-lived ACK bound to challenge, session, target and checkpoint. Journal failure or lost ACK never leads to a second grant. A consumed permit can represent zero actual requests; safety is conservative.
10. Cloud Shell verifies ACK, expiry and live coordination state, repeats local final checks and sends at most one PATCH through the reviewed no-retry HTTP client. If coordination is unavailable before request dispatch: STOP. No static uploaded ACK accepted as a substitute. No retry for response loss, rejected request, expiry or session replacement.
11. Post-write, compare candidate against decrypted root envelope and six prior values in RAM; compare full runtime/revision/replica/health and report safe results to Windows. Persist terminal evidence. Lost result => original MAY_HAVE_SUBMITTED remains authoritative until read-only reconciliation.

**Distributed-systems limit:** no protocol can prove the remote coordinator remains alive at every instant between a last message and Azure accepting an HTTP request. There is an unavoidable dispatch/partition window. The guarantee is: no request without a previously durable, consumed one-use intent and successful immediate coordination checks; after loss, no replay, and recovery from Windows checkpoint. If the requirement is interpreted as atomic Windows liveness + Azure acceptance with zero partition window, this design cannot meet it; neither a downloaded ACK nor a heartbeat can. Do not present fixture success as that guarantee.

### Session-loss recovery

12. Preserve coordinator state, lock, request/permit and envelope. Do not initialize a new operation. A new shell obtains only a separately authenticated **read-only recovery authorization**, never an execute permit.
13. Restore minimum recovery data from Windows into the trusted reader's memory, compare exact ARM state, old-value HMAC and runtime baseline; compare candidate with root envelope. No automatic secret overwrite/delete or publication of values.
14. Candidate exists + matching old/new proofs/runtime => intended persisted outcome reconciled. Candidate absent => request not currently reflected, **not permission to retry** after uncertain dispatch. Mismatch/incomplete ARM reads => unresolved STOP. Never turn a local absence into proof of Azure absence or a historical root cause.

## Azure-side and concurrent-operator limitations

- Candidate name is a detection guard, **not** an idempotency key for a full-secret-collection PATCH.
- The existing API/client has not demonstrated a usable resource ETag/If-Match contract. Do not claim CAS or exactly-once service processing. One client dispatch means at most one HTTP submission by that operation, not a global exactly-once transaction.
- Another operator can change secrets after the final read and before PATCH; carrying a full old collection can overwrite that change. Exclusive change window plus immediate comparisons is still required. Coordinator lock cannot exclude Portal/CLI/another machine. A concurrent mutation detected before write must abort; one in the read/write gap may only be detected afterward, and some overwritten transient values cannot be reconstructed without independent evidence.
- If the user requires prevention of **all** external concurrent writes, this client-only design is insufficient; an approved Azure-side access/change freeze or demonstrated conditional update is required. No RBAC, resource lock or policy change is included.

## Synthetic implementation and tests

Added [gemini_coordination_model.py](../../scripts/azure/gemini_coordination_model.py) and [test_gemini_coordination_model.py](../../scripts/azure/test_gemini_coordination_model.py).

The model has no Azure/network/credential loading and no production CLI. It uses synthetic checkpoint/secret-proof strings and HMAC-authenticated mock channel replies. It models create-only durable intent, atomic local grant claim, one-use ACK and no replay. It does **not** implement the private network transport, Windows DPAPI/ACL management, key transport, OS crash durability, distributed locks or production adapter integration. Those must be implemented/tested after architecture approval; existing deployment bundles remain unchanged and must not be treated as updated.

12 local fault-injection tests PASS:

| Case | Expected and observed fixture behavior |
|---|---|
| Normal | Durable consumed intent precedes one mock write |
| Session loss before PATCH | Zero mock writes; permit remains consumed |
| Session loss during PATCH | One mock attempt, outcome uncertain, read-only reconciliation never permits replay |
| Applied PATCH, response lost | Candidate found during read-only reconciliation, no second attempt |
| Journal write failure | Zero attempts; claimed grant remains blocked |
| Recovery state unavailable | Zero attempts |
| Concurrent mutation detected before dispatch | Zero attempts |
| Candidate already exists | Zero attempts; no grant |
| Old-secret preservation mismatch | STOP; recovery rejects proof mismatch |
| Duplicate grant / different session | Refused; no second grant |
| ACK lost | Zero attempts, durable intent retained |
| Tampered ACK | Refused; zero attempts |

Tests validate the protocol model, not actual Azure or live transport. No Production state was freshly read or certified by this task.

## Concrete next approval and remaining gates

Recommended next approval is **source-only implementation of Windows coordinator + private live-channel feasibility prototype**, DPAPI/ACL persistence tests, encrypted checkpoint/restore tests and integration with the existing mock ARM adapter. No real credential transfer or PATCH. Keep the old Cloudinary journal immutable and maintain Gemini NOT_STAGED status until fresh evidence changes it.

First establish an allowed existing authenticated live route between the browser/Cloud Shell and Windows. If none is available without a new tunnel/service, report that before provisioning or exposing anything. Then compare the real complexity/cost against a **dedicated supported Cloud Shell backing share**; that option is the simpler operational fallback and requires separate resource/configuration approval. This task does not select an unverified existing share or quote a fabricated price.

No Phase B execution command is issued for the model. To resume actual Phase A securely: approve the chosen architecture, implement the missing transport/persistence pieces, exercise actual Cloud Shell synthetic interruption/recovery, then fresh target preflight and separately approve the exact one-PATCH execution.
