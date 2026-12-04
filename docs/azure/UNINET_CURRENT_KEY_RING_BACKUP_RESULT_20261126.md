# UniNet — Approved current Data Protection ring backup result

**CURRENT KEY RING BACKUP — VERIFIED.** Only the explicitly approved backup was executed. No deployment, secret staging, storage provisioning/mount or database operation followed.

## Result

| Item | Result |
|---|---|
| Subscription | 395259d2-88e2-44e1-8d0e-4d0c4973fde7 |
| Resource group / app | rg-uninet-student / uninet-backend-api |
| Revision backed up | uninet-backend-api--0000003 |
| Key files / revocation files | **1 / 0** |
| Backup encryption | **PASS — Windows CurrentUser DPAPI** |
| Protected local backup | **PASS — outside repository; CurrentUser/SYSTEM only** |
| Directory / encrypted-file ACL verification | **PASS** |
| Byte restoration in memory | **PASS** |
| Key material/token exposed in chat/logs/report | **NO** |
| Azure configuration/resource writes | **NONE** |
| Container restart | **NONE** |
| Production record queries/modifications in this task | **NONE / NONE** |
| Historical Assessor keys | **NOT_FOUND in previously inspected sources; not re-searched in this backup-only task** |
| Restart-safety proof | **Not established; not created** |

## Preflight and execution

Reviewed [runtime probe](../../scripts/azure/probe-runtime-keyring.ps1), [fixed exporter](../../scripts/azure/export-runtime-keyring.sh), [protected receiver](../../scripts/azure/key-backup-envelope.ps1), and the [approved scope](./RUNTIME_KEY_BACKUP_APPROVAL_20261126.json).

Fresh preflight confirmed current/latest revision equal, provisioning Succeeded, active Healthy revision, one ready replica and UID 1654. Metadata confirmed exactly one regular key file and zero revocation files at the approved ring path. No modifying operation was found in app activity over the preceding 20 minutes; no nonterminal modifying operation was observed. This is observation, not a distributed deployment lock.

During review, tightened the approved backup path with an exact ring-listing fingerprint (names/type/size/mtime), checked before and after capture. Unknown entries/symlinks/count drift or revision/configuration drift stop the operation. This metadata fingerprint is not a key-content disclosure. No guard was bypassed.

Backup command pinned the freshly reviewed revision and listing fingerprint, with explicit user-authorized export. Data passed over certificate-validated WSS into process memory, then directly into the DPAPI-protected archive. No plaintext key XML/archive was written to local disk or extracted. Receiver validated regular tar entries and fixed names without XML entity parsing, created a new encrypted file without overwrite, flushed it, read it back, decrypted the envelope in memory and compared every byte. The encrypted-artifact checksum and private receipt are retained beside the backup; neither secret material nor personal filesystem paths are included here.

Six synthetic receiver/approval guards passed before execution. They are separate from the actual successful backup verification and are not counted as production backup rehearsals.

## Preservation checks

After backup, the same revision and replica remained ready. Container restartCount **0**, environment entries **16**, existing secret metadata count **3**, workers-off guard PASS, health **200**. No settings, Neon/JWT/registry references, ring files, application image or database were changed by this operation.

The current ring backup does not contain the four historical key IDs previously required by six Assessor ciphertexts. No production ciphertext was decrypted or reset, and no conclusion of permanent key loss is made.

## Storage and recovery guidance

- Backup and private receipt are under the current Windows user's LocalAppData in the dedicated UniNetAzureKeyBackups folder, outside Git/public artifacts. Personal expanded paths and key IDs are intentionally omitted.
- Retain both encrypted .dpapi artifact and its receipt/checksum; do not place them in Git, public artifacts, chat, email or broadly shared folders.
- DPAPI restore requires the original Windows user profile and its protection dependencies. A copied ciphertext file alone is not machine-loss-resilient recovery escrow. Preserve the user profile; agree a separate protected portable/offline recovery mechanism before relying on this as the sole disaster-recovery copy.
- Future recovery must verify the encrypted-file checksum and ACL, unprotect only in memory under the correct user, validate archive paths, and write key files only into an explicitly approved private destination. Never pipe decrypted bytes/XML to console or overwrite the live ring to test restoration.

## Proposed next step — not executed

Review and approve durable Azure Files storage and a separate isolated persistence/restore rehearsal. Restore the preserved current ring into the approved private share, verify actual non-root UID/GID permissions, retain the same application discriminator/purpose, and verify persistence with synthetic payloads before considering production replacement. Historical keys remain a separate investigation; do not discard ciphertexts or mount an empty ring.

Storage creation, key transfer, mount changes, Backend rollout/CORS, GitHub enablement and any additional secret staging still require their own approval. **Stopped after this backup report; no Backend deployment performed.**
