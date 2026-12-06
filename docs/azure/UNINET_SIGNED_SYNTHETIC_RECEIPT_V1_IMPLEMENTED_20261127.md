# UniNet — Signed synthetic receipt v1 implementation

**READY FOR SOURCE/BUNDLE REVIEW. Azure job/secrets/A/B NOT RUN.** This closes the approved local implementation/preparation scope, not live Azure persistence acceptance.

## IMPLEMENTATION

New separate [synthetic project](../../scripts/azure/DpSignedRehearsal/Program.cs) and [project file](../../scripts/azure/DpSignedRehearsal/DpSignedRehearsal.csproj) preserve the legacy executable/image. No Backend/EF/database/production key reader dependency.

Receipt contract v1: closed JSON envelope `algorithm=ES256-P1363`, `payload`, `signature`; unknown/duplicate fields, unsupported schema, partial/missing data and non-boolean check results rejected. Signature is ECDSA P-256/SHA-256 with fixed-width P1363 encoding over recursively key-sorted UTF-8 JSON. Cross-language .NET → Python verification tested.

Payload fields: `schemaVersion`, fresh `runId`, `phase`, phase-specific public nonce `challenge`, Azure-generated `executionId` (execution name), random `processInstanceId`, full immutable `imageDigest` reference, `artifactManifestDigest`, `seedReceiptDigest`, runtime discriminator and closed required `checks`. The execution name is not guessed: controller binds it to **the complete ARM resource ID** returned by start and verifies that exact resource/template. Built-in Azure job/execution names are required and cannot be explicitly overridden in the reviewed job env.

The public phase nonce is distinct from the random plaintext synthetic value used for Data Protection. Neither that plaintext nor its protected payload, key XML, signing key, account key or business data enters a receipt. Public keys are stored independently in the controller journal; no self-declared receipt key accepted.

Seed writes private synthetic state and keys only in `rehearsal/<fresh-32-hex-run-id>/`. Manifest is a canonical map of relative state/key filenames to SHA-256, then hashed again. Verify authenticates the seed signature/context/digest and compares the actual persisted manifest **before** Unprotect, disables automatic key generation, then verifies the unchanged manifest again. B's signed receipt chains A's exact receipt bytes. Wrong purpose/application must specifically raise CryptographicException, not any arbitrary exception.

Both phases perform read/write/create/flush/readback and crypto/negative checks. Linux runtime must independently prove CIFS at the exact mount, UID/GID1654, modes0600/0700 and no symlinks. Directory-FD traversal/openat with O_NOFOLLOW prevents symlink-swap path traversal for synthetic reads/writes. Receipts use create-new temporary file, fsync, renameat2 with RENAME_NOREPLACE, then directory fsync. Unsupported filesystem semantics fail; do not relax them to obtain PASS. Actual Azure SMB semantics remain to be tested.

Windows fixtures are expressly marked `windows-fixture`, with Azure-only checks false. The production controller verifier rejects these as Azure evidence. Two local processes passing does not establish Azure CIFS persistence.

## CONTROLLER / SECURITY

[Versioned controller](../../scripts/azure/cloud-shell-signed-dp-rehearsal.py), [receipt verifier](../../scripts/azure/signed_dp_receipts.py), [HTTPS/FileREST transports](../../scripts/azure/signed_dp_transport.py).

- Default invocation: local fingerprint/dependency check only, no Azure calls. `--capabilities`/`--inspect` are read-only; `--execute` requires separate explicit `--approve-synthetic-job-secrets` and receipt-read opt-in. No live execution invoked by this task.
- Fresh Production/storage/registration/read-authorization/competing-operation guards. No Log Analytics dependency. Direct job PUT applies the reviewed one-resource properties; it does not create an extra ARM deployment resource. Legacy deployment names and old/new operation journals are still reconciled.
- New run ID/challenges and **separate phase keypairs** created only for an approved execution. Private PKCS8 key travels in RAM over authenticated HTTPS into a synthetic job secret; env uses only `secretRef`. No private key in image, templates, argv, logs, journal or Azure Files. Verify configuration replaces the seed secret with its own phase secret. No Production secret retrieval or reuse.
- Journal intent fsynced before each mutation, start ID recorded immediately from the real response. No automatic write/start retry or resume. Existing journal or legacy receipt blocks a new run. Unknown outcome requires inspect/durable reconciliation. Receipt/namespace never deleted to bypass this.
- Actual job readback covers digest, command/env, volume/options/resources/timeout/retry/secrets names. Execution readback covers supported fields; mount evidence is supplied by the signed runtime checks. A and B must be distinct platform execution resources/process IDs; only Succeeded plus verified signed receipt advances. Unexpected concurrent execution blocks start and verify reconfiguration.
- Receipt file/directory names must match the exact execution set; pending/extra/subdirectory/duplicate/stale/mismatched receipts stop. Read-only inspect verifies recorded signatures/ARM execution config and status without changing state or starting anything.

