# Assessor fresh-data Production readiness — final technical acceptance

## Verdict

**IMPLEMENTED — PRODUCTION BLOCKED.** Local fresh-data crypto/business/worker acceptance is PASS. Production has not been inspected or changed in this task, and there is no approved live cutoff, provider readiness evidence or deployment approval. Historical recovery is not required for new records under the operator's accepted policy; the six old profiles remain retained and potentially unreadable.

This supersedes the Docker/worker blockers in the [earlier fresh-data report](UNINET_ASSESSOR_FRESH_DATA_ROLLOUT_20261201.md). No Azure resource calls, Production DB access, Production certificate/key access, migrations, real secret changes, image publication, commit or push were performed. All fixture data/certificates are synthetic.

## Changed files

This task:

- [RuntimeWorkerRegistration](../../UniNet.API/Services/RuntimeWorkerRegistration.cs): independent nullable Assessor override, preserving default master behavior and E2E isolation. No other registration was changed.
- [RuntimeWorkerConfigurationTests](../../UniNet.Tests/RuntimeWorkerConfigurationTests.cs): 36 combinations covering master absent/false/true, Assessor absent/false/true, E2E true/false and isolation true/false; compare all other registrations and detect duplicates.
- [Program for synthetic harness](../../scripts/azure/DpAssessorCompatibility/Program.cs), [BusinessFixture](../../scripts/azure/DpAssessorCompatibility/BusinessFixture.cs), [README](../../scripts/azure/DpAssessorCompatibility/README.md): full PostgreSQL business acceptance with real PDF and fake Brevo, actual worker loop and localhost health probe.
- [Cutoff metadata SQL](../../scripts/azure/AssessorCryptoMetadata/fresh-data-cutoff-metadata.sql): operator-only schema/permission/RLS and aggregate checks. Tested only on disposable PostgreSQL.
- This report and links from previous handoff reports.

Retained earlier uncommitted Option B/fresh-only work: [Program](../../UniNet.API/Program.cs), [dedicated provider](../../UniNet.API/Services/AssessorDataProtectionProvider.cs), [options](../../UniNet.Application/Services/AssessorContractContracts.cs), [generation/email selection](../../UniNet.Application/Services/AssessorContractTasks.cs), [approval selection](../../UniNet.Application/Services/AssessorActivationService.cs), [crypto/business fixtures](../../UniNet.Tests/AssessorDataProtectionRegistrationTests.cs). Existing metadata inventory source was not repurposed to access Production. No schema/migration/business-purpose change.

## Docker acceptance evidence

Local image `uninet-assessor-fresh-final:20261201`, **linux/amd64**, image user **1654**. Local manifest-index ID:

```text
sha256:48ace9a80a5ea1a58a366a7bb8de0eddc94bdda3a4db055c089a15a39bbe9c76
```

This is a locally built image ID, not a pushed/registry-verified digest. Production publication must use a reviewed immutable tag/digest; never overwrite an existing release.

