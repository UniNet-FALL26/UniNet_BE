# Dedicated persistent Cloud Shell storage — approval proposal

## Outcome

**No eligible existing dedicated storage found in the approved subscription. Propose a NEW account and share, pending explicit approval.** No provision, mount, Cloud Shell settings reset, transfer init, credential transfer or PATCH occurred. Windows Coordinator development is stopped; it is not required for the preferred official persistence path.

## 1. Read-only evidence

Agent used the shared Portal's existing Cloud Shell. It had disconnected; reconnecting the shell did not reset user settings or restart Backend. Filtered Azure CLI/ARM metadata reads returned:

| Read | Actual result |
|---|---|
| Subscription | `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, Azure for Students, Enabled |
| Storage account list in that subscription | Exactly `stuninetdp395259d2`, RG `rg-uninet-student`, southeastasia, StorageV2, Standard_LRS |
| Share ARM metadata list | Exactly `github-keyring`, SMB, Hot, quota 1 GiB |
| Microsoft.Storage registration | Registered |
| Storage regional quota | Southeast Asia StorageAccounts currentValue 1, limit 250 |
| Subscription policy assignment | `sys.regionrestriction`, enforcement Default; Allowed locations includes japanwest, centralindia, japaneast, koreacentral, **southeastasia** |
| RG effective management permissions GET | An entry with actions `*`, notActions `[]`; no RBAC modifications |
| Existing Cloud Shell | Ephemeral banner; previously verified HOME overlay and no clouddrive |

**Excluded:** the entire `stuninetdp395259d2` account and `github-keyring` share. Their Data Protection purpose disqualifies reuse, even if no production key was transferred. Only ARM share metadata was read; no share file, storage key/listKeys, DP backup/key XML or ciphertext was accessed.

The subscription-wide list returned one account. No other subscription was searched. This is absence of a suitable resource **within the approved scope**, not a claim about the whole tenant. An existing account's technical compatibility does not grant permission to reuse it.

Local Windows CLI also returned an unrelated `ResourceGroupNotFound` during its account-list attempt; that response was not accepted as inventory/absence evidence. Successful Cloud Shell observations above are the source of truth for this report.

Quota and observed policy/management permissions support preparation, not a guarantee a future PUT succeeds. Inherited deny assignments, future policy changes, provider capacity, data-plane privileges and remaining student credit were not fully established. No trial resource was created to test permission. New account name availability is **not checked/reserved**; check before approved creation and stop if unavailable rather than silently choose another name.

## 2. Official support and separation

Microsoft supports choosing existing or new Azure Files storage for Cloud Shell, with a persisted HOME disk image and clouddrive. Southeast Asia is a supported primary region. HOME persistence must be configured; an ephemeral HOME or symlink is not sufficient. [Microsoft persistence documentation](https://learn.microsoft.com/en-us/azure/cloud-shell/persisting-shell-storage).

Use a single-user dedicated account/share. Microsoft recommends separation and documents a default 6-GiB quota and a 5-GiB per-user image. [Microsoft single-user/quota guidance](https://learn.microsoft.com/en-us/azure/cloud-shell/security/how-to-support-multiple-users). Do not copy multi-user role assignments blindly; effective account/data-plane permissions must be verified for this one user at mount time, and any new assignment requires separate approval.

The 1-GiB DP share is both excluded by purpose and unsuitable for the documented HOME image capacity. No ACA environment storage registration, production volume or production mount is involved in Cloud Shell persistence. The ACA Jobs mountOptions limitation is not evidence against this separate officially supported Cloud Shell mechanism.

## 3. Exact proposed configuration — NOT CREATED

| Setting | Proposed value |
|---|---|
| Subscription | Same approved Azure for Students subscription |
| Resource group | Existing `rg-uninet-student`; no new RG needed |
| Storage account | **`stuninetcs395259d2`** (new, availability pending) |
| Region | **southeastasia** |
| Kind / performance / redundancy | **StorageV2 / Standard / Standard_LRS** |
| Share | **`uninet-cloudshell`**, one user only |
| Protocol / billing / tier | Classic Azure Files **SMB / HDD pay-as-you-go / Hot** |
| Share quota | **6 GiB**, hard capacity limit proposal, no automatic increase |
| Secure transfer / minimum TLS | Enabled / TLS1_2 |
| Anonymous blob access | Disabled |
| Shared-key access | Enabled for the reviewed standard Cloud Shell mount path; no keys printed/exported |
| Network | Authenticated public endpoint, no anonymous file access; no private endpoint/VNet/relay resources |
| HNS / SFTP / NFS / public website | Disabled/not configured |
| Optional services | No Azure Backup policy, vault, Defender paid plan, geo replication, diagnostic workspace or provisioned Premium/v2 capacity enabled by this proposal |
| Tags | `ms-resource-usage=azure-cloud-shell`, `purpose=uninet-operator-cloudshell` |

Standard_LRS/StorageV2 avoids premium provisioned capacity. Pay-as-you-go Classic is intentional for this small use case; if Portal/provider requires another billing model or automatic larger quota, stop for review. Do not accept a wizard's unspecified autogenerated account or region. Mandatory/default retention or soft-delete settings must be read back and their cost disclosed before creation, not silently changed account-wide afterward.

Public network reachability is required by the standard managed shell path in this proposal; authentication is still mandatory. This account may persist Azure CLI session files and transport private keys; restrict management access to trusted operators. No broad RBAC grant or credentials-in-template is included.

## 4. Cost estimate — actual regional retail meters

Public [Azure Retail Prices API](https://prices.azure.com/api/retail/prices) was queried for `Storage`, `southeastasia`, Consumption, Files, Hot LRS. Six meters returned, no further page. Sanitized public evidence is in [regional retail prices](UNINET_CLOUD_SHELL_STORAGE_RETAIL_PRICES_20261127.json).

| Meter | USD retail unit price |
|---|---:|
| Hot LRS Data Stored | $0.0276 per GB/month (API unit label) |
| LRS Metadata | $0.0286 per GB/month |
| Hot read operations | $0.0052 / 10,000 |
| Hot other operations | $0.0052 / 10,000 |
| Hot write operations | $0.065 / 10,000 |
| Hot list operations | $0.065 / 10,000 |

For a conservative **6 billing-unit** used-data scenario: $0.1656/month data component; 5 units is $0.138. Quota is not a provisioned-capacity bill or monthly spend cap. Match GB/GiB billing interpretation in the final calculator; these are explicitly arithmetic scenarios using the API unit, not a guaranteed invoice.

Illustrative light use: 6 units stored + 10,000 each read/other/write/list = **$0.306/month**, plus metadata, retained/deleted data, tax/FX and any applicable transfer. Cloud Shell image activity can generate more transactions than journal writes alone, so usage may exceed this example. A **$1/month planning allowance** is reasonable only as a small-use planning assumption, not an enforced cap or student-credit guarantee. No paid budget/alert resource is created by this task.

Cloud Shell host compute is free; Azure Files usage is billed. [Cloud Shell overview/pricing](https://learn.microsoft.com/en-us/azure/cloud-shell/overview), [Azure Files pricing](https://azure.microsoft.com/en-us/pricing/details/storage/files/). Verify final offer-specific price/credit in Portal before approval execution. Do not use Blob, Premium or provisioned-v2 prices for this estimate.

## 5. Setup procedure — after explicit resource/mount approval

1. Fresh-check target, exact name availability, policy/quota/permissions and no in-progress conflicting deployment. Create only the approved account and its share with the settings above, preferably reviewed resource JSON to control quota. Read back actual SKU/region/security/billing/tier/quota and provisioning state; deployment success alone is insufficient.
2. Preserve any wanted non-secret ephemeral session files before changing Cloud Shell preferences. Do not export auth tokens, entire HOME or production keys. No Gemini transfer state has been initialized in this preparation.
3. In **Cloud Shell Settings → Reset User Settings**, reset the ephemeral/persistence preference, then choose Bash and **Mount storage account**, correct subscription, **Select existing storage account**, exact new account/share. Microsoft explicitly describes Reset User Settings for returning from ephemeral to persistent. [Official steps](https://learn.microsoft.com/en-us/azure/cloud-shell/persisting-shell-storage), [existing-storage selection](https://learn.microsoft.com/en-us/azure/cloud-shell/get-started/existing-storage).
4. Reset affects the user's Cloud Shell preferences/session selection; expect reconnection and possible loss of ephemeral files/processes. It is not a Backend restart, subscription reset or database operation. It is a separate approved action; do not do it now. Cancel if the wizard proposes creating unspecified resources or the DP account/share.
5. Confirm HOME now uses the configured persistent image and clouddrive maps to the **new exact account/share**. Inspect mount metadata and Cloud Shell storage configuration, not just directory existence. Do not manually symlink or map the Gemini state into the DP share.
6. Complete the synthetic persistence gate below. Only then resume Phase A transfer/key creation under the existing separate authorization; Phase B PATCH approval still separate. If a changed adapter/bundle is required, review it before transfer.

No reset, mount, resource write or new shell storage provisioning has occurred in this task. Reconnecting an already configured ephemeral shell for reads did not change its storage preferences.

## 6. Minimal Gemini adapter changes required

Reviewed [Cloud Shell adapter](../../scripts/azure/cloud-shell-gemini-write.py) and [crypto/journal core](../../scripts/azure/gemini_secure_stage.py). Keep the fixed state path `~/.uninet-gemini-stage-20261127r1` within the persistent **HOME disk image**, not direct clouddrive SMB where file modes may differ. Preserve exact secret name, target, one-attempt policy, root-only sealing and old Cloudinary history.

Existing strengths: `initialize` refuses existing state, directory 0700, files 0600, exclusive creation/no-follow where available, owner/type checks, file+parent fsync for event files, permanent operation lock, no replay and read-only inspect. Existing encrypted envelope binds request/session operation and independent hash/fingerprint. None is evidence that the underlying storage is persistent.

Required small source change before live use (proposed, not implemented here):

- Fail init/execute unless approved storage identity and HOME mount topology are established and a **cross-session synthetic persistence receipt** matches the same home image/share. Reject overlay/tmpfs/symlink ancestors and the DP account/share. A stale file alone cannot establish current mount identity; recheck topology/storage identity each run.
- Flush the new state directory's **parent** after `mkdir`, not only parents of subsequent files, and validate all state ancestors; make crash/fsync failures explicit STOPs. Do not broaden permissions if this filesystem refuses modes/fsync.
- Require secure owner/mode validation of operation lock/events and preservation key before inspection; handle missing/partial baseline as prewrite vs uncertain history without auto-init.
- Use a small separate synthetic storage-probe namespace for receipts; do not create real Gemini transfer state to test persistence. Keep old no-replay state and existing bundles immutable; issue a reviewed versioned bundle if source changes.

No Windows Coordinator source was extended. No Gemini adapter source or original bundle was changed by this preparation; report-only review avoids claiming a modified transport has been approved or live-tested.

## 7. Persistence and journal recovery acceptance plan

All steps below use **synthetic random bytes/keys only**, after storage/mount approval:

**Session A**

1. Record approved storage identity, mount source/filesystem, HOME inode/device information and Cloud Shell process/session identifier (safe metadata only).
2. In a distinct fixed probe directory under HOME, create 0700 directory and 0600 files using no-follow/exclusive semantics. Write random synthetic marker and append-only mock events/lock; flush file, directory and directory-parent; reopen and verify byte-for-byte. Hash synthetic bytes only.
3. Verify modes/ownership, symlink rejection and available capacity. Simulate a failure before mock submission; ensure STOP and lock retention.

**New Session B**

4. End/reconnect only **Cloud Shell**, with prior approval. Establish a new shell process/session. Confirm exact same approved storage image/share and read existing probe bytes/events/lock. No file creation or repair if missing. Require previous synthetic hashes and restrictive modes unchanged.
5. Run inspect against the old synthetic state; no second mock submit permitted. Test a synthetic uncertain operation checkpoint with prewrite old-secret HMAC and envelope material; restore, inspect and verify without editing history. No real Azure PATCH, Gemini key or old production secret is involved.
6. Test negative paths locally: missing mount, wrong share, changed receipt, unexpected symlink, partial journal, disk full/write/fsync denial, missing recovery material. Refuse init/execute; preserve surviving artifacts. Never remove lock to get a PASS.

A normal new-session test demonstrates cross-session persistence, **not a guarantee against all storage outages, unsynced abrupt loss or malicious deletion**. Actual crash durability remains bounded by Cloud Shell's image synchronization/Azure Files behavior. Any later uncertain PATCH must use ARM reconciliation and no replay even if local state is lost; persistent storage is not Azure exactly-once semantics.

After the gate passes, rerun actual Cloud Shell synthetic adapter tests, trusted ARM preflight, Windows locks/original journal checks, then create transfer keys and root-derived encrypted envelope. No local secret from E2E may replace root input. Do not assume the earlier 25 Windows fixtures or user-reported preflight proves the new mount ready.

## 8. Exact approval requested and unresolved points

Approval proposal:

- Create **one** dedicated `stuninetcs395259d2` StorageV2/Standard_LRS account in existing RG and Southeast Asia; create **one** Classic SMB Hot pay-as-you-go share `uninet-cloudshell`, quota **6 GiB**.
- Configure only Cloud Shell user storage preferences (Reset User Settings → exact existing account/share selection), plus synthetic persistence tests across a new Cloud Shell session.
- No Backend/ACA template/env/traffic/scale changes, DP use, Gemini transfer state, secret transfer or PATCH as part of this resource approval.

Pending before creation: name availability, offer-specific final cost/credit, deny/policy validation at deployment and any data-plane/mount permission gap. Management actions `*` does not by itself prove SMB mount or data-plane authorization. If a new role assignment/region/tier/quota/service is required, STOP and present exact change. No quota increase/privilege expansion was requested or performed.

**READY FOR DEDICATED STORAGE APPROVAL**, with these fresh preconditions. Not ready for Gemini PATCH; durable mount and cross-session evidence do not exist yet.
