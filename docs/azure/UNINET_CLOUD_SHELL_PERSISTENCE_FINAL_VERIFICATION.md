# UniNet Cloud Shell persistence — final verification report

Date: 2026-11-28 Asia/Saigon. **Verification completed with a test-run STOP; missing tests are not promoted to PASS.**

## 1. Summary and evidence attribution

Persistent Azure Files is mounted at the correct dedicated identity. The user's successful cross-session read/write and synthetic journal recovery evidence is retained, not repeated unnecessarily. This run independently verified subscription, ARM account/share metadata, live mount identity/flags and capacity.

The new synthetic verification helper stopped during a **read-only preflight parser error**, before creating any synthetic directory, file or lock. Follow-up read-only diagnostics confirmed the cause: `lslocks -J` exited 0 with empty stdout; unconditional JSON parsing raised JSONDecodeError. The helper was fixed/tested locally, but **not rerun remotely** under the instruction to stop on unexpected errors. No cross-session locking, new process-termination recovery or robustness write test actually ran this time.

This is not a failed Azure persistence test: it is a confirmed helper error plus incomplete verification. No Production readiness is granted.

Evidence classes:

- **Direct agent observation:** live read-only Cloud Shell commands and ARM metadata in this run.
- **Operator-provided prior evidence:** the user's explicitly reported two-session file persistence, journal `RECOVERED`, basic same-session contention/release. These are accepted as supplied observations, not falsely attributed to this run.
- **Local-only:** syntax and parser fixtures; no Azure/SMB behavior inferred from them.

## 2. Actual resources and mount

Subscription verified by `az account show`: `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, Enabled.

| Item | Direct readback |
|---|---|
| RG | rg-uninet-student |
| Account | stuninetcs395259d2 |
| Account resource ID | `/subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.Storage/storageAccounts/stuninetcs395259d2` |
| Account provisioning | Succeeded |
| Region / SKU | southeastasia / Standard_LRS |
| HTTPS-only / minimum TLS | true / TLS1_2 |
| Anonymous blobs | false |
| Shared-key access / public network | true / Enabled |
| Share | uninet-cloudshell |
| Share resource ID | Account ID + `/fileServices/default/shares/uninet-cloudshell` |
| Protocol / tier / quota | SMB / Hot / 6 GiB |
| Mount source | `//stuninetcs395259d2.file.core.windows.net/uninet-cloudshell` |
| Mount target / filesystem | `/usr/csuser/clouddrive` / cifs |
| HOME | `/home/trangtanduoc` |
| `~/clouddrive` canonical path | `/usr/csuser/clouddrive` |
| Synthetic test root | `~/clouddrive/uninet-persistence-test`; validated existing directory, not itself a symlink |
| Selected live mount flags | `vers=3.1.1,file_mode=0777,dir_mode=0777,noperm` |
| Capacity from df | 6.0G total, 5.1G used, 1.0G available, 84% used (rounded) |

Only selected safe mount flags were emitted; no credential-bearing mount options were displayed. Correct mounted source is direct identity evidence; a symlink or folder name alone would not have been sufficient.

The prior [account execution handoff](UNINET_DEDICATED_CLOUD_SHELL_STORAGE_EXECUTION_20261127.md) recorded STOP before share creation/mount. That report remains historical. The user's intervening setup and this run's ARM/mount readback establish the later state; they do not rewrite who performed those intervening changes.

No metadata or file read on the separate Data Protection account/share occurred. No Azure key listing, secret listing, token export, business DB query or provider call occurred. Portal reconnect was used to access the existing shell; no reset, remount or forced Cloud Shell restart.

## 3. Tests executed and not executed

| Verification | Status | Evidence / limit |
|---|---|---|
| Subscription/approved storage identity | PASS | Agent ARM/CLI metadata and findmnt |
| SMB mount and protocol | PASS | Agent findmnt cifs + vers=3.1.1 |
| Free capacity | PASS with warning | About 1 GiB available; no expansion/cleanup |
| Two-session file read/write | PASS — operator evidence | User reported direct successful runs; not rerun |
| Existing synthetic journal persisted/recovered | PASS — operator evidence | User reports `status=RECOVERED`, `operation=synthetic-test`; contents not reread this run |
| Basic same-session lock contention/release | PASS — operator evidence, classification limited | User observed Permission denied during held lock then exit 0 after release; syscall stage/errno not supplied |
| Existing local lock discovery | INCOMPLETE_SCOPE | lslocks exited 0, stdout empty; no listed visible local rows, not proof of no remote lock |
| Two independent Cloud Shell clients holding/contending | NOT_TESTED | Only one verified shell client; did not manufacture independence using two processes/tabs |
| New process-termination recovery | NOT_TESTED | Helper stopped before namespace creation |
| Duplicate recovery/idempotency | NOT_TESTED on SMB in this run | Prepared test source only; not confused with prior local protocol fixtures |
| Concurrent recovery prevention | NOT_TESTED | No new lock acquired |
| Atomic rename/complete-record readers | NOT_TESTED | No rename performed |
| Interrupted write/temp cleanup | NOT_TESTED | No temporary files created/deleted |
| Corrupt/invalid journal rejection | NOT_TESTED remotely | Prepared cases not executed |
| VM/storage/session abrupt crash durability | NOT_TESTED | No VM/storage failure injection; process exit would not establish it anyway |
| Helper Python syntax | PASS — local | Compilation only |
| Empty/malformed lock-list parser regression | PASS — local, 9 cases | Empty/whitespace/null/list accepted appropriately; malformed/nonconforming shapes rejected |