| Required acceptance | Result | Direct evidence |
|---|---|---|
| Production-mode API, Enabled=true, FreshDataOnly=true | PASS | API fixture running; fixed SYNTHETIC cutoff `2026-01-01T00:00:00Z` |
| Existing synthetic Files/PFX, no Assessor certificate Base64 | PASS | Uses synthetic owned volume and PFX; absence of Base64 ENV checked in container metadata |
| Startup/health | PASS | `SYNTHETIC_API_HEALTH_200`; StartedAt `2026-12-01T07:04:09.808104699Z` |
| Manual Docker restart/health | PASS | New StartedAt `2026-12-01T07:04:24.11220566Z`; health200 again |
| New profile/PDF/invitation | PASS | `SYNTHETIC_POSTGRES_NEW_PROFILE_PDF_AND_INVITATION_PASS` |
| Profile Unprotect in another container after API restart | PASS | Real service provider; persisted PostgreSQL ciphertext plus shared synthetic ring/PFX |
| New queue send through fake Brevo | PASS | Flow verify: fakeSends=1; sent marker and cleared new payload verified |
| Old unreadable profile excluded | PASS | GenerationAttempts0/no generation error, old status retained |
| Old queue excluded, including new email for old onboarding | PASS | No lease, attempts, sent/cancelled marker or payload deletion |
| Old automatic approval excluded | PASS | No account created, old awaiting-approval status retained |
| Repeated verify container | PASS | fakeSends=0, no duplicate send of completed notification |
| Actual AssessorContractWorker loop | PASS | `SYNTHETIC_ACTUAL_ASSESSOR_BACKGROUND_WORKER_FRESH_SEND_OLD_EXCLUSION_PASS`; new invitation sent; old rows unchanged |
| Invalid cutoff startup rejection | PASS | Offset+07:00 rejected with exact UTC-cutoff validation diagnostic; container exited139, did not remain running |
| GitHub/Assessor three-purpose crypto and isolation | PASS | Latest synthetic harness verifies persisted GitHub/Assessor payloads and exact CryptographicException negative cases |

The tool rejection from the prior task did not recur for the now-authorized synthetic commands. No TLS bypass or policy bypass was used.

Fixture isolation: private internal Docker network `uninet-assessor-fresh-net`; database server `uninet-assessor-dp-fixture-db`; fixed newly created database `synthetic_business`, owned by intentionally public fixture-only credentials. EnsureCreated applies only to that newly created disposable DB, not Production and not migrations. Business mode accepts no connection argument/ENV. Real Brevo HTTP is intercepted by an in-memory handler; API workers remain OFF. No external provider calls or published database port.

Runtime `id` readback confirmed UID/GID1654:1654. Synthetic directory/PFX stat readback confirmed owner1654:1654 and modes0700/0600 respectively; this is local filesystem evidence, not an Azure CIFS permission claim.

API startup and business workflows are separate test processes: the real API serves health; the harness calls actual DI business services, not authenticated HTTP onboarding endpoints. The mount is a Docker volume, not an Azure SMB validation. This does not prove real Brevo authentication, delivery, live permissions or current Production PFX/key compatibility. No old personal data was decrypted.

Evidence files outside the repo: `D:/uninet/artifacts/assessor-fresh-final-20261201/acceptance-evidence.json`, `test-results/*.trx`, published `harness/`. Owned API/DB fixture containers are stopped at completion; synthetic volumes/certificates/database and exited containers retained for evidence. No existing E2E fixtures removed.

## Build and regression results

- Release solution build: **PASS, 0 errors**, one existing unused-parameter warning on incremental build; Docker clean publish also reports existing warnings.
- Initial worker test RED: **9 FAIL / 27 PASS** before implementation, as expected. After implementation all 36 matrix cases PASS.
- Final broad non-PostgreSQL test-project suite: **1102 total: 1097 PASS, 3 FAIL, 2 SKIP**. Real PostgreSQL acceptance is separate, described above. Do not call this an all-green full suite.
- Targeted expanded run: **215 total: 213 PASS, 2 FAIL, 0 SKIP**; both failures are baseline failures below. The broad `Assessor` name filter also matches a catalog test mentioning assessors.
- Initial broad run had **1096 PASS, 4 FAIL, 2 SKIP** because the test-process `UNINET_SKIP_LOCAL_ENV_FILE=true` also disabled the temp ENV-loader fixture. Corrected test environment removed that variable; both LocalEnvConfiguration tests PASS and only the three baseline failures remain. No loader source/test was weakened.
- Running dotnet test on the solution returns no tests because the solution does not include the test project. This is not counted as a test PASS; tests were explicitly run on the test project.
- git diff --check: PASS; Git emits an existing line-ending normalization notice for the worker registration file.