### Receipt read authorization

Implemented route uses **existing** `Microsoft.Storage/storageAccounts/listKeys/action`, resolves the existing approved account key into RAM and performs Shared Key FileREST **GET only**. Before A, an authenticated GET of approved-share metadata must succeed. Client then permits only exact `rehearsal/<run>/receipts/` listing and execution-named JSON reads, bounded64KiB. No key XML/state file download, SAS creation, identity/RBAC/Key Vault, storage write or role assignment.

Important boundary: account-key credentials themselves have account-wide capability; this is **client-enforced read/path scope**, not server-enforced read-only SAS. Do not describe it as a narrowly privileged account key. Anyone who steals controller RAM or can read job secrets remains privileged. If server-enforced scoped credentials are required, that is a new SAS/RBAC decision; this implementation does not create them silently.

Azure data-plane capability was **not verified live**: read-only permission metadata checks were transport-blocked, and no account key was requested by the agent. Future `--capabilities --allow-existing-storage-key-read` must verify existing authorization before execution. Required existing management permissions include app/environment/storage/share/registration reads, deployments read, storage listKeys, jobs read/write/start and execution read. No jobs/listSecrets is needed by this runner. Fail on denial; do not grant new permissions automatically.

### Limits

This is authenticated synthetic evidence, not hardware attestation or protection from a subscription owner/job-secret administrator. Private-key managed strings/heaps cannot guarantee instant zeroization; keys are never intentionally persisted outside platform job secrets. Synthetic state/key XML are persisted privately on the approved share by design and never downloaded as operator evidence. Cloud Shell journal must be downloaded before its ephemeral session ends; public verification keys in that journal are the external trust anchor. Losing that anchor does not authorize trusting a receipt key or rerunning seed.

Linux syscall paths, CIFS no-overwrite/directory fsync, Azure secret injection and FileREST auth are compiled/reviewed but **not live Azure-tested**. Their first real test remains the separately approved A/B rehearsal; failure must stop. Existing legacy Assessor key compatibility remains unresolved.

## IMAGE

- New tag: **signed-v1-20261127-000306-94c6904ea9-dc36b7**.
- Verified image: **docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:13a9da8c40ef5bc785076a17cc94b6a09bbb822c695a72c68dee9c2ed215dcff**.
- Registry anonymous manifest/config/application-layer downloads and SHA-256 PASS; Linux amd64, user1654:1654, expected signed executable. Actual application assembly SHA-256 equals the daemonless published build. Five app-layer entries checked; no credentials, backups, fixtures/state/key XML included. Base-layer contents were not independently downloaded/re-audited.
- Old digest **7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e** and existing tags were not overwritten.
- First publish attempt failed. Exact new tag reconciliation returned explicit404; local archive build passed. Only after that absence checkpoint a second attempt to the same absent tag succeeded. No blind retry or registry/credential switch. Source hash `94c6904ea9fe2b3695064700e329e809ab4287a7cb06b3f6bfce702c589f307e`.
- [Publisher](../../scripts/azure/publish-signed-dp-image.ps1) and [registry verifier](../../scripts/azure/verify-signed-dp-image.ps1) are separate signed-tool utilities; Production registry configuration untouched.

## TEMPLATES / BUNDLE

[Seed v1](./DpRehearsal.signed-v1.seed.20261127.arm.json), [verify v1](./DpRehearsal.signed-v1.verify.20261127.arm.json), [fingerprint manifest](./signed-dp-bundle.v1.json), [local generator](../../scripts/azure/prepare-signed-dp-bundle.py).

One job `uninet-dp-rehearsal`, SEA/environment unchanged, Manual/.5CPU/1Gi/120s/retry0/parallelism1. Mount options unchanged. Templates contain public parameter expressions and signing secretRefs only, **no actual private value**. They are controller-only blueprints, not standalone `az deployment group create` templates: actual signing secret is injected by HTTPS job PUT in RAM. Do not manually add a plaintext signing-key parameter to make a Portal deployment work.

ZIP `cloud-shell-signed-dp-v1-review-20261127.zip` includes controller, two shared Python modules, unchanged registration read-guard helper, two new templates, public manifest, pinned [Python dependency list](../../scripts/azure/requirements-signed-dp.txt). No private key/journal/key backup/account credentials.