## 4. Confirmed error and response

Initial helper: [verify-cloud-shell-synthetic-journal.py](../../scripts/azure/verify-cloud-shell-synthetic-journal.py).

Observed safe result:

```json
{"status":"STOP_KEEP_ARTIFACTS","stage":"READ_ONLY_STORAGE_IDENTITY","errorType":"JSONDecodeError","azureResourceWrites":0}
```

Read-only diagnostic isolated both candidate JSON commands:

```text
findmnt: exit=0, JSON=PASS
safeOptions=[vers=3.1.1,file_mode=0777,dir_mode=0777,noperm]
lslocks: exit=0, stdoutLength=0, stderrPresent=false, JSON=EMPTY
newRunDirectories=[]
```

**Root cause VERIFIED:** helper assumed successful `lslocks -J` always emits a JSON document. This environment emitted zero bytes with success. It is not evidence of a network error, storage identity mismatch, held-lock conflict or permission failure.

Local correction `visible_lock_rows` handles an empty successful result as no **listed local rows** and still rejects malformed/nonconforming nonempty output. The command's exit status must be 0 first. This does not bypass actual contention tests or establish absence of remote SMB clients. Nine local fixtures PASS; no remote replay was performed.

## 5. CIFS locking and concurrency limits

Linux documents SMB propagation/mandatory-lock differences for flock; a separate descriptor's I/O may return EACCES under a held SMB lock. Behavior depends on kernel, mount and server. Thus **Permission denied alone is not sufficient to classify a contention result**. [Linux flock manual, CIFS details](https://man7.org/linux/man-pages/man2/flock.2.html).

Required future test: Session A emits a marker only after lock acquisition; independent Session B proves same share/file identity and tries nonblocking acquisition while A is confirmed held; B's open/lock stage and exact errno are recorded; A explicitly releases and B succeeds. Use pipes/acknowledged markers, not a fixed sleep. Confirm different actual clients/mount sessions, not merely different shell PIDs in the same container. If Cloud Shell cannot maintain independent simultaneous clients, keep CROSS_SESSION_LOCKING=NOT_TESTED.

The prepared helper uses same-client subprocesses with a stdout readiness handshake and stdin release acknowledgement; that only tests process-level exclusion, not cross-client locks. It was not run past preflight. A future lock failure must distinguish open permission denial, lock EACCES/EAGAIN correlated to known holder/release, network/timeout and unexpected exception. A local lslocks result cannot enumerate all remote holders.

Do not use a filesystem lock as proof no Azure Portal/CLI operator is mutating resources. Independent Azure writers, full-collection PATCH races and uncertain outcomes still require their own production protocol/approval.

## 6. Recovery and robustness scope

Existing user-reported RECOVERED journal establishes readability/recovery of that synthetic state across sessions. It does not establish all production idempotency or crash guarantees.

Prepared but unexecuted new test would create PREPARED JSON in a UUID-owned directory, flush and exit a child with code 91, then run independent recovery twice; only one exclusive synthetic effect marker would be allowed, followed by a temp-file/replace journal transition. This is a **process termination simulation**, not a VM, Cloud Shell host or Azure Files crash. Its deliberately small workflow does not resolve arbitrary cross-resource exactly-once side effects or failure between effect creation and journal commit; those windows need explicit idempotent recovery logic, not a blanket replay.

Rename checks would observe only complete old/new records on one mount, with stated overlap limits. They cannot prove all-server/client atomicity, acknowledged-write durability or cache visibility. File fsync alone is not proof that a Cloud Shell HOME image and every remote layer survive every failure. Corruption checks must reject truncated JSON, invalid states, wrong operation IDs and ambiguous temp state rather than repair silently.

Recommended journal format: schema/version, random synthetic operation ID, approved target identifiers, stage/intent, timestamps/sequence, safe status/error category and code version. No API keys, passwords, bearer headers, full secret collections, DP XML, protected payloads or raw provider responses. HMAC verification keys or wrapping private keys are secrets and are **not** covered by the non-secret-journal acceptance.