| Final category | PASS | FAIL |
|---|---:|---:|
| Runtime worker configuration (includes36 matrix cases) | 42 | 0 |
| Assessor DP registration / fresh isolation | 8 | 0 |
| Assessor contract workflows | 8 | 0 |
| Assessor activation | 11 | 0 |
| Contract PDF/SMTP fixture | 2 | 0 |
| GitHub deployment readiness/crypto tests | 16 | 0 |
| Google student login | 18 | 0 |
| Auth/JWT | 17 | 0 |
| Payment transaction service | 46 | 1 |
| Payment HTTP | 1 | 0 |
| Local ENV loader | 2 | 0 |

Remaining suite failures, all reproduced independently on the unchanged HEAD8c04a67 archive in `D:/uninet/artifacts/assessor-dp-20261201/baseline`:

1. [RepeatedWebhookIsIdempotentAndStaleStatusDoesNotDowngradeSuccess](../../UniNet.Tests/TransactionTests.cs): line163 expects no VerificationAssignment, but one exists. Baseline fails identically. PayOS verification is therefore not entirely PASS.
2. [CatalogAndMatchingUseSharedIdsAndExcludeInactiveUnrelatedAndRevokedAssessors](../../UniNet.Tests/SpecializationTests.cs): line24 expects3, actual4. Baseline same result.
3. [CatalogValidationAndAdminPermissionsAreEnforced](../../UniNet.Tests/SpecializationTests.cs): line63 expects ProjectException, none thrown. Baseline same result.

Two skipped tests need disposable PostgreSQL migration fixtures: RemovingPlannedDatesPreservesActualAndConfirmedImportDates and DroppingClassificationPreservesProjectsImportDetailsAndActualLeaderIdentity. No real migrations were run to satisfy them. Broader PostgreSQL test classes were deliberately excluded rather than targeting an inherited database. Test process inherited UNINET/database fixture variables were cleared; no root/E2E credentials were used.

## Worker activation contract

New ENV: `AssessorOnboarding__Worker__Enabled` (bool). Absent means inherit `BackgroundWorkers__Enabled` (whose existing default is true). Explicit true/false overrides the master **for Assessor only**. Existing E2E `GitHubE2E__DisableUnrelatedWorkers=true` remains a veto when running E2E; it is ignored outside E2E as before.

| Master | Assessor override | Assessor registered | Other workers |
|---|---|---|---|
| absent/true | absent | YES | Unchanged legacy registration |
| false | absent | NO | Unchanged master-OFF behavior |
| false | true | YES | No Git Sync/verification/notification/chat/cleanup activation |
| true | false | NO | Other registrations unaffected |
| either | explicit bool | override, except E2E isolation veto | Unchanged |

AccountSessionConnections remains independently hosted according to existing E2E rules; it is not switched off by this change. App Enabled=false still causes Assessor task methods to return without processing. No duplicate Assessor registration is added.

Preparation revision after separate approval:

```text
AssessorOnboarding__Enabled=true
AssessorOnboarding__FreshDataOnly=true
AssessorOnboarding__FreshDataFromUtc=<operator-approved fixed UTC timestamp>
AssessorOnboarding__Worker__Enabled=false
BackgroundWorkers__Enabled=false
```

Subsequent separately approved consumer activation: change ONLY `AssessorOnboarding__Worker__Enabled=true`. This creates another revision; it is not a live toggle in IOptions. It enables all three Assessor worker operations (generation, auto-approval, mail), not a mail-only worker. Preserve all GitHub Sync/App/verification flags; do not enable the master gate. Eligible fresh auto-approval rows still follow existing business rules. Mail providers are not exactly-once transactional with PostgreSQL: provider acceptance followed by process loss before SentAt can yield duplicate mail. Existing behavior is unchanged; no exactly-once claim.

