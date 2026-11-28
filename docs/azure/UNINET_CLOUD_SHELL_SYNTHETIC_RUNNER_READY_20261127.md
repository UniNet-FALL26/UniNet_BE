# UniNet — Cloud Shell synthetic job runner ready

## Current evidence

Operator reports successful environment registration from the reviewed guarded script:

```
ENVIRONMENT STORAGE PASS: uninet-dp-envstorage-20261126-1642; uninet-dp-smb; ReadWrite
PRODUCTION METADATA UNCHANGED; no job/execution/Production-key operation
```

This is operator-provided execution evidence, not a new independent live read in this preparation task. Account/share/environment provisioning will not be repeated. Fresh storage and Production verification occurs when the new runner starts in verified Cloud Shell.

## Deliverable

[Runner](../../scripts/azure/cloud-shell-run-dp-rehearsal.py), with read-only guards imported from [registration helper](../../scripts/azure/cloud-shell-register-dp-storage.py). Importing the helper does not invoke registration/main. Upload both scripts and exact [seed](./DpRehearsal.seed.20261126.portal.arm.json) / [verify](./DpRehearsal.verify.20261126.portal.arm.json) wrappers into one folder. A four-file ZIP is supplied outside the repository for convenience; no credentials, key material, backup or application configuration included.

Canonical SHA-256 fingerprints enforce unchanged reviewed templates independent of line endings:

- seed `9476c40fd2008f2bbacffbc68710e1a2191f5e9f50810414ca053178c1c64596`
- verify `0adcbfaebdab94bb842da4668e3a1e7ea5d541e51a3be986f05a67cfac677a99`

The pinned image is reused, with actual job and execution image equality required. Existing registry verification is reused; runner does not rebuild, republish or re-download image layers. No new registry authentication.

## Safety behavior

- Fresh exact subscription/RG/account configuration, SMB Hot 1-GiB share and registered storage ReadWrite validation.
- Fresh Production revision 0000003, Single mode, workers OFF, zero volumes and expected Neon/JWT/registry references. Full returned app template/config comparison kept only in RAM before writes and after execution.
- No in-progress deployment allowed. Named synthetic deployments reconciled; no automatic redeployment over a previous outcome.
- Only one `Microsoft.App/jobs` resource per template, Incremental. Validation before create/update; actual job configuration read back afterward. No production credentials/environment/init containers/identity/ingress/schedule allowed.
- Job absent: create reviewed seed configuration. Existing job: accept only exact seed configuration, Succeeded provisioning, zero executions. Any prior execution or changed job stops before start.
- Before each mutation, a private receipt records intent. Each mutation command invoked once by the script. Unknown outcome stops; no write/start retry loop.
- Start uses **no partial template override**: the complete job has been deployed/read back first, preserving mounts. Execution ID must come from start response and match exact job resource scope. A response without usable ID stops for reconciliation.
- Execution ID/status stored immediately; monitor bounded at 300 seconds per execution, replica timeout 120/retry 0. Script does not force Complete, silently stop/retry or recreate the job.
- Require terminal Succeeded **and** safe logs PASS for A before deploying verify config or starting B. B must have a different execution ID. Unexpected additional executions stop progression.
- Read-only Log Analytics query authorization checked before writes using existing environment workspace; no extension auto-install or logging resource creation. Queries are restricted to exact synthetic job and execution/pod prefix. Raw log text is neither printed nor persisted. Ingestion wait is bounded at 180 seconds plus bounded request durations. Missing logs means NOT VERIFIED, never synthetic PASS.
- Runtime PASS log verifies CIFS, UID/GID/private modes, read/write/create. Verify executable additionally checks key filenames, GitHub/Assessor synthetic Unprotect and rejects wrong purpose/application. API execution DTO lacks mount fields, so no fabricated execution mount readback claim.
- Production health 200 required at final success. Failure path attempts final metadata/health read; inability is reported NOT VERIFIED. No Production writes in any path.

## Upload and run

Upload the provided ZIP via Cloud Shell's Upload file action. In **Bash**:

```bash
mkdir -p "$HOME/uninet-dp-rehearsal"
python3 -m zipfile -e "$HOME/cloud-shell-dp-rehearsal-20261127.zip" "$HOME/uninet-dp-rehearsal"
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-run-dp-rehearsal.py"
```

Run once. Keep terminal open; commands may wait for job completion and log ingestion. Do not delete the receipt or extract into a new folder to bypass a stopped attempt. No automatic resume is implemented.

On STOP/timeout/interruption, use only:

```bash
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-run-dp-rehearsal.py" --inspect
```

Inspect is read-only, reports existing receipt and execution IDs/statuses, and never starts/redeploys anything. Send safe PASS/STOP and inspect output for recovery planning. Do not send credentials/log dumps. Receipt may remain at INTENT after an uncertain outcome, intentionally requiring durable reconciliation. Cloud Shell is ephemeral: download `uninet-dp-rehearsal.receipt.json` before ending the session; keep execution/deployment IDs even if session storage disappears.

## Checks completed locally

[Offline fixture tests](../../scripts/azure/test_cloud_shell_dp_rehearsal.py): **12 PASS / 0 FAIL**. Tests cover exact templates/readback, template tampering, wrong project/scope/digest/mount/credentials/trigger/retry, safe logs, one-attempt timeout, duplicate execution history, accepted-ID persistence on failure, unusable start response, existing receipt refusal, seed-failure gating, successful A-before-B ordering, Production drift and pagination bounds.

Fixture PASS stdout is generated by mocks and is **not Azure rehearsal evidence**. Syntax, reviewed-template fingerprint checks and diff checks PASS. No job deployed or execution started from this local preparation task. Backend build/migrations/database tests not required for standalone deployment tooling; not run.

## Expected handoff after Cloud Shell execution

Collect safe output: environment VERIFIED, actual job readback VERIFIED, A ID/Succeeded/safe checks PASS, B distinct ID/Succeeded/safe checks PASS, overall persistence PASS, Production comparison unchanged/health 200. Anything missing remains incomplete; do not claim the final target based on local fixtures.

No cleanup is automated. After both executions end, prepare removal of synthetic job/access and only the approved synthetic namespace. Do not delete share/account/key backup. Separate approval and fresh compatibility/rollback gates remain required for production key transfer, mount/revision/CORS rollout. Four historical Assessor key IDs remain unresolved; synthetic success does not repair those ciphertexts.

References: [job logs and explicit execution selection](https://learn.microsoft.com/en-us/cli/azure/containerapp/job/logs), [Log Analytics job execution filtering](https://learn.microsoft.com/en-us/azure/container-apps/jobs-get-started-cli), [official 2024-03-01 REST schema](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/Jobs.json).