## 7. Permissions, isolation and exposure audit

`0777` and `noperm` are not an access-control guarantee for secrets. They reflect CIFS presentation/client checking choices; server authorization still applies. chmod may be ineffective or permissions synthesized when Unix extensions are unavailable; it cannot make this mount private by assertion. [mount.cifs permission semantics](https://man7.org/linux/man-pages/man8/mount.cifs.8.html).

Observed account security: encrypted HTTPS management/file configuration minimum TLS1_2, anonymous blobs disabled, shared-key enabled, public network enabled. This does **not** establish who has account-key/listKeys, SMB/data-plane access, inherited RBAC or administrative access to the persisted HOME image. Those identities/effective data-plane rights were not enumerated in this task, and no isolation claim was made from a restrictive-looking Unix owner field.

Risk classification:

- Synthetic non-secret journals: appropriate persistence use, with remaining concurrency/robustness verification explicitly pending.
- Secrets/private signing or wrapping keys: **BLOCKED for this mount as currently reviewed**; storage persistence, transport encryption and encryption at rest do not prove authorization/isolation. Do not place real transfer keys here based only on chmod.
- Persistent HOME image may have different local Linux permission semantics; its mount, ownership, mode behavior, cross-session key handling and storage-administrator threat model require separate review before private material. Do not move files or create keys in HOME during this task.
- Quota 84% used leaves limited headroom; monitor and bound journal/artifact sizes. Do not remove the roughly 5-GiB HOME image or unknown files to free space. No quota/tier/network/RBAC/key changes made.
- Azure Files can bill transactions and used/retained storage; no current bill was queried. Prior retail estimate is in [price evidence](UNINET_CLOUD_SHELL_STORAGE_RETAIL_PRICES_20261127.json); it is not a spending cap or observed invoice. This run only issued reads and no new synthetic storage writes.

## 8. Changes and preservation

Remote synthetic directory changes: **NONE**. Confirmed `final-verification-*` directory list empty. Stop occurred before mkdir/file open for writing, locks, PREPARED journal, helper processes, rename or cleanup. Existing user files/journal/locks were neither opened for writing nor deleted. The helper code was sent as a compressed non-secret command and executed in memory; it was not uploaded as a file elsewhere in Cloud Shell. Shell history may retain this non-secret command; no credentials were included.

Local repository deliverables: this report and the synthetic verification helper (including local parser correction). No application/configuration source changed. Existing operation artifacts, old Cloudinary journal and Gemini bundles remain untouched.

Azure activity in this task: subscription/account/share metadata GETs and Portal reconnect only. No resource create/delete/update, key/secret listing, Gemini call/key transfer, PATCH, reset/remount, production DB/EF work, GitHub Sync or contribution operation. No production mutation is claimed or inferred from tests.

## 9. Independent readiness decisions

```text
CLOUD_SHELL_MOUNT_READY=YES
CROSS_SESSION_FILE_PERSISTENCE=PASS
CROSS_SESSION_LOCKING=NOT_TESTED
SYNTHETIC_CRASH_RECOVERY=NOT_TESTED
JOURNAL_CONCURRENCY_SAFETY=NOT_TESTED
STORAGE_PERMISSION_SAFETY=BLOCKED_FOR_SECRETS
CLOUD_SHELL_PERSISTENCE_READY=YES
PRODUCTION_JOURNAL_READY=NO
GEMINI_SECRET_TRANSFER_READY=NO
```

Scope of YES/PASS: mount identity directly verified now; cross-session file/journal persistence from the user's explicit prior successful observations, **not independently repeated in this attempt**. CLOUD_SHELL_PERSISTENCE_READY means basic non-secret file persistence only. It does not override NOT_TESTED locking/robustness or imply protected key storage is safe. New crash-recovery simulation and journal-concurrency acceptance remain incomplete because of the observed preflight STOP.

## 10. Next step

Resume only the verification helper after review of the confirmed parser fix, with a fresh identity/space/lock preflight. Perform the still-missing synthetic write/termination/recovery/rename/corruption tests in a new owned child directory; no mutation outside the approved test root and no replay of an uncertain existing test. If two actual Cloud Shell clients cannot be established without resetting/remounting, leave that item NOT_TESTED and document the operational restriction.

Before Production journal use: complete the relevant robustness/concurrency evidence; validate journal schema/atomic intent and uncertain-outcome reconciliation; establish effective access isolation and bounded retention/capacity; distinguish locks from resource-side concurrency. Before Gemini transfer: separately approve secure key/envelope storage with demonstrated protection, fresh ARM readiness and the reviewed transport. Do not continue Gemini in this verification task.
