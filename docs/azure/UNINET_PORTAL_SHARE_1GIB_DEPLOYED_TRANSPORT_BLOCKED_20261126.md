# UniNet — Approved 1-GiB share deployed; continuation transport-blocked

**PARTIAL / BLOCKED for remaining rehearsal.** Account and classic SMB Hot share verified. Environment storage/job/executions not created by this continuation. No Production operation was submitted.

## STORAGE

- Existing account `stuninetdp395259d2` fresh-check: Succeeded, StorageV2 / Standard_LRS / southeastasia. Not recreated.
- Scope: subscription `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, RG `rg-uninet-student`.
- Before share write: explicit ARM HTTP 404 `ShareNotFound`; deployment inventory contained only the completed account deployment and the older Failed app deployment. No running deployment returned.
- Portal loaded the exact [reviewed share template](./DpRehearsal.share-quota1.20261126.portal.arm.json). Review showed one resource, correct subscription/RG; platform final validation did not report a rejection and Create became available. Separate CLI validation attempt was transport-blocked, not a service validation rejection. No separate what-if result is claimed.
- Submitted **one** Portal Create; no write retry. Portal navigated away while processing, so reconciled durable ARM deployment state before any next action.
- Deployment **`CustomDeployment-20261126233139`**, **Succeeded**, mode **Incremental**.
- Portal share inventory after deployment: `github-keyring`, **Hot**, **1 GiB**. Share detail identified **SMB Classic file share**.
- Subsequent direct ARM GET independently confirmed actual resource properties: `enabledProtocols=SMB`, `accessTier=Hot`, `shareQuota=1`.
- The share GET returned no `provisioningState` field (null). Do not fabricate a per-share Succeeded property: deployment Succeeded plus successful actual resource GET establish the observed creation outcome.
- No Premium/provisioned-v2, quota increase, vault, backup policy, account recreation or billing-model change. No current invoice/cost-meter claim; configuration remains within the approved plan.

## ENVIRONMENT STORAGE — validation PASS, no write submitted

Fresh CLI read returned HTTP 404 `ManagedEnvironmentStorageNotFound` for `uninet-env/uninet-dp-smb`.

Environment Volume mounts blade and later custom-template editor failed to finish loading in Portal. Read-only page reloads did not resolve the frontend transport failure. Prepared [one-child-resource template](./DpRehearsal.environment-storage.20261126.portal.arm.json) with exact account/share/ReadWrite and an ARM `listKeys` expression. No account key literal, outputs or Production app resource. Azure would resolve the key server-side; this expression was never deployed, and this task did not retrieve account key values.

CLI validation of that template subsequently returned **PASS / provisioningState Succeeded** in Incremental mode. Validation is not registration or deployment.

Prepared guarded create path with deployment name `uninet-dp-envstorage-20261126-1642`. Both executions of that local guarded path stopped at the **read-only Production guard**, before reaching the create command: once Windows curl, once native CLI, both transport failures. Thus **zero environment-storage create requests** were submitted. No uncertain environment write was retried. Do not mistake the planned deployment name for an existing successful deployment.

The existing Portal Cloud Shell launched and reported an **ephemeral** session without requesting backing storage. Tried a read-only subscription check; ordinary textbox input did not yield command output, and the alternative browser keyboard execution remained unresolved. Closed the Cloud Shell panel. No deployment command, key retrieval or mutation was sent through Cloud Shell. A terminal prompt alone is not verified ARM connectivity. No new backing storage was requested/provisioned by the agent.

## REHEARSAL

- Pinned image remains `docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e`.
- No Docker authentication, build, push or image substitution.
- Environment registration: **NOT CREATED by this task**; latest successful targeted read was 404.
- Job: **NOT CREATED by this task**.
- Execution A ID/status: **none / NOT RUN**.
- Execution B ID/status: **none / NOT RUN**.
- CIFS, Azure UID/GID1654/private modes, persistence and synthetic Unprotect: **NOT VERIFIED on Azure**.
- Existing [seed wrapper](./DpRehearsal.seed.20261126.portal.arm.json) and [verify wrapper](./DpRehearsal.verify.20261126.portal.arm.json) remain unapplied.

## PRODUCTION

Fresh baseline at start of this continuation, before share deployment:

- Latest/ready `uninet-backend-api--0000003`.
- Workers-off guard PASS; volumes 0.
- The previous completed task had verified Single mode and unchanged Neon/JWT/registry references.

**Final verification limits:** final metadata reads failed TLS transport; Portal could navigate to the Production title but its content had not loaded. Therefore final revision/flags/volumes/reference equality are **not independently reverified after this share write**. Do not claim an all-fields final preservation PASS solely from the baseline. Final Production `/health` returned **200**.

Agent-submitted Production writes: **NONE**. No app template/revision/traffic/mode/CORS or GitHub setting change. No EF migration/database operation, no production backup/key access/transfer, no Neon/JWT/registry secret retrieval/change, no worker enablement. Share/environment-only templates contain no Production resource.

## Changed local files / checks

- Added environment-storage template and this result report; README updated with current state. Existing reviewed share/seed/verify payloads unchanged.
- Environment-template cloud validation PASS; successful share deployment and actual read verification are live evidence.
- No Backend code changed, so no Backend rebuild or broad tests. Local JSON structure/diff checks do not count as Azure execution PASS.
- Existing uncommitted work preserved; no commit/push.

## NEXT

1. Restore a usable ARM/Portal client/network. No additional quota/SKU approval is needed and no reason to recreate account/share or republish image exists.
2. Fresh-reconcile `uninet-env/uninet-dp-smb` and deployment `uninet-dp-envstorage-20261126-1642`, plus Production baseline and any competing operation. Only explicit durable state supports resuming writes; failed reads do not prove absence.
3. Apply the validated one-child registration through a working trusted client, with key resolved only in platform. Read back account/share/ReadWrite.
4. Validate/deploy exact seed job, read actual image/mount/command/timeout/retry configuration; execute A once. B only after A Succeeded and safe PASS logs, preserving the same synthetic namespace and mount.
5. After both executions terminate successfully, verify Production metadata/health and prepare removal of test job/access and synthetic namespace. No cleanup deletion performed now. Do not remove the share or protected current-key backup.
6. Separate approval for production key transfer/mount/revision rollout remains required. Synthetic success will not recover the four unresolved historical Assessor keys or authorize changes to their six ciphertexts.

References: [ARM deployment modes](https://learn.microsoft.com/en-us/azure/azure-resource-manager/deployment-modes), [environment storage platform contract](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/managedenvironments/storages).
