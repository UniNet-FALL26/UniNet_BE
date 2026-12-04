# Assessor Data Protection Option B

Subsequent decision: the operator accepts leaving six historical profiles unrecoverable and requested a fresh-data-only rollout. See [fresh-data rollout evidence and gates](UNINET_ASSESSOR_FRESH_DATA_ROLLOUT_20261201.md). Historical recovery is no longer a prerequisite for **new** work if exclusion is verified; this earlier report remains the record of the original Option B tests. Application worker selection now has the optional cutoff controls documented in that follow-up.

Status: **IMPLEMENTED — PRODUCTION BLOCKED**. Local source/test work only. No Azure operation, Production DB query, real key/certificate read/import/transfer, flag change, migration, commit or push.

## Root cause and change

Old [Program registration](../../UniNet.API/Program.cs) called AddDataProtection again, then on Assessor enable selected PostgreSQL and `SetApplicationName("UniNet")` for the global provider. Missing Assessor certificate Base64 failed startup; even supplying it could redirect GitHub's provider and change its discriminator.

New [AssessorDataProtectionProvider](../../UniNet.API/Services/AssessorDataProtectionProvider.cs) owns a separate service provider and certificate lifetime. It uses legacy ApplicationName **UniNet**, while the original global GitHub provider remains **UniNet.GitHubIntegration**. Assessor reuses existing GitHub filesystem path/PFX/password and previous certificate list. Existing explicit Assessor KeyRingPath remains an optional legacy directory override, never a global override; none is added for Production.

The [registration helper](../../UniNet.API/Services/AssessorDataProtectionProvider.cs) supplies the dedicated provider to all three consumers: AssessorOnboardingService (profile encryption), AssessorContractTasks (profile decryption), AssessorContractSecrets (email queue encryption/decryption). Existing business constructors and purpose strings remain unchanged. Disabled onboarding retains prior global-provider dependency behavior without requiring certificate configuration just to start; enabling chooses the dedicated legacy discriminator. No fallback tries multiple discriminators or silently treats decryption failures as success.

Program delegates to that registration and no longer automatically registers a PostgreSQL repository. The old explicit `import-onboarding-key-ring` maintenance command and repository class remain untouched for historical recovery; do not run them as part of this fix. Existing migrations are not changed or executed.

### Fail-closed behavior

Enabled registration requires an absolute existing directory with at least one key XML filename and a currently valid RSA PFX/private key from existing GitHub configuration; previous configured private certs must load. No replacement empty ring is initialized during validation. Errors omit paths, passwords and inner exceptions. A nonempty directory and valid certificate do **not** prove all existing XML can be decrypted, that historic IDs are present, or that mount permissions are correct; compatibility remains a rollout gate. Normal DP key rotation after successful startup remains enabled; this is not a production-key creation test.

## ENV contract

No new Assessor-specific certificate ENV is required. Keep current GitHub key path, PFX path/password secretRef and previous certificates unchanged. Production target provided by operator: `/mnt/uninet-dp/keys`, `/mnt/uninet-dp/certs/uninet-dataprotection.pfx`. Do not add Assessor KeyRingPath to work around startup.

The requested Enabled/PublicBaseUrl/MailProvider/Brevo sender/key/company/representative/contract terms continue through unchanged options/validators. Existing default template/font behavior is unchanged. Payments Verification ReturnUrl/CancelUrl and general ReturnUrl/CancelUrl remain independent and unchanged. No fake business inputs are generated. File/template/font/business validation can still reject incomplete configuration; the fix does not bypass it.

## Test evidence

