# UniNet — Updated .env deployment preflight, 26/11/2026

User requested deploy if needed after appending settings. **No Azure config write, new revision or restart performed.** Local .env and business records were not changed. Existing deployment safety gates remain enforced.

## New configuration / compatibility findings

- Appended Assessor Brevo/SMTP settings are present. Brevo sender format validation PASS; sender address and credentials omitted.
- Selected local MailProvider is Brevo, but GET https://api.brevo.com/v3/account returned **403**. No response body/account details logged, no email sent. This does not prove the SMTP-send credential is invalid: permissions/IP restrictions may differ. Provider verification remains unresolved.
- AssessorOnboarding__PublicBaseUrl does not match the Azure backend origin; do not copy it into Azure without correcting the deployment proposal.
- The effective local GitHub callbacks still use old Render URLs, unlike already-correct Azure callback settings. Preserve Azure callbacks.
- Local GitHubApp Enabled/ValidateDeployment and GitHubSync Enabled are true. Existing approved Azure scope requires these OFF; do not import the complete dotenv file.
- Local web return targets point to localhost root, rather than the existing FE /github/callback route. Do not blindly bind them. Existing App enabled-deployment HTTPS guard also remains applicable.
- Windows/local PEM/PFX/key-ring paths are not Linux mounts and must not be copied as working Azure paths.

No raw secret values, sender email addresses, SMTP credentials or connection strings are included here. Root .env was read in memory and not rewritten.

## Runtime metadata blocker: access recovered

Management and WebSocket access worked during this preflight. The prior multiline startup command was rejected by the console proxy. [Probe](../../scripts/azure/probe-runtime-keyring.ps1) now uses standard sh plus fixed stdin metadata commands, disables shell echo before transmitting the script, keeps tokens in RAM, and suppresses non-metadata output. TLS verification remained enabled.

Actual read-only findings:

| Item | Result |
|---|---|
| Current/latest healthy revision | uninet-backend-api--0000003 |
| Replica | uninet-backend-api--0000003-66588fffd9-tfmsk |
| UID / HOME | 1654 / /home/app |
| Candidate directory | /home/app/.aspnet/DataProtection-Keys |
| Candidate keys / distinct IDs | 1 / 1 |
| XML encryption marker detected | 0 keys; presence check only, no key material export |
| Required protected values, fresh Neon READ ONLY transaction | 6 Assessor ciphertexts / 4 key IDs |
| Candidate matches required IDs | 0 |
| GitHub protected values, fresh transaction | 0 |
| Decryption / record writes | None / 0 |
| Authoritative provider / restart proof | Not established / false |

This is a bounded candidate search, not proof that no other key copies exist. No Unprotect operation was called. A zero match does not establish data corruption or permanent key loss; the existing records may require other historical deployment/local keys. Current candidate keys must also be preserved before replacement. No key XML was copied or written to logs.

The previous Portal-only next step is no longer required just to read this candidate metadata. Next crypto work is to locate backups/other historical rings matching the four required IDs, then approve secure key backup/persistence and restore rehearsal. Do not manufacture a verified proof from this scan or reset Assessor rows.

## Deployment decision

No application business-source or image change is necessary simply to consume environment settings. Environment binding changes still replace the Container Apps revision and are blocked by absent restart-safety evidence. The selected mail integration is not verified and its public URL needs correction. Unused SMTP settings should not be deployed alongside the selected Brevo provider without a concrete need.

No blanket dotenv import, worker enablement, callback downgrade to Render, new resource, key export, migration, email, GitHub sync or Contribution action was performed. Cloudinary/other previously prepared groups remain independently available for scoped staging; they were not changed as a side effect of this mail update.

Fresh HTTP: /health **200**; localhost:8081 login OPTIONS still lacks Allow-Origin. Existing workers-off/protected-reference checks PASS. Revision, 16 env entries and protected Neon/JWT/registry references remained unchanged by this task.

## Local changes and verification

- Updated runtime probe transport: standard shell/stdin handshake, discard Task return noise, safe reason codes, sanitized candidate directory output.
- Live metadata probe PASS (no configuration mutation); fresh database key-ID comparison READ ONLY, no decryption.
- Existing local CORS/keyring fixture suite: **10 checks PASS**; Linux fixture setup **BLOCKED** (Docker/image unavailable; no pull/start attempted), suite exits nonzero. Do not reuse the prior 11-PASS count as a new result. git diff --check checked separately.
- No new application test/acceptance phase; no Backend image build/push, commit or production deployment claimed.

Next necessary inputs/actions: resolve Brevo access restrictions/permissions without emailing users; use Azure PublicBaseUrl in a reviewed binding plan; preserve/find required key dependencies before revision replacement. Existing Azure callback values and OFF flags must be retained even though local dotenv differs.

References: [prior CORS gate](./UNINET_SAFE_LOCAL_CORS_GATE_20261125.md), [deployment guide](../../scripts/azure/README.md), [Brevo account authentication check](https://developers.brevo.com/docs/api-key-authentication).
