# Approved dedicated Cloud Shell storage execution

## Scope and preflight

User approved only dedicated account/share provisioning, Cloud Shell persistence setup and synthetic cross-session journal tests. No Gemini state/secret/PATCH or production Backend/DP operation.

Fresh preflight in the shared Cloud Shell:

- Name `stuninetcs395259d2`: nameAvailable true.
- Subscription `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, Azure for Students, Enabled.
- StorageAccounts southeastasia current 1 / limit 250; Microsoft.Storage Registered.
- Observed enforced subscription allowed-location policy includes southeastasia.
- Effective RG management permissions contain `*` with empty notActions.
- Retail prices re-read: Hot LRS stored 0.0276 USD/GB-month; read/other 0.0052 per 10K; write/list 0.065 per 10K; metadata 0.0286 USD/GB-month, matching approved estimate.

## Operation intent (written before resource creation)

One account PUT to:
`/subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.Storage/storageAccounts/stuninetcs395259d2`

Exact approved scope: StorageV2 Standard_LRS southeastasia, secure transfer, TLS1_2, shared-key allowed, public authenticated endpoint, anonymous blobs disabled. No DP account operation, optional paid service, RBAC change or Backend mutation. No automatic write retry or automatic deletion.

Execution and readback pending. This intent is not proof of successful provisioning or persistence readiness.

## Actual result: STOP after account PUT; read-only reconciliation

One account PUT was submitted using Python urllib with validated TLS, bearer token captured in RAM from Azure CLI, redirect rejection and **no retry loop**. No account keys/token values were printed. A preliminary browser typing action timed out before Enter; it was cancelled with Ctrl-C, not submitted. The subsequent completed command dispatched exactly one PUT.

The response parser raised `JSONDecodeError` while reading the successful HTTP response stream. Original HTTP status/body were not retained by that handler; an empty asynchronous response is plausible but **not confirmed**. Do not label the account creation failed or automatically repeat it. Per the user's explicit stop-on-error instruction, no further mutations followed.

Read-only ARM-backed `az storage account show` resolved the durable outcome:

| Property | Actual |
|---|---|
| Account | stuninetcs395259d2 |
| Resource ID | `/subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.Storage/storageAccounts/stuninetcs395259d2` |
| provisioningState | **Succeeded** |
| location / kind / sku | southeastasia / StorageV2 / Standard_LRS |
| supportsHttpsTrafficOnly | true (CLI property enableHttpsTrafficOnly) |
| minimumTlsVersion | TLS1_2 |
| allowBlobPublicAccess | false |
| allowSharedKeyAccess | true |
| publicNetworkAccess | Enabled |
| network defaultAction / bypass | Allow / None |
| ipRules / virtualNetworkRules | empty |
| isHnsEnabled / isSftpEnabled | false / false |
| isNfsV3Enabled | null on readback (not enabled); false was explicitly submitted |

Account **CREATED_AND_ARM_VERIFIED**; client command did not complete cleanly. Preserve this distinction. No automatic delete, account retry, alternative resource, SKU/region/quota change or RBAC change.

## Remaining stages

- Share `uninet-cloudshell` 6 GiB: creation **NOT ATTEMPTED**; read-only ARM-backed share listing returned `[]`, confirming no shares currently present in the new account.
- Cloud Shell Reset User Settings: NOT RUN.
- Persistent mount/HOME/storage identity checks: NOT RUN.
- Session A/B synthetic file/lock/permissions/recovery tests: NOT RUN.
- `CLOUD_SHELL_PERSISTENCE_READY`: **NO**.
- Gemini transfer init/API key/envelope/PATCH: NOT RUN.
- Production Backend/DP account/share: no access or mutation by this execution. No claim of freshly verified Backend health/runtime from a storage-account GET.

Next resume must reuse this exact verified account, never create it again. Recheck actual account/share state and then continue the already specified share/mount/test scope only after the user reviews this STOP. Any helper used next must handle valid empty/non-JSON write responses as unverified until GET, record HTTP status safely, and never retry a write on a parsing exception. No current locks/journals need deletion to continue; the account creation intent remains evidence.
