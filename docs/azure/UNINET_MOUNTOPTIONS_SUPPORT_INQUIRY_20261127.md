# Authenticated Microsoft support case — ACA Jobs SMB mountOptions

Status: FINAL PREPARED CONTENT / NOT SUBMITTED. Private authenticated support case only. No permission to contact support or change resources is implied. Do not copy this file into a public issue: it contains private case routing metadata. Use the separate [public-safe inquiry](./UNINET_MOUNTOPTIONS_PUBLIC_INQUIRY_20261127.md) for public channels.

## Suggested case fields / impact

- Service: Azure Container Apps; component Jobs / Azure Files storage / deployment validation (select closest available Portal category; labels may differ).
- Issue type: Technical, only if an existing eligible support entitlement is available. Do not classify this technical product question as billing to bypass eligibility.
- Impact: a synthetic persistence rehearsal is blocked before Job creation; executions A/B not started. This is not an active Production outage. Use the lowest applicable noncritical severity offered by the existing plan; do not claim Sev A/B urgency.
- Request: configuration/support-matrix clarification and correlated rejected-operation investigation, not permission to change resources or perform a reproduction on our subscription.

## Private case routing metadata — authenticated case only

- Subscription: 395259d2-88e2-44e1-8d0e-4d0c4973fde7 (Azure for Students).
- Resource group: rg-uninet-student.
- Existing environment: uninet-env.
- Target Job name: uninet-dp-rehearsal (currently absent).
- Target resource ID: /subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.App/jobs/uninet-dp-rehearsal.
- Existing storage account/share: stuninetdp395259d2 / github-keyring.
- Environment storage definition: uninet-env / uninet-dp-smb, ReadWrite.
- Trace metadata below refers to the rejected synthetic Job PUT, not a Production deployment.

## Subject

Microsoft.App/jobs2024-03-01 rejects SMB mountOptions with ContainerAppVolumeMountOptionsNotSupported — clarify Jobs/environment/option support matrix

## Technical problem / expected versus actual

We are preparing a synthetic ASP.NET Core Data Protection persistence rehearsal using a classic Azure Files SMB mount in an existing Azure Container Apps environment. The required storage and environment registration already exist; authenticated storage-read capability checks passed. The synthetic image is immutable and contains no Production credentials or key material. The control-plane request was rejected before the planned executions.

Expected: please identify a supported Jobs configuration that applies the required non-root UID/GID and private filesystem modes, retains actual CIFS persistence, and allows separate seed/verify executions. We understand that a field's presence in the schema is not itself a guarantee that every environment or option combination is supported.

Actual: HTTP400 with error code ContainerAppVolumeMountOptionsNotSupported. Current ARM Job GET returns explicit ResourceNotFound. We have not retried PUT or started either execution. We have not weakened mount options or runtime permission checks.

## Observed failure

- Region: southeastasia.
- Existing managed environment provisioningState Succeeded, workloadProfiles null (consistent with legacy Consumption-only shape).
- Resource type Microsoft.App/jobs; PUT api-version2024-03-01.
- Manual Job; .5vCPU/1Gi; timeout120s; retry0; parallelism/completion1; no ingress.
- Storage: existing classic Azure Files SMB share, Hot, Standard_LRS StorageV2, quota1GiB. Environment storage registration ReadWrite verified. No NFS/private endpoint/custom-VNet switch requested.
- Volume: AzureFile, named environment storage; mount path /mnt/uninet/github-keyring.
- Exact mountOptions: uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1.
- Signing key is supplied as a Job secret and referenced through env secretRef; no secret value is included in this inquiry. No production credentials/data are provided to the synthetic Job.
- Control-plane HTTP400: ContainerAppVolumeMountOptionsNotSupported; rejected field mountOptions.
- Correlation ID79adc1c2-a778-478e-a73b-011731599f9d.
- Failed event IDded6dde2-5690-4ef0-9159-0bfb23410959; UTC2026-11-27T00:39:27.1638785Z.
- Current Job GET ResourceNotFound; executions A/B were not started. Existing Production app/environment is unchanged. We are not retrying PUT to probe support.

## Sanitized reproduction configuration