### Upload / local self-check only (safe now)

Upload ZIP to existing Cloud Shell; extract into the **existing** runner folder, preserving any old receipt:

```bash
python3 -m zipfile -e "$HOME/cloud-shell-signed-dp-v1-review-20261127.zip" "$HOME/uninet-dp-rehearsal"
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-signed-dp-rehearsal.py"
```

Expected `LOCAL_SIGNED_BUNDLE_SELF_CHECK_PASS; AZURE_CALLS_NONE`. Requires `cryptography==46.0.6`. Controller never auto-installs dependencies. If missing, use an isolated Cloud Shell venv (no Azure resource):

```bash
python3 -m venv "$HOME/uninet-signed-dp-venv"
"$HOME/uninet-signed-dp-venv/bin/python" -m pip install -r "$HOME/uninet-dp-rehearsal/requirements-signed-dp.txt"
"$HOME/uninet-signed-dp-venv/bin/python" "$HOME/uninet-dp-rehearsal/cloud-shell-signed-dp-rehearsal.py"
```

Later, after review, read-only capability/inspection commands are:

```bash
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-signed-dp-rehearsal.py" --capabilities --allow-existing-storage-key-read
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-signed-dp-rehearsal.py" --inspect --allow-existing-storage-key-read
```

These use existing account credentials in RAM, no SAS/role creation. Inspect without the key-read opt-in reports ARM/journal metadata only, not receipt verification. No execute command is prescribed for this preparation task. When live execution is separately approved, `--execute --approve-synthetic-job-secrets --allow-existing-storage-key-read` is the explicit mode; do not run it now. Default/inspect never resume an interrupted write. Download `signed-dp-rehearsal.operation.json` after any real attempt; never remove it or use a new folder to bypass guards.

## TESTS / REVIEW

- .NET synthetic build: **PASS, 0 warnings / 0 errors**, isolated artifacts; signed Linux RID publish/archive also PASS.
- New signed tests: **37 PASS / 0 FAIL / 0 SKIP**. Cross-language signatures, distinct local processes, key persistence, wrong signature/phase key/challenge/execution/digest/run, partial/unsigned/duplicate/missing receipts, bad manifest/membership, path escape/junction, correct cryptographic negative exceptions, CIFS/UID/mode failure guards, secret transport, uncertain writes, drift, read denial, concurrent start/reconfiguration, old receipt guards and changed receipt bytes during read-only inspect.
- Existing Python runner regression: **24 PASS**; legacy template checks **4 PASS**; offline deployment/Production guards **19 PASS**. Final unique total **84 PASS / 0 FAIL / 0 SKIP**, counted once per suite. Repeated intermediate executions are not additional cases.
- Python/PowerShell syntax, legacy/new template fingerprints and bundle local self-check PASS; diff check PASS, existing LF/CRLF warnings only.
- Tests are fixtures, not Azure runtime PASS. No backend-wide tests, migrations or Production data test run. Security review directly checked no secret files/argv/template literals, trust-anchor separation, exact scope, receipt chain, no-follow/no-overwrite, unknown outcomes and immutable image/source match. No third-party external audit claimed.

## AZURE / NEXT

New Azure resources **NONE**. Synthetic signing secrets **NOT CREATED**. A/B **NOT RUN**. Production configuration/database/key-transfer changes **NONE**. Final health **200**; fresh full Production metadata was transport-blocked, **NOT VERIFIED this task**. Storage registration/job permission reads also transport-blocked; prior operator registration success retained as historical evidence, not restated as new live verification.

Remaining gates: user review of source/bundle/new digest; separately authorize synthetic job PUT/signing secrets and exactly one A/B pair, existing-key receipt-read flow; fresh reliable Cloud Shell Production/storage/job/deployment/journal checks and actual receipt-read authorization. If permission is absent, report the exact denied action rather than creating role/SAS/identity. Stop after eventual signed A/B PASS. Plan separate synthetic job/secret/namespace cleanup; do not delete share/account/current backup or transfer Production keys. No new Azure cost-bearing service or logging configuration is proposed.

References: [Job built-ins](https://github.com/MicrosoftDocs/azure-docs/blob/main/articles/container-apps/environment-variables.md), [Azure Files Shared Key](https://learn.microsoft.com/en-us/rest/api/storageservices/authorize-with-shared-key), [Azure Files data-plane authorization](https://learn.microsoft.com/en-us/azure/storage/files/authorize-oauth-rest).
