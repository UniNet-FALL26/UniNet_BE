# Environment storage resume — client gate BLOCKED

26 November 2026, continuation after the verified 1-GiB share deployment.

## Connectivity

Windows Azure CLI RG read succeeded once; subsequent scoped Windows curl/CLI reads still alternated success and TLS reset. No reliable local ARM client established; root cause unresolved. No transport helper, TLS validation, firewall or proxy change.

Reopened existing Azure Portal Cloud Shell. It reported an ephemeral session and a prompt without requiring backing-storage provisioning. Browser terminal textbox submission of a read-only echo produced only another prompt, without the expected marker; alternative keyboard probe did not complete. A prompt is not proof that a command executed. Closed the panel, submitted no deployment through Cloud Shell, and did not create backing storage. No authenticated command output from Cloud Shell was accepted as evidence.

## Fresh reconciliation results

- Subscription `395259d2-88e2-44e1-8d0e-4d0c4973fde7`: Enabled; RG read `rg-uninet-student` succeeded.
- Account GET this turn: transport failed, so account configuration not freshly reverified; prior Succeeded evidence retained, not replaced with an absence claim.
- Actual share GET: **SMB / Hot / quota 1**.
- Planned deployment `uninet-dp-envstorage-20261126-1642`: explicit **HTTP 404 DeploymentNotFound**.
- Environment storage `uninet-env/uninet-dp-smb`: final targeted native CLI read explicitly **HTTP 404 ManagedEnvironmentStorageNotFound**.
- Competing deployment inventory: transport unavailable; cannot confirm none active in this continuation.

No registration/job/start write attempted. Existing validated [environment storage template](./DpRehearsal.environment-storage.20261126.portal.arm.json), [seed wrapper](./DpRehearsal.seed.20261126.portal.arm.json) and [verify wrapper](./DpRehearsal.verify.20261126.portal.arm.json) unchanged. Account/share not recreated; image not rebuilt/published.

## Production

Fresh successful metadata GET during this task: latest/ready `uninet-backend-api--0000003`, Single mode, workers-off guard PASS, volumes 0. Neon/JWT references `neon-connection` / `jwt-signing-key`, registry `docker.io` / `dockerio-trangtanduoc` match recorded baseline. Final health HTTP **200**. No metadata write occurred after that read; no claim of continuous external drift monitoring.

Production configuration writes NONE; key backup read/transfer NO; database/ciphertext operations NONE; no migrations, CORS/revision/traffic changes, worker enablement, secrets retrieval or credentials change.

## Rehearsal

- Environment registration: absent at final explicit 404; not deployed.
- Job: not created by this task; existing job absence not freshly checked.
- A/B: **NOT RUN**, no execution IDs.
- CIFS, Linux UID/GID/private modes, persistence/Unprotect: **NOT VERIFIED on Azure**.
- Pinned image unchanged: `docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e`.

## Required next action

Need a client whose read-only commands return actual output. On the user's normal browser, open existing Cloud Shell and run `echo UNINET_CLIENT_PROBE`, then `az account show --query id -o tsv`. Expected marker plus approved subscription must appear. No password/token/key is needed in chat. If browser automation cannot deliver input but operator input works, use that verified terminal for the exact reviewed deployment; otherwise switch to an existing trusted working network/client. Do not create new backing storage or relax TLS.

Before writes, repeat only missing fresh gates (account, competing deployments, exact registration/deployment state, Production guard), validate scoped Incremental template, register/read back storage, then deploy/run seed once and verify only after seed Succeeded. Existing approval persists; no new SKU/quota/cost decision needed.

No synthetic job/namespace cleanup performed because executions did not run. After eventual A/B PASS, terminate test executions and prepare test-job/access/namespace cleanup before a separately approved production transfer. Do not delete the share or backup. Historical Assessor key compatibility remains unresolved.
