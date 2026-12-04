# Assessor fresh-data-only rollout preparation

**Follow-up:** [final technical acceptance](UNINET_ASSESSOR_FRESH_DATA_PRODUCTION_READINESS_20261201.md) completes the previously blocked Docker startup/restart tests and introduces/tests the independent Assessor worker override. The earlier BLOCKED Docker/consumer statements below describe the prior run; use the follow-up for current readiness. Production rollout still requires live metadata/cutoff and approval.

## Decision and scope

**IMPLEMENTED — PRODUCTION ROLLOUT NO-GO pending the gates below.** Fresh-data-only operation is technically feasible without recovering the four missing historical keys. The operator accepts that the six historical profiles remain unreadable. This does not authorize deleting, rewriting or marking those records complete.

This task made local source/test/documentation changes only. No Azure requests, Production DB queries/mutations, key/PFX reads, migrations, provider mail, registry publication or deployment. Existing local changes were preserved; no commit/push.

## Data Protection remains Option B

[Dedicated Assessor provider](../../UniNet.API/Services/AssessorDataProtectionProvider.cs) retains ApplicationName `UniNet`; the global GitHub provider retains `UniNet.GitHubIntegration`. Both use the configured GitHub persistent directory and PFX/previous-certificate configuration. No new Assessor certificate Base64 is required. Do not add an Assessor directory override for rollout. Profile purpose remains `UniNet.AssessorOnboarding.Profile.v1`; email and GitHub purpose implementations are unchanged.

Sharing files does not remove application/purpose isolation. Matching key IDs alone does not prove Unprotect. Normal key rotation remains enabled; no ring reset, cloning, import or replacement is introduced. Existing key/certificate compatibility for GitHub must remain a separate live gate.

## Automatic historical processing and minimal isolation fix

| Entry point | Existing risk | Fresh-only guard |
|---|---|---|
| [GenerateNext](../../UniNet.Application/Services/AssessorContractTasks.cs) | Reads protected profile; unreadable rows accumulate generation retries and can occupy oldest-work selection | Select only onboarding CreatedAt at/after fixed UTC cutoff, before Unprotect or any update |
| [SendNext](../../UniNet.Application/Services/AssessorContractTasks.cs) | Reads email payload; retries can ultimately cancel and clear payload; stale tokens can also cancel payload | Require BOTH email CreatedAt and owning onboarding CreatedAt at/after cutoff before selection/lease |
| [ApproveNext](../../UniNet.Application/Services/AssessorActivationService.cs) | Auto-approval can create accounts and new credential email for an old onboarding | Exclude old onboarding before selection/approval |
| [AssessorContractWorker](../../UniNet.API/Services/AssessorContractWorker.cs) | Calls all three operations every five seconds | Inherits the three guards; master background gate remains unchanged |

No historical rows, attempts, cancellation state, payloads or tokens are changed by this exclusion. A new email associated with an old onboarding remains excluded even if created after the cutoff. New eligible work is not blocked by an older unreadable queue item in the synthetic fixture.

New optional settings in [AssessorContractOptions](../../UniNet.Application/Services/AssessorContractContracts.cs):

```text
AssessorOnboarding__FreshDataOnly=true
AssessorOnboarding__FreshDataFromUtc=<explicit approved UTC timestamp ending in Z>
```

These are processing controls, not certificates. No additional secrets or schema changes. [Startup validation](../../UniNet.API/Program.cs) rejects fresh-only mode without a valid explicit UTC cutoff after Unix epoch; task methods validate again before processing. With FreshDataOnly=false existing behavior is preserved, so deploying this code alone does NOT quarantine historical data.

Use one immutable cutoff for the rollout, retained through every restart. Choose it after an authorized aggregate metadata review proves all historical/excluded onboarding records precede it; pause onboarding writes while establishing the boundary. Include all older invitation, approval and queue records, not only the six ciphertext rows. An invitation created before the boundary and submitted afterward is deliberately excluded from automatic processing. Clock skew/concurrent writers must be considered. Never calculate the cutoff anew at startup or advance it to retry work.

### Manual workflows and remaining product limits

- Admin approve/reject/resend and invitation/profile/contract endpoints are not globally disabled for historical IDs by this patch. Do not operate on excluded IDs during the fresh-data rollout. Newly queued emails for those IDs will remain excluded. This is automatic-processing isolation, not a database-wide/manual-access quarantine.
- Existing invitation tokens are random-token hashes, not DP ciphertext; they are not revoked by this change. Stored contract text/PDF and review/download paths are not made unreadable merely by this cutoff, subject to existing access/expiry/storage checks.
- An old open onboarding with the same normalized email can prevent inviting that email again through the existing unique open-record rule. No bypass or silent record replacement is added. Supporting those same people again needs a separately approved business procedure; do not modify their historical rows in this task.
- Do not label the six records recovered, or expect missing keys to become decryptable. There is no fallback to guessed application names or keys.

## Evidence from local testing

