# ACA Jobs mountOptions — final support package and eligibility

Date: 2026-11-27. **PUBLIC GITHUB ISSUE SUBMITTED BY USER / VERIFIED. PRIVATE SUPPORT CASE NOT SUBMITTED. LIVE REHEARSAL REMAINS BLOCKED.**

## Submission outcome

The user clicked Create on the prepared GitHub form. Verified public issue [microsoft/azure-container-apps#1906](https://github.com/microsoft/azure-container-apps/issues/1906), open, author trangtanduoc, created2026-11-27T07:33:35Z. Public API readback confirms title and normalized body match the prepared preview. No additional issue or comment was created by the agent. [Submission record](./UNINET_MOUNTOPTIONS_GITHUB_SUBMISSION_20261127.json) now records the actual URL and user submission. Earlier NOT SUBMITTED statements below are historical preparation notes, superseded for the public GitHub issue only. Private case remains unsubmitted; no Azure writes/executions/recovery are authorized by posting the question. Await product-team clarification; do not execute commands suggested in future replies automatically.

Scope: documentation and official public-source research only. No authenticated subscription entitlement/RBAC call was made; shared Portal session is expired. No case/issue/message was sent, no support-plan purchase/activation occurred, and no Azure write, Job retry/start, journal reconstruction, key-backup access, image change, Production deployment, database/CORS/migration/worker change occurred.

## 1. Final deliverables / use the right version

| Version | File | Intended audience |
|---|---|---|
| A — authenticated technical case | [Final authenticated inquiry](./UNINET_MOUNTOPTIONS_SUPPORT_INQUIRY_20261127.md) | Private Microsoft support case only; includes routing names/resource IDs and correlation/time |
| B — public-safe question | [Public inquiry](./UNINET_MOUNTOPTIONS_PUBLIC_INQUIRY_20261127.md) | Microsoft Q&A or official product repository only after posting approval; no account/resource/correlation identifiers |
| Internal evidence and decision context | [Support boundary report](./UNINET_MOUNTOPTIONS_SUPPORT_BOUNDARY_20261127.md), [reconciliation history](./UNINET_SIGNED_JOB_PUT_AND_INSPECT_RECONCILIATION_20261127.md) | Internal handoff; do not upload either complete document as a public attachment |

The private case is a prepared artifact, not proof of current support entitlement. A public post is not an authenticated technical case and cannot safely carry tracing identifiers. The public question does not need a paid support-plan purchase merely to ask the support-matrix question; account-specific investigation may require a private case.

## 2. Accuracy review

Both original documents were read in full. Compared the reviewed seed/verify files with the live Microsoft public REST specification on this date:

- Type Microsoft.App/jobs; API2024-03-01; region southeastasia.
- Manual trigger; .5CPU/1Gi; timeout120; retry0; parallelism/completion1.
- Volume AzureFile referencing approved existing environment storage. Exact option string in both reviewed templates: uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1.
- [Jobs.json](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/Jobs.json) references CommonDefinitions.JobTemplate; [Volume in CommonDefinitions](https://github.com/Azure/azure-rest-api-specs/blob/main/specification/app/resource-manager/Microsoft.App/ContainerApps/stable/2024-03-01/CommonDefinitions.json) defines comma-separated string mountOptions for AzureFile.
- Existing SMB share: Hot/Standard_LRS/StorageV2/quota1GiB; storage registration ReadWrite; capability verification PASS as supplied by operator. No new live verification is claimed here.
- Environment reported as legacy Consumption-only; observed workloadProfiles null/Succeeded is recorded without claiming it independently proves the rejection's cause.
- Actual observed error ContainerAppVolumeMountOptionsNotSupported, field mountOptions. Failed correlation/time/event IDs matched to the operator's safe Activity Log excerpt. No claim of an authenticated engineer's diagnosis.
- Non-root1654:1654, CIFS,0700/0600, persistence, no symlink/path escape and Data Protection discriminator/purpose invariants remain. No assumption that a v2 environment fixes the error.

The case distinguishes expected supported behavior from an entitlement claim: schema field availability is not a promise that every option/backend is supported. The request asks Microsoft for the exact supported configuration and validation predicate, not a permission-bypassing workaround.

## 3. Support eligibility findings — official rules vs actual account

### Confirmed published rules

1. Microsoft separates billing/subscription-management help from technical support. The former is available to Azure customers; technical support requires an eligible support plan. This Jobs validation question is technical, not a billing issue. [Create a support request](https://learn.microsoft.com/en-us/azure/azure-portal/supportability/how-to-create-azure-support-request).
2. The portal documentation requires subscription-level Owner, Contributor, Support Request Contributor or a custom role with Microsoft.Support/* to open a subscription case. Resource-group write permission or successful listKeys does not by itself prove this subscription-level permission. Do not auto-grant a role. [Same official access requirements](https://learn.microsoft.com/en-us/azure/azure-portal/supportability/how-to-create-azure-support-request#azure-role-based-access-control).
3. Basic support is included; paid plans add technical support. Published comparison currently lists Developer USD29/month, Standard USD100/month and Professional Direct USD1000/month. The Developer row currently describes prioritized Microsoft Q&A responses during business hours; do not promise a private email/phone case from Developer solely based on its price. Entitlement/channel/tax/region/contract must be checked before any purchase. [Official comparison](https://azure.microsoft.com/en-us/support/plans/).
4. Azure for Students offer terms expressly exclude buying Azure support plans with Azure credits. Student service credits are not a technical-support entitlement or a support-plan payment method. [Students offer — Exclusions](https://azure.microsoft.com/en-us/pricing/offers/ms-azr-0170p/).
5. An existing eligible organizational/support agreement may supply technical support without buying a new standalone plan; actual association must be verified in the subscription/account UI. The offer name alone neither proves such an entitlement nor establishes permanent ineligibility. We did not inspect an agreement, buy a plan, upgrade Students to PAYG or link a support contract.

### Actual subscription/account status

| Check | Status |
|---|---|
| Offer | Azure for Students, per supplied context |
| Existing technical support entitlement and contract scope | **UNVERIFIED**; no authenticated entitlement inspection in this task |
| Operator's subscription-level Microsoft.Support permissions | **UNVERIFIED**; previous resource actions do not establish this |
| Current Portal technical-case channel/category availability | **UNVERIFIED**; shared session expired |
| Public Q&A/product-feedback draft | Prepared; posting requires approval, no paid-plan activation proposed |
| New support charges | None |

Conditional private-case readiness: an eligible existing technical-support entitlement, correct subscription-level role, authenticated Portal access, and explicit submission approval must all be present. If the portal offers only billing/subscription assistance or asks to purchase/upgrade, stop before submission/purchase. Do not relabel the technical issue as billing; billing help may only clarify eligibility/payment or an account problem.

No repeat resource/storage preflight is required to answer entitlement rules. If the user later elects private submission, inspect the existing support-plan UI and current request channel only; avoid clicking purchase, activation, submit or consenting to active diagnostics without approval. This is a targeted entitlement check, not a renewed deployment audit.

### Free relevant channels

- The [Microsoft-maintained ACA resources hub](https://microsoft.github.io/azure-container-apps/aca-getting-started/index.html) links Microsoft Q&A, GitHub discussions/issues and support. These are valid discovery paths for a product support-matrix/documentation question.
- [Azure Container Apps GitHub](https://github.com/microsoft/azure-container-apps) is the official product roadmap/issues repository. Use its current template; select the documentation/support-matrix issue type rather than claiming a proven regression. No public lookup of the private correlation is requested.
- Microsoft Q&A: start with the Azure Container Apps tag exposed by the current tag picker. Community answers have no guaranteed private-case SLA or access to subscription diagnostics. A reply suggesting a trial deployment is not permission to run it.

## 4. Safe attachments and exclusions

| Evidence | Authenticated case | Public Q&A/issue |
|---|---|---|
| Dedicated final inquiry text | Private version A | Public version B only |
| Minimal configuration extract in inquiry | Allowed; no secrets/full request body | Public extract only: no environment/storage/image/account names, IDs or actual paths |
| Official Jobs/CommonDefinitions and storage docs links | Allowed | Allowed |
| Error code, field, HTTP status | Allowed | Allowed |
| Correlation/event ID and exact UTC | Allowed in private case | **Exclude** |
| Subscription/resource/environment/storage names and IDs | Private routing metadata only | **Exclude** |
| Sanitized Activity Log excerpt | Only operation/status/allowed code/field/UTC/correlation from the matched event | Use error code/field only; no identifiers or timestamps |
| Environment shape | Only Succeeded/workloadProfiles null and classification | Same generic shape, no resource name/ID |
| Image | Pin remains internal; no image/layer upload needed to diagnose control-plane field rejection | No image reference or executable artifact |

Do not attach full cloud-shell transcripts, screenshots with account/breadcrumbs, root/env files, raw request/response bodies, raw Activity Logs/statusMessage, full ARM dumps/templates, signed receipts/artifact manifests, local journals, key/revocation XML, protected payloads, private signing keys, DPAPI backup, storage keys, PFX/PEM/passwords, OAuth/JWT/Neon/registry information or business/Assessor data. Do not upload internal handoff documents wholesale even if their secret values are absent. Sanitize copies only; preserve original evidence unchanged.

No runtime binary or raw diagnostic export is needed for this initial support-matrix question. If an engineer asks for additional diagnostics, obtain the exact read/write/data-exposure scope first; no script from a reply is executed automatically.

## 5. Decision matrix after response

| Microsoft response | Proposed local preparation | Separate approval required | Stop condition |
|---|---|---|---|
| A: supports the required Job/options on existing environment, supplies exact configuration/API/feature prerequisites | Smallest evidence-based template/controller diff; preserve CIFS, UID/GID and private modes; regression tests and config readback | Corrected PUT, any registration/feature change, explicit lost-journal recovery and exactly bounded A/B separately | Required permissions/security invariants weakened, undocumented defaults or ambiguous instructions |
| Only a subset of options supported | Compare every proposed removal/change against approved contract and SMB security/consistency requirements; no automatic deletion | Specific revised option string and recovery/execution scope | UID/GID/modes/persistence cannot be demonstrated; no safe supported equivalent |
| B: explicitly confirms Jobs in isolated v2/Consumption/SEA support required configuration | Finalize environment/storage-child/Job scope from boundary report; keep existing account/share/image; independent synthetic guards and cost review | New environment and storage registration, revised environmentId/profile, credentials/access, recovery and A/B | Reply merely says "try v2", requires new Premium/Dedicated/VNet cost without approval, or does not cover Jobs |
| Only regular Container Apps support required options | Record Job-specific limitation; do not silently deploy a long-running app instead | Any alternate app-based rehearsal design/resource/stop-cost/receipt-binding changes separately | Cannot show representative independent execution/replacement evidence |
| C: confirms filesystem requirements cannot be met on acceptable supported platform/scope | Design Blob provider/import/auth/at-rest protection/concurrency and rollback using synthetic fixtures only | Architecture/source, private container and auth, synthetic executable/image changes, later transfer/rollout all separately | Effective discriminator/purposes/key IDs/revocations or certificate compatibility not preserved |
| Ambiguous answer/no exact support matrix or community workaround | Ask targeted clarification using same sanitized question, not another deployment probe | Sending follow-up still requires authorization | No evidence-based correction; stay blocked |
| Investigates correlation and confirms rejected create with no execution | Record support confirmation; establish approved disposition/recovery evidence for unavailable journal | Explicit recovery/new-attempt authorization before any corrected mutation | Never fabricate old journal, keys, challenge, receipts or execution history |

### B scope, cost and representation limit

Conditional only, following affirmative Microsoft support confirmation:

- New environment candidate uninet-dp-rehearsal-v2-env in existing RG/SEA with only Consumption workload profile; its uninet-dp-smb registration uses the existing approved share. Keep the approved synthetic Job identity rather than inventing a new name to bypass prior-attempt protection. No LAW, Dedicated, Premium, VNet/private endpoint or new account/share included.
- Prior research estimated two120-second .5CPU/1Gi executions at USD0.00504 compute before grants/ancillary charges; this is a scenario, not a cap. Existing Hot share billing persists. Refresh exact pricing/policy/quota and the prospective resource scope immediately before future approved writes, not now. See [cost evidence](./UNINET_MOUNTOPTIONS_SUPPORT_BOUNDARY_20261127.md).
- Production environment/app/revision/configuration is untouched. A v2 synthetic PASS proves the new environment only, not compatibility of the current legacy Production mount. Any eventual Production environment migration is a separate plan/approval.

## 6. Lowest-cost next action

Review public version B and approve **one** post to Microsoft Q&A or the official repository. This asks the required product support question with **no new Azure resource or recurring support-plan fee**, while making no response-time guarantee. If an eligible private entitlement is already known to the operator, prefer authenticated version A for correlation investigation instead, after targeted entitlement/role verification and explicit submission approval. No new plan should be purchased merely because the draft is ready.

Current preparation is complete. Nothing has been submitted. A/B executions and all Production changes remain blocked independently of support-content readiness.

## 7. GitHub submission preparation — awaiting final approval

Latest task verified public repository has_issues true, archived false, disabled false. Official .github/ISSUE_TEMPLATE/config.yml disables blank issues; issue-report.md explicitly supports documentation issue or request, which fits the support-matrix inquiry. Public search: exact error0 matches, mountOptions7 matches, SMB+Jobs5 matches; reviewed related520/765 (App feature history),1667/1782 (NFS),1135/898/1062 (other App mount/runtime issues),1121 (Job share selector). No exact duplicate found; GitHub indexing/search does not guarantee absence of every related comment.

Prepared [exact issue body](./UNINET_MOUNTOPTIONS_GITHUB_ISSUE_BODY_20261127.md) solely from the public-safe post content, adding only the repository's documentation-request checkbox/heading. The public post content is otherwise preserved. [Submission record](./UNINET_MOUNTOPTIONS_GITHUB_SUBMISSION_20261127.json) contains title/target/body SHA256 and issueUrl null. No attachments or labels. SHA25664cda0f8a89693511e2da5061ea6911955a649eba5913368c6c70e20699dc707. Actual posting must verify this approved content and reconcile any uncertain create result before retrying, then record the real URL in the submission record and handoff.

gh not found in PATH or common Windows install locations; its authentication cannot be verified. Integrated browser repository view is signed out; opened the official GitHub sign-in page for operator login. No credential extraction, installation, login automation or issue submission performed. Browser route is available after operator login and final content approval; if operator elects CLI after making gh available, use gh auth login locally, never send credentials through chat. Repository being open for issues is not yet proof that the eventual authenticated account is unrestricted from posting.

Final approval requested for this exact preview before posting. No approval inferred from the earlier authorization to prepare or research. Authenticated private support inquiry is not used as the public payload.
