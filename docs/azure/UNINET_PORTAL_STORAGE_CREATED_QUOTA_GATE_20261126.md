# UniNet — Portal storage provisioning result / share quota gate

**PARTIAL — Storage Account CREATED and VERIFIED. Synthetic executions NOT RUN.**

## Executed scope

Used the authenticated Azure Portal session and approved subscription `395259d2-88e2-44e1-8d0e-4d0c4973fde7`, resource group `rg-uninet-student`. Before writes, Portal showed no storage accounts and no running resource-group deployments (only an older Failed deployment from 24 November). Fresh Production metadata read passed: latest/ready 0000003, workers OFF, no volumes, health 200.

### Storage Account: PASS

- Name: `stuninetdp395259d2`.
- Portal deployment: `stuninetdp395259d2_1795709622390`.
- Correlation ID: `0cb6dcaa-b001-41e8-aad7-061e778d5b70`.
- Created approximately 23:13:59 Asia/Saigon, 26 November 2026.
- Deployment completed; resource **Provisioning state Succeeded**.
- Post-create independent ARM GET also confirmed **Succeeded**, `StorageV2`, `Standard_LRS`, `southeastasia`, `TLS1_2`, anonymous blob access false, shared-key access true.
- Secure transfer enabled, public authenticated endpoint, no private endpoint/VNet, Microsoft-managed encryption.
- Purpose tag `uninet-purpose=github-keyring`.
- Portal primary service Azure Files, HDD Standard, **pay-as-you-go** selected. Provisioned v2 default was changed before create. No Premium/GRS fallback.
- SFTP, NFS, Defender for Storage and optional soft-delete/versioning/change-feed features disabled. No additional paid resource was created.

## Share quota gate — stopped before Create

Opened **Classic file shares → New classic file share**. Selected `github-keyring`, **Hot**, **SMB**. The current wizard exposes only Basics, Backup and Review; there is **no quota input**, and final Review lists name/tier/protocol without confirming `shareQuota=1`.

The wizard also defaults Azure Backup to Enabled and proposes a new Recovery Services Vault. Disabled that option in the unsubmitted form and verified it false. No vault or backup deployment was submitted.

The user explicitly required stopping/reporting if Portal cannot select the approved quota. Therefore **did not click Create**, did not create a larger share and shrink it later, and did not substitute another billing model. Closed the form; Portal reloaded the classic-share list and confirmed **zero shares**.

This is a Portal form limitation observed in this session, **not** a demonstrated Azure Files service rejection of 1 GiB. No share-create API request was made.

### Prepared bounded alternative — not applied

[One-resource share ARM template](./DpRehearsal.share-quota1.20261126.portal.arm.json) specifies exactly:

```
Microsoft.Storage/storageAccounts/fileServices/shares
stuninetdp395259d2/default/github-keyring
apiVersion 2023-05-01
enabledProtocols SMB
accessTier Hot
shareQuota 1
```

No account update, credentials, outputs, vault, job, Production resource or other resource is in that template. Next step is to agree to use Portal custom-template deployment for this exact share because the wizard cannot express the quota. Validate in **Incremental** mode against the exact RG before submission. Stop on validation rejection or unexpected operations; no quota increase. Existing synthetic scope approval remains unchanged, but this task honored the explicit wizard quota stop condition.

## Remaining resources / rehearsal

- Share: **NOT CREATED**, confirmed empty classic-share list after closing form.
- Environment registration `uninet-dp-smb`: **NOT CREATED by this task**.
- Manual job: **NOT CREATED by this task**.
- Execution A/B: **NOT RUN / NOT RUN**.
- CIFS, UID/GID on Azure, key persistence and synthetic Unprotect: **NOT VERIFIED on Azure**.
- Pinned image unchanged: `docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e`.
- No Docker authentication, rebuild or republish.
- Prepared single-job [seed](./DpRehearsal.seed.20261126.portal.arm.json) and [verify](./DpRehearsal.verify.20261126.portal.arm.json) full ARM wrappers directly from the reviewed REST bodies. These are **local files only**, not deployed. Inner job properties/mount/guard/namespace/digest preserved; each wrapper contains one `Microsoft.App/jobs` resource.

## Final Production verification

Windows ARM reads remained intermittent; final metadata was obtained through Portal **Resource JSON**, parsed in the browser editor and limited to safe metadata:

- Latest and ready revision **uninet-backend-api--0000003**.
- Mode **Single**, **0 volumes**, all eight required worker/feature flags **false**.
- Database secret reference `neon-connection`, JWT reference `jwt-signing-key`, registry server `docker.io` / reference `dockerio-trangtanduoc`, unchanged from baseline.
- Health HTTP **200** after storage creation.
- No Production app/revision/traffic/mode/volume/CORS write; no DB operation; no key backup read/transfer; no secret-value retrieval/output.

## Files / verification

Created this report, the share-only proposed ARM template, and two job ARM wrappers; updated README continuation link. Preserved existing uncommitted files. No Backend/source/migration changes. JSON parse/structural checks and diff check are local checks only, not live rehearsal PASS. No broad test suite or Backend build was necessary for these deployment documents.

## Continuation and cleanup

Do not recreate the Storage Account or retry its completed deployment. Resume at the share quota gate. After a verified 1-GiB share: register environment storage only, deploy guarded seed job, start A once, then B only after A Succeeded with PASS checks. End both executions; prepare removal of synthetic job/access and synthetic namespace before separate production-transfer approval. Do not delete the share or current backup as cleanup. Production transfer/mount/deployment and unresolved four historical Assessor keys remain separately gated.