This is a configuration extract, not a deployable request, command or complete template. No signing secret values, bearer headers, registry credentials or storage keys are included. The mount-options string is exact; actual resource selectors are in the private case metadata above.

```json
{
  "resourceType": "Microsoft.App/jobs",
  "apiVersion": "2024-03-01",
  "region": "southeastasia",
  "environment": {
    "classification": "Consumption-only legacy; workloadProfiles null observed",
    "provisioningState": "Succeeded",
    "workloadProfiles": null
  },
  "configuration": {
    "triggerType": "Manual",
    "replicaTimeout": 120,
    "replicaRetryLimit": 0,
    "manualTriggerConfig": {"parallelism": 1, "replicaCompletionCount": 1}
  },
  "containerResources": {"cpu": 0.5, "memory": "1Gi"},
  "volume": {
    "storageType": "AzureFile",
    "mountOptions": "uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1"
  },
  "mountPath": "/mnt/uninet/github-keyring",
  "share": {"protocol": "SMB", "tier": "Hot", "quotaGiB": 1},
  "accessMode": "ReadWrite"
}
```

Please investigate the failed operation already recorded rather than asking us to retry a write merely to collect an error. If a new diagnostic execution, payload change, feature registration or access grant is essential, provide its exact scope for separate approval first. We can supply only sanitized excerpts through the authenticated case.

## Documentation discrepancy

[Jobs specification](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/Jobs.json) references JobTemplate.volumes -> Volume in [CommonDefinitions](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/CommonDefinitions.json), which exposes mountOptions as a comma-separated AzureFile string. Public storage guidance/product-team examples establish the feature for Container Apps but do not clearly document the support matrix for this exact Jobs/environment combination.

## Questions requiring a precise support answer

1. Does Jobs2024-03-01 support custom mountOptions for classic Azure Files SMB? Is the field's shared schema broader than the currently supported Job implementation?
2. Is this rejection specific to legacy Consumption-only, Jobs versus containerApps, region/provider rollout, or a feature registration? Please identify the exact validation predicate and documentation/reference for this error.
3. Which of the listed options are supported, reserved, filtered or disallowed? In particular, can UID/GID1654:1654 and directory0700/file0600 be enforced and persist across replicas? Does the error reject the field as a whole or specific tokens?
4. Would a Workload profiles v2 environment using only the Consumption profile in southeastasia support the same **Job** and exact option string? Please confirm separately from support for Container Apps. Are any different API/backend/feature settings required?
5. Is there a supported configuration on the existing environment that preserves these invariants without root, chmod0777, removing permission checks or changing SMB to Premium/NFS? If only containerApps supports this, please state that limitation explicitly and explain current/planned Job support.
6. Does this error indicate a synchronous rejection before Job creation? Can you confirm the correlated operation's durable outcome and absence of started Job executions, without requiring a retry? The local controller operation journal is unavailable; we will not fabricate/recreate it to bypass one-attempt guards.
7. If configuration/API changes are required, provide a minimal sanitized example retaining the invariants. We need a supported plan before approving any new environment, corrected PUT or A/B executions.

## Required security invariants

Non-root UID/GID1654:1654; actual CIFS mount; private0700/0600 modes; safe read/write/create/flush/readback; no symlink/path escape; synthetic Data Protection key membership and GitHub/Assessor Unprotect across two independent executions; unchanged Data Protection discriminator/purposes; signed durable receipts plus ARM execution Succeeded. No Production key transfer or Production configuration change is requested.

Do not request raw key XML, private signing keys, account keys, tokens, protected payloads or full request bodies. Subscription/resource identifiers may be supplied only in the authenticated case metadata if needed for correlation lookup. This is not approval for provider changes, feature registration, access grants, new resources or a diagnostic deployment.

## Attachment policy and decision gate

Use only the approved excerpts listed in the [case preparation / eligibility handoff](./UNINET_MOUNTOPTIONS_SUPPORT_CASE_PREPARATION_20261127.md). No full repository, environment dump, raw request body, Activity Log export or controller journal is attached. Support response will be evaluated against the A/B/C decision matrix there; a reply is not automatic authorization to execute suggested commands.