Cutoff is enforced before selection/decrypt/lease/send/retry/auto-approve. Manual admin/user endpoints are not a blanket quarantine: do not operate on historical IDs during rollout. Old open-email uniqueness can block a fresh invitation to the same person; needs a separate business decision, never silent replacement.

## Fixed-cutoff selection — operator only

1. Use the [metadata-only SQL](../../scripts/azure/AssessorCryptoMetadata/fresh-data-cutoff-metadata.sql) via an authorized isolated PostgreSQL client; do not export neon-connection from Azure. Prefer a SELECT-only credential. A read-only transaction on a write-capable role is a guard, not read-only privileges.
2. Verify both tables, all12 expected columns/types, SELECT privileges and no RLS filtering before trusting counts. SQL was executed successfully against the synthetic disposable database only. No ciphertext, names, email addresses, token hashes, XML or connection string are returned.
3. Review maximum CreatedAt for BOTH onboardings and emails, all invited/unexpired invitations, pending/auto approvals, future timestamps, active leases and recent creations. The cutoff excludes all earlier onboarding records, not just six profiles. Recent emails associated with old onboardings remain excluded by the parent join.
4. Establish an explicitly approved write-quiescence window for all onboarding writers and stop relevant consumers. Enabled=false alone is insufficient: Invite can still create an onboarding row. Account for other operators, delayed transactions and application/server clock skew. No code here proves global writer exclusion.
5. Repeat aggregate snapshots in NEW read-only transactions after in-flight writers settle. Counts/maxima changing show observed writes. Stable aggregates or zero active sessions are not proof that no future/in-place write can occur. Resolve that operationally before selecting the boundary.
6. Pick a fixed UTC timestamp strictly after both existing maxima, with a verified clock/in-flight margin. Do not select a future time arbitrarily while allowing new invitations: those records could unintentionally fall on the excluded side. Keep writes paused until the boundary has passed and reviewed configuration is effective.
7. Approve and retain that exact timestamp across replicas/restarts/rollback. Never use a startup-generated cutoff or advance it to replay work. Under a fresh read-only snapshot, confirm eligible existing rows/queue counts are zero before reopening the new-data flow. A parameterized query for the approved timestamp follows (bind `$1` as timestamptz in an authorized client):

```sql
SELECT count(*) FILTER (WHERE "CreatedAt" >= $1) AS already_eligible_onboardings,
       count(*) FILTER (WHERE "CreatedAt" < $1 AND "SensitiveProfileCiphertext" IS NOT NULL) AS excluded_profiles
FROM public."AssessorOnboardings";

SELECT count(*) FILTER (WHERE e."CreatedAt" >= $1 AND o."CreatedAt" >= $1) AS already_eligible_emails,
       count(*) FILTER (WHERE o."CreatedAt" < $1 AND e."SentAt" IS NULL AND e."CancelledAt" IS NULL) AS excluded_pending_emails
FROM public."AssessorOnboardingEmails" e
JOIN public."AssessorOnboardings" o ON o."Id" = e."OnboardingId";
```

Run these in the same bounded READ ONLY transaction/permission guards as the inventory. Do not print individual records. The initial six/four figures are operator-provided historical evidence, not a current database query by this agent.

## Remaining Production blockers

- Actual metadata/cutoff, quiescence and historical/manual-workflow policy not yet approved. No attempt to recover missing keys is required.
- Actual healthy revision/image/traffic, existing secretRefs/Files mount and current key/certificate compatibility have not been freshly checked here. Preserve GitHub discriminator/purposes and previous certificate coverage.
- Real Brevo key/sender authorization, full company/representative terms, template/font/public origin/payment URLs require live read-only readiness review. Fake Brevo proves payload flow, not real authentication or delivery.
- Registry publication and independent immutable digest verification not performed. Working tree includes prior uncommitted changes; require source review/recorded snapshot before publication.
- Broad suite has three reproduced baseline failures; needs explicit disposition before release. No unrelated logic changed to hide them.
- Separate Azure rollout and later Assessor-worker activation approvals required. No automatic migration or master-worker activation.

