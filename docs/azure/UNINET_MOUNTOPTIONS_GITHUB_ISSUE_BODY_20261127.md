### This issue is a: (mark with an x)
- [ ] bug report -> please search issues before submitting
- [x] documentation issue or request
- [ ] regression (a behavior that used to work and stopped in a new release)

### Issue description

I am trying to understand the supported configuration for classic Azure Files SMB mounts in **Azure Container Apps Jobs**, rather than regular Container Apps.

A synthetic manual Job creation request using API version2024-03-01 was rejected with HTTP400 and error code:

```text
ContainerAppVolumeMountOptionsNotSupported
```

The field is `properties.template.volumes[].mountOptions`. The existing environment reports Succeeded with workloadProfiles null, consistent with a legacy Consumption-only environment. The Job currently does not exist and no executions were started. This is a synthetic test, not a service-outage report.

Sanitized configuration summary (not a deployable template):

```json
{
  "resourceType": "Microsoft.App/jobs",
  "apiVersion": "2024-03-01",
  "region": "southeastasia",
  "triggerType": "Manual",
  "replicaTimeout": 120,
  "replicaRetryLimit": 0,
  "parallelism": 1,
  "replicaCompletionCount": 1,
  "resources": {"cpu": 0.5, "memory": "1Gi"},
  "storage": {
    "storageType": "AzureFile",
    "protocol": "SMB",
    "accountKind": "StorageV2",
    "sku": "Standard_LRS",
    "shareTier": "Hot",
    "shareQuotaGiB": 1,
    "accessMode": "ReadWrite"
  },
  "mountOptions": "uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1"
}
```

The required behavior is an actual CIFS mount for a non-root process with UID/GID1654:1654, private directories0700 and files0600, and persistent synthetic state across two independent executions. We are not looking to remove permission checks or run the workload as root simply to make deployment succeed.

The [Jobs2024-03-01 schema](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/Jobs.json) references JobTemplate and Volume in [CommonDefinitions](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/CommonDefinitions.json), which exposes mountOptions for AzureFile. The [storage mounts guide](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts) describes mountOptions, but I have not found a precise support matrix for Jobs with this environment type.

Could the product team clarify:

1. Is mountOptions supported for Jobs as well as regular Container Apps on this API version? If not, is the shared schema broader than the Job implementation?
2. Does this error depend on Consumption-only versus Workload profiles environments, region/provider availability, feature registration, or the individual option values?
3. Which listed options are supported/reserved/disallowed for SMB Jobs? Is the field rejected as a whole, or is one option triggering the error?
4. Is there a supported configuration preserving UID/GID and private0700/0600 modes on the existing environment type?
5. Would a Workload profiles v2 environment with only the Consumption profile support the **same Job and options** in this region? Please distinguish confirmed support from a suggestion to try a new environment.
6. Please provide an official reference or minimal sanitized supported example, including the required API version and environment type.

I have not retried the request or changed the option string to probe support. Any new deployment would be planned separately after the support boundary is clear. Please do not request credentials or key material in a public reply; any account-specific investigation would require a private authenticated support channel.