1. Release solution build PASS (incremental run:1 existing unused-parameter warning,0 errors). Earlier Docker publish reports existing warnings; no zero-warning claim.
2. New [registration tests](../../UniNet.Tests/AssessorDataProtectionRegistrationTests.cs) cover Enabled without Base64, separate discriminators, old synthetic profile/email/GitHub ciphertexts across provider restart, wrong purpose/app rejection, empty-ring rejection, missing certificate diagnostics, disabled startup, real DI consumers and fake Brevo dispatch after DI restart, and missing-key rejection. No Production plaintext.
3. [Synthetic harness](../../scripts/azure/DpAssessorCompatibility/README.md): disposable PostgreSQL16 on internal Docker network, synthetic table/ciphertexts and owned volume; seed container exit0, separate verify container exit0, verify restart exit0. Three-purpose legacy compatibility and negative checks PASS. UID/GID1654:1654, directory0700/PFX0600 observed.
4. Current Dockerfile built local image `uninet-assessor-option-b:20261201`, linux/amd64, user1654. Build's local manifest index digest `sha256:525959c707c3fb55c516cd323db727f78330fa56fd303c2b26e9a3405d081706`; this is not a pushed/verified registry digest.
5. Full Backend container Production-mode startup with Assessor Enabled=true, synthetic shared Files/PFX paths, no Base64, fake Brevo config, master/workers/GitHub OFF: startup logs show Application started; `/health`200 queried from isolated fixture network. Restarted the API test container and health200 again. Host-port request on the internal-only network was unavailable, so not claimed as host-network verification. Docker RestartCount0 is not used as manual restart evidence; command result/StartedAt and health prove the executed manual restart.
6. Final targeted regression: **158 tests,157 PASS,1 FAIL,0 skipped**. All six new registration/DI/crypto tests PASS. Contract V2/PDF, invitation/approval/email workflows, GitHub certificate persistence/rollover, Google login/JWT and PayOS/payment tests included. Failure: TransactionTests.RepeatedWebhookIsIdempotentAndStaleStatusDoesNotDowngradeSuccess expects no VerificationAssignments after successful webhook, but an assignment exists. The same single test was built/run against an isolated archive of unchanged HEAD8c04a67 and FAILS at the same line163/assertion. Confirmed pre-existing, unrelated to DP; no Payments logic/test changed to hide it.

Scope limits: SQLite is used for full business consumer fixtures; the PostgreSQL harness tests persistence of synthetic protected payloads, not full onboarding acceptance against PostgreSQL. No Azure SMB rehearsal was executed here. No real Brevo mail, OAuth consent, Google login or PayOS transaction created.

## Historical Production compatibility blockers

- Operator states old Assessor discriminator UniNet and GitHub discriminator UniNet.GitHubIntegration. New code preserves these exactly. Discriminator cannot be established from ciphertext header/key ID alone.
- Legacy fixture with the correct keys/certificate passes; wrong/missing keys reject. This does not prove the actual Production ring contains keys for all profile/queue ciphertexts.
- Previous inventory reported six Assessor profile ciphertexts referencing four missing IDs. It is historical evidence only; no current Production DB inventory/decryption done now.
- Key IDs/material, revocations, old certificate coverage and live ring membership must be checked through separately approved metadata/compatibility work. If any Assessor data was written using PostgreSQL or another discriminator, recover its exact keys/certs/provider provenance before activation; do not reset/import/guess/fallback.
- Shared Files/private certificate trust boundary and accessibility must be verified on Azure. Existing PFX identity/password is not changed. Old private decrypting certificates must survive any rotation.
- New XML encryption protects new keys; imported existing XML is not automatically rewrapped. Existing stored PDF/text are not encrypted by this change; DB/backup/access controls remain required.

Do not deploy this image or enable workers merely because Enabled startup synthetic PASS. Worker decrypt failures could consume retries/cancel queued emails. Keep the healthy Production revision and flags unchanged until historical compatibility, full config and rollback are reviewed.

## Deployment preparation only

Source changes require a new immutable Backend image; the local test image is not published. After blockers pass: build from reviewed commit/tree, pin registry digest, fresh Azure baseline, preserve existing identity/secrets/mounts/CORS/resources/flags, deploy approved image only, verify GitHub and Assessor canaries before activation. No migration is required by this fix. Do not revert the shared Files ring to an old backup on rollback; retain new keys/revocations/certs and restore compatible image/configuration. No deploy command is executed or feature enabled here.

Changed source: Program.cs and new provider/registration helper. Added tests and standalone synthetic harness/docs. Domain, Application business services, purposes, database schema and GitHub protector are unchanged.

## Final local cleanup and review

Reviewed DI routing and isolated provider disposal/certificate ownership; all three Assessor consumers receive the dedicated provider when enabled. Tests validate real service resolution using ValidateOnBuild/ValidateScopes and processing a persisted queue through a fresh DI instance. No global discriminator/repository mutation remains in the normal Assessor startup branch. Source purpose strings and cryptographic payload logic are unchanged.

Removed only owned synthetic containers uninet-assessor-dp-fixture-api/db/seed/verify, the owned fixture network and synthetic key volume after successful checks. Ownership labels and expected mounts checked first. Local test image retained; no Docker Hub publication. No existing E2E containers/databases, Production resource, XML, PFX or backup touched. git diff --check PASS. No migrations edited. Historical Production readiness remains BLOCKED despite synthetic PASS.