## Reviewed manual publication / Azure commands — NOT EXECUTED

These are gated operator templates, not an unattended deployment script. CLI syntax checked against [Microsoft revision-copy reference](https://learn.microsoft.com/en-us/cli/azure/containerapp/revision?view=azure-cli-latest#az-containerapp-revision-copy), [ENV revision behavior](https://learn.microsoft.com/en-us/azure/container-apps/environment-variables) and [revision modes](https://learn.microsoft.com/en-us/azure/container-apps/revisions). Confirm installed CLI help before any write. Do not execute before all gates and explicit Production approval.

### Docker Hub — reviewed source and unique tag only

PowerShell, after review/recording the exact tested working-tree snapshot (no automatic commit):

```powershell
git status --short
git diff --check
docker image inspect uninet-assessor-fresh-final:20261201 --format '{{.Id}} {{.Os}}/{{.Architecture}} user={{.Config.User}}'
# Must match the tested local ID/platform above; STOP on mismatch.
$releaseTag = Read-Host 'Approved NEW immutable release tag'
if ($releaseTag -notmatch '^assessor-fresh-[a-z0-9][a-z0-9.-]+$') { throw 'Invalid tag' }
# Verify the proposed tag is absent first. Auth/network failure is NOT tag absence.
docker manifest inspect "docker.io/trangtanduoc/uninet-api:$releaseTag"
# Continue only after explicit registry NOT_FOUND, not another error, and approval.
docker tag uninet-assessor-fresh-final:20261201 "docker.io/trangtanduoc/uninet-api:$releaseTag"
docker push "docker.io/trangtanduoc/uninet-api:$releaseTag"
# One attempt; reconcile read-only after timeout/uncertain result, do not publish a substitute tag.
docker buildx imagetools inspect "docker.io/trangtanduoc/uninet-api:$releaseTag"
```

Use existing authenticated Docker session; never place login tokens in arguments. Compare returned remote digest/config/platform with the tested image before approving Azure. A push message alone is not registry verification.

### Cloud Shell read-only baseline

```bash
set -euo pipefail
SUB=395259d2-88e2-44e1-8d0e-4d0c4973fde7
RG=rg-uninet-student
APP=uninet-backend-api
test "$(az account show --query id -o tsv)" = "$SUB"
az containerapp show --subscription "$SUB" -g "$RG" -n "$APP" \
  --query '{latest:properties.latestRevisionName,ready:properties.latestReadyRevisionName,mode:properties.configuration.activeRevisionsMode,traffic:properties.configuration.ingress.traffic,containers:properties.template.containers[].{name:name,image:image,env:env[].{name:name,secretRef:secretRef},mounts:volumeMounts},volumes:properties.template.volumes}' -o json
az containerapp revision list --subscription "$SUB" -g "$RG" -n "$APP" \
  --query '[].{name:name,active:properties.active,health:properties.healthState,running:properties.runningState,traffic:properties.trafficWeight}' -o json
az containerapp secret list --subscription "$SUB" -g "$RG" -n "$APP" --query '[].name' -o json
curl --fail --silent --output /dev/null --write-out '%{http_code}\n' \
  https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/health
```

The previous known healthy revision0000012 is not assumed current. Choose the verified healthy revision receiving traffic and its container name, never blindly copy the latest failed template. Review a safe allowlist of public flag/path values separately; do not print arbitrary ENV values. Before writing, verify existing refs/mounts/PFX, rollout invariants, competing operations and source parity; snapshot safe metadata/traffic and record mutation intent durably. Check live configuration has not drifted. Avoid reading/exporting real secret values.

### Preparation revision (Assessor worker OFF)

```bash
read -r -p 'Approved healthy source revision: ' PREVIOUS_REVISION
read -r -p 'Approved container name: ' CONTAINER
read -r -p 'Verified pinned image (repository@sha256): ' PINNED_IMAGE
read -r -p 'Approved immutable UTC cutoff: ' APPROVED_CUTOFF
read -r -p 'Approved unique revision suffix: ' SUFFIX
# STOP unless inputs exactly match the separately reviewed manifest and fresh baseline.
# No retries. This is an Azure mutation requiring separate approval.
az containerapp revision copy --subscription "$SUB" -g "$RG" -n "$APP" \
  --from-revision "$PREVIOUS_REVISION" --container-name "$CONTAINER" \
  --image "$PINNED_IMAGE" --revision-suffix "$SUFFIX" \
  --set-env-vars AssessorOnboarding__Enabled=true \
    AssessorOnboarding__FreshDataOnly=true \
    "AssessorOnboarding__FreshDataFromUtc=$APPROVED_CUTOFF" \
    AssessorOnboarding__Worker__Enabled=false \
  --only-show-errors --output none
```

Preflight must verify master OFF in the copied baseline; this command preserves it rather than broadly replacing flags. Preserve all other ENV, image resources, mounts, probes, CORS and current application-level identity/secret/registry/ingress settings. Do not use replace-env-vars, incomplete YAML, up, reset, or migration commands. In Single mode healthy new revision can automatically receive traffic; this command is therefore a real rollout, not staging without impact. In Multiple mode review routing **before** creating anything (especially latestRevision rules); do not assume new traffic remains0. No revision-mode change is authorized by this plan.

Read back the actual new revision, compare its template with the approved healthy baseline allowing only image plus four Assessor controls, health/startup diagnostics/GitHub canary, retained Files and secretRefs. No manual restart until approved compatibility checks cover it. If creation/write is uncertain, stop for read-only reconciliation, never rerun copy.

### Later worker activation (separate approval)

```bash
# Only after preparation revision/cutoff/provider/canary gates and approval.
az containerapp update --subscription "$SUB" -g "$RG" -n "$APP" \
  --container-name "$CONTAINER" \
  --set-env-vars AssessorOnboarding__Worker__Enabled=true \
  --only-show-errors --output none
```

Freshly verify current template equals the approved preparation revision immediately before this operation; otherwise STOP. This creates a revision and can process eligible rows even without inbound traffic. Never treat zero HTTP traffic as worker isolation. Preserve master OFF and all other feature flags. Bound the approved new-data smoke test, inspect sanitized status, never retry ambiguous sends by replaying old state.

## Rollback preserving GitHub/history

Before rollout retain previous healthy revision/image/traffic, approved cutoff, safe ENV/ref/mount snapshot and current secrets/certificates. Do not copy or read actual key/PFX material for this task. On failure, stop Assessor processing through a separately approved configuration/rollback action; preserve the healthy GitHub-compatible provider and master OFF. In Multiple mode only, after verifying previous revision Healthy/active and workers safe:

```bash
# APPROVED ROLLBACK ONLY; Azure mutation, not executed here.
az containerapp ingress traffic set --subscription "$SUB" -g "$RG" -n "$APP" \
  --revision-weight "$PREVIOUS_REVISION=100" --only-show-errors --output none
```

Traffic rollback does not stop a bad revision's workers. If the new revision has Assessor worker enabled, separately approve deactivating that exact revision and verify no remaining consumer/lease before declaring rollback complete. In Single mode use the reviewed previous-revision copy/redeployment procedure with Assessor disabled/worker OFF; no guarantee of instant traffic-only rollback. Confirm old image can handle any new ciphertext before re-enabling processing; healthy GitHub rollback does not prove Assessor compatibility.

Never restore an older ring over current Files. Preserve all keys, revocations, PFX/previous certificates and new valid key rotations. No database rollback, profile/queue deletion, XML import or certificate/password reset. Preserve the six historical rows and all new work; reconcile any ambiguous mail delivery separately.
