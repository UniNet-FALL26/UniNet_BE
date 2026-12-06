# UniNet — Approved synthetic Azure persistence rehearsal execution

**PARTIAL — BLOCKED BY LOCAL DOCKER HUB AUTHENTICATION.** Microsoft.Storage registration completed. No Storage Account/share/environment mount/job exists at final read. No production key was opened/exported/transferred, no database operation, no production app/revision/traffic/mode/CORS or secret change.

## STORAGE

Fresh verified scope: subscription 395259d2-88e2-44e1-8d0e-4d0c4973fde7 / rg-uninet-student / southeastasia. Existing production app was Succeeded/latest=healthy 0000003. Token had MFA and strong-auth claims; inherited policy names matched prior review and SEA remained allowed.

| Item | Durable result |
|---|---|
| Microsoft.Storage | **Registered**, approved register POST HTTP 200 initially Registering, subsequent read Registered |
| Account name stuninetdp395259d2 | Availability **true**, after registration |
| SKU/region | One matching StorageV2/Standard_LRS SEA SKU, no non-null restrictions returned |
| Account quota | **0 / 250** in SEA |
| Hot LRS retail rates | Matched all six approved meters |
| Storage Account | **Not found in final resource inventory** |
| Classic share github-keyring | **Not created/verified**, parent account absent |
| Environment storage uninet-dp-smb | **Absent** in final environment storage list |
| Test job uninet-dp-rehearsal | **Absent** in final resource inventory |

Account/share provisioning invocation stopped on an ARM **read** connection/TLS failure. No blind Apply retry was performed. Durable state was read afterward; account and job were absent, and the final environment-storage list was empty for the approved name. A separate direct account GET also encountered TLS reset; it was not treated as evidence of a 404. Final resource inventory succeeded and is the stated account-presence evidence.

Provider registration is the only verified Azure change in this task. No account/share/job that would incur the reviewed resource charges was observed created. This is not a statement about the existing subscription's invoice. No tier, quota, region or resource fallback was attempted.

## REHEARSAL

Docker engine/service was stopped. Existing credential store could be read, username matched expected publisher, and credentials were never printed or modified. To avoid starting unrelated local Docker containers, attempted the official .NET SDK daemonless build/publish of the synthetic standalone project to its own repository.

- Requested repository: docker.io/trangtanduoc/uninet-dp-rehearsal. Production repository/tag 1.0 not targeted.
- Reviewed source and Dockerfile: standalone .NET8, no Backend/EF/database references, narrow source context, UID/GID 1654:1654, synthetic namespace only.
- SDK image build config matched the reviewed runtime/user/entrypoint intent; no production credentials or backup files were supplied to container content.
- One publish attempt failed with **CONTAINER1016**. Raw SDK/auth output was withheld. No successful image/digest is claimed.
- Read-only Docker Hub token-auth check using existing local credentials returned **401**. Username presence is not authentication success, and repository push permission could not be established.
- No password reset, token revocation, Docker login, credential-store rewrite or Azure registry-secret change was performed. No alternative registry/account/resource was selected.

| Required live check | Result |
|---|---|
| Verified synthetic image digest | **NOT AVAILABLE** |
| Execution A | **NOT RUN** |
| Execution B | **NOT RUN** |
| UID/GID of new test container | **NOT RUN** |
| Azure SMB read/write/create and modes | **NOT RUN** |
| Cross-container key persistence | **NOT RUN** |
| GitHub/Assessor synthetic Unprotect | **NOT RUN on Azure** |
| Wrong purpose/application rejection | **NOT RUN on Azure** |

Prior local Windows process fixtures are not counted as Azure rehearsal evidence. No test key namespace was written to Azure because there is no share/job/execution.

## PRODUCTION

Final successful reads: latest/healthy **uninet-backend-api--0000003**, mode **Single**, **3 secrets / 16 env entries / 0 volumes**, health **200**, workers-off guard PASS. Baseline Neon/JWT secret references and registry server/reference/identity metadata matched the pre-operation receipt; no registry secret values were rewritten. No backend source image rollout.

- Production key material transferred: **NO**.
- Existing DPAPI backup read/re-exported: **NO**.
- Database queried/modified: **NO / NO**.
- GitHub App/Sync/business workers enabled: **NO**.
- CORS, app template, traffic, revision mode modified: **NO**.
- Historical six Assessor ciphertexts/four unresolved IDs: untouched; no decryptability claim.

## Local tooling changes

- [Daemonless synthetic image publisher](../../scripts/azure/publish-dp-rehearsal-image.ps1): explicit approval, private output capture, fixed synthetic repository/new unique tag, no production registry mutations. After diagnosing failure, added read-only token push-scope/new-tag checks before future publish and corrected SDK plural ContainerImageTags; it has **not** been run again after 401.
- [ARM helper](../../scripts/azure/azure-deployment-common.ps1): exact GET-only Storage SKU/SEA usage endpoints; fixed array-parenthesization scope rejection. Mutation scope was not broadened beyond approved storage/rehearsal resources.
- Existing guard regression **19 PASS / 0 FAIL**, publisher AST and git diff --check PASS. These do not turn failed registry authentication into a successful rehearsal.

Operational metadata/status receipts are outside Git under LocalAppData; no credentials or key material were persisted in public reports.

## NEXT

### Immediate unblock — local registry authentication

Sign in through the local terminal/credential manager with a publisher authorized to push **only the synthetic repository as appropriate**. For example:

    docker login --username trangtanduoc

Enter credentials only in the local trusted prompt or use Docker's supported browser login flow. Do not send passwords/PATs in chat. Do not revoke/change the token or secret used by Azure Backend. Docker engine need not be started for the SDK publishing approach.

After auth is restored: independently verify scoped token push permission and registry state of any attempted tags before another publish. Build/publish a fresh unique version and verify its actual immutable digest/config and anonymous pull capability (job must not receive production registry secrets). Then fresh-check storage/resource state and resume only the already approved exact resources. No blind reapply or new expensive fallback.

### Pending approved synthetic scope

Account/share/environment registration and the two manual test executions remain pending; no new approval is needed merely to resume unchanged approved scope after credentials/preflight pass. Cost/config drift or a need for a different credential/resource design must stop for review. No job/test cleanup is currently necessary; do not unregister the provider or delete unrelated resources.

### Production transfer remains unapproved and blocked

Only after Azure rehearsal PASS and removal of test access, propose a separate approval to restore the verified DPAPI backup in memory and upload the exact current key/revocation bytes into the exclusive validated share with private authorization and byte readback verification. No current authorization to do so. Four historical IDs remain unresolved; preserve all ciphertexts. Actual source/image/discriminator compatibility and mount-aware rollout/rollback remain prerequisites before any production mount/CORS/revision change.

References: [approved resource plan](./DURABLE_DP_STORAGE_PLAN_20261126.json), [preparation](./UNINET_DURABLE_DP_STORAGE_PREPARATION_20261126.md), [Microsoft daemonless container publishing](https://learn.microsoft.com/en-us/dotnet/core/containers/sdk-publish).