| Check | Result | Limits |
|---|---|---|
| Targeted Release tests | **86 PASS, 0 FAIL, 0 skipped** | Assessor DP/contract/activation/PDF, GitHub readiness, Google student login/auth and runtime worker configuration classes |
| Fresh invite → encrypted profile → queued mail → new DI instance → Unprotect/send | PASS | SQLite synthetic business fixture, fake contract-file generator and fake Brevo HTTP handler |
| Mixed old unreadable queue + fresh work | PASS | Fresh mail sent across DI restart; old email remains unsent/uncancelled with zero attempts |
| Old profile generation / old auto-approval / new mail for old profile | PASS excluded | Tests assert no decryption-driven retry, lease, cancellation, account creation or payload clearing |
| Missing/offset cutoff | PASS rejected | No implicit timestamp generation |
| Separate discriminators, wrong purposes, missing key | PASS | Synthetic certificates and XML only; expected CryptographicException required |
| Contract V2/PDF | PASS existing tests | PDF tests separate from the fake-file end-to-end DI fixture |
| Brevo | PASS fake sender | No real authentication, sender approval or delivery verified |
| Current Docker image build | PASS | Linux/amd64; image config user1654; no publication |
| New Docker full API startup/restart | **BLOCKED by automatic tool approval review** | Command to run isolated verify containers and the API with synthetic configuration was rejected as `blocked by policy`; none of those command operations ran. Do not infer PASS from build or prior run |
| Synthetic PostgreSQL seed for this run | PASS | New disposable DB/table and synthetic ring; verify/API not run after rejection |
| Production ENV, company details, active key/certificate and sender | NOT_VERIFIED this task | No live access requested or performed |

Current local image: `uninet-assessor-fresh-only:20261201`, local manifest-index ID `sha256:c8c90f734ef61f84b8c8f1c0c5e3b01fd5577de38b613b20c81ad958d7acca0e`. This is not a Docker Hub verified digest or deployment instruction.

Earlier Option B Docker seed/verify/restart and enabled API startup passed as recorded in [Option B report](UNINET_ASSESSOR_DP_OPTION_B_IMPLEMENTATION_20261201.md); they predate the fresh-only changes and are not counted as new-image startup/restart evidence. The earlier broad suite had an independently reproduced baseline Payments test failure; the targeted 86-test result is not a whole-suite/all-payments PASS claim. Existing compiler/analyzer warnings remain.

The published synthetic harness for this run is outside the repository at `D:/uninet/artifacts/assessor-fresh-20261201/harness`. Owned fixture labels: `uninet.fixture=assessor-fresh-20261201`. Seed container, DB container, private network `uninet-assessor-fresh-net` and volume `uninet-assessor-fresh-keys` are synthetic only. DB is stopped after testing; artifacts retained after the blocked command. No existing E2E fixture or Production ring was touched.

## Deployment gates and plan — not executed

1. Review/approve this source change, fixed cutoff and the accepted historical-data limitation. Verify the cutoff covers historical onboarding/queue scope using authorized aggregate metadata, without reading ciphertext/plaintext.
2. Complete current-image enabled-startup/restart and PostgreSQL business-query acceptance in an isolated synthetic environment. Present evidence separately from SQLite/DP-persistence results. Test invalid cutoff startup fail-closed there as well.
3. Review real Production metadata/ENV without secret values: existing Files/PFX references, GitHub discriminator/purposes, current healthy revision and traffic, company/representative terms, public origin, template/font availability, payment URLs, Brevo sender/account readiness. Current business inputs have not been validated here; synthetic values are never deployment values.
4. Verify a separately authorized synthetic canary using the existing live DP infrastructure can Protect/Unprotect after revision replacement while GitHub compatibility holds. Do not decrypt old personal profiles or import keys. Preserve certificates, all XML IDs and revocations. No current-key proof is fabricated from old metadata.
5. Build/push a reviewed immutable image only after local gates, preserve live configuration and rollback revision; deploy only after explicit Production approval. Apply the two fresh-only controls with the approved cutoff, retain existing GitHub Files/PFX settings and no Assessor certificate Base64. No migrations. Keep all master/Sync/App/verification worker flags at existing approved states.
6. Initially keep master workers OFF. Enabled API with workers OFF queues invitations but does not deliver them through AssessorContractWorker. Therefore it is not a completed email workflow. A separately reviewed Assessor-only/bounded consumer mechanism or full master-worker impact approval is still required; this task did not introduce a new worker switch or diagnostic endpoint. Do not turn on the master gate merely to send onboarding mail.
7. After approved isolated/new-data smoke scope, verify fake/synthetic profile plus email processing and restart, GitHub regressions and healthy revision. Real invitation/email/account creation requires an approved scope. Only then consider fresh-data workflow READY.

## Rollback

Preserve healthy revision/image, configuration snapshot and traffic before rollout. On failure stop the newly approved Assessor processing mechanism and return to the known healthy configuration with Assessor disabled and workers OFF. Do not send work to an older image without the fresh-only guard with workers enabled. Retain cutoff and the full current key ring/PFX/previous certs, including newly generated keys and revocations; never restore a stale ring over current files. Do not undo submitted DB business data or delete pending queues automatically. Review new ciphertext compatibility before any older-provider rollback; healthy infrastructure rollback is not proof that the old image can decrypt new Assessor payloads.

## Final status

- Fresh-data-only design: **FEASIBLE; local implementation and targeted tests PASS**.
- Recovery of four missing historical key IDs: **not required for new records under the accepted isolation policy**.
- Historical automatic processing: guarded when both fresh-only settings are deployed correctly; current Production has not been changed.
- Full new-image Docker startup/restart: **BLOCKED**, not tested after the tool rejection.
- Production cutoff/ENV/canary/consumer approval: **PENDING**.
- Final verdict: **IMPLEMENTED — PRODUCTION BLOCKED**, not READY. No deployment or flag change performed.
