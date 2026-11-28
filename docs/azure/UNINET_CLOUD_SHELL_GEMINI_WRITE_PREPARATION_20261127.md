# Gemini Cloud Shell write transport — prepared, not executed

## Status and scope

- **Cloud Shell read preflight: PASS at the user-reported run.** This is operator-provided evidence, not an agent-run check or proof of staging.
- **Cloud Shell write transport: local fixtures only; NOT live-tested.** Fresh checks are mandatory during execution.
- **Gemini: NOT_STAGED based on last verified state.** This preparation made no new Azure calls or mutations and does not assert freshly observed Azure state.
- Root `.env` is the sole credential source. No actual credential was encrypted, transferred or printed during preparation. All test payloads/keys were synthetic.
- Approval outstanding: Cloud Shell transport, private local transfer-key creation, encrypted transfer, semantic listSecrets reads, and exactly one Gemini PATCH. No approval for any later group or runtime rollout is implied.

## Files and packaging

Cloud Shell needs the first two code files; the third file provides the required package self-check before use:

1. [cloud-shell-gemini-write.py](../../scripts/azure/cloud-shell-gemini-write.py): init/preflight/execute/inspect CLI, fixed ARM targets and single-submit HTTP transport.
2. [gemini_secure_stage.py](../../scripts/azure/gemini_secure_stage.py): encryption, locks, durable journal and read-only reconciliation.
3. [test_gemini_secure_stage.py](../../scripts/azure/test_gemini_secure_stage.py): synthetic-only self-check (the first two are sufficient to run; this third verifies the package).

Windows additionally uses [seal-root-gemini.py](../../scripts/azure/seal-root-gemini.py) with the same core module. It is not uploaded to Cloud Shell and has no Azure client. The bundle contains code/tests/instructions only: **no `.env`, PEM, API key, token, production backup or ciphertext generated from a real credential**.

Dependency: Python 3.9+ and `cryptography`; local fixture run used Python 3.13.1 with cryptography 46.0.6. Cloud Shell package availability is not assumed. Test with the commands below; if missing, stop and arrange a reviewed local dependency install in the existing shell, never create Azure resources/storage to make it work.

## Security review

### Transfer and trust

Cloud Shell init first checks live ARM, then creates exactly one fixed private directory `~/.uninet-gemini-stage-20261127r1` (0700) and RSA-3072 wrapping key/HMAC key (0600). It refuses an existing directory. No Azure key, identity, role, SAS, Key Vault or Cloud Shell backing storage is created. The private wrapping key is an ephemeral **transport key**, not an application/production Data Protection key.

Download only `transfer-request.json`. Compare its SPKI SHA-256 fingerprint against the fingerprint printed in the authenticated Cloud Shell session. Windows requires that independently observed fingerprint as an argument. It reads only Gemini__ApiKey from the fixed root file into RAM, preserving last-occurrence semantics, and rejects missing/empty input. It does not fall back to E2E.

Windows generates a fresh AES-256 key and 96-bit nonce, encrypts with AES-GCM (full tag), and wraps the AES key with RSA-OAEP-SHA256. Authenticated associated data includes exact subscription, full app resource, secret name, baseline revision, schema, algorithm, source variable, fresh operation UUID/challenge and expiry. The RSA OAEP label also binds that request. Only encrypted envelope JSON is written outside Git using exclusive creation. Request validity is 24 hours; expiry blocks mutation but not authenticated read-only reconciliation.

Copy the **envelope SHA-256 printed by the local sealing helper** into the Cloud Shell command. This is a digest of randomized ciphertext, not the API key. Do not obtain the expected hash solely from the uploaded file: the independent local digest binds the intended sender output. Public-key encryption alone does not authenticate a sender; this independently verified digest is mandatory. Public fingerprint alone is not a secret authentication factor. Both trusted operator channels are required.

Production values from listSecrets remain in RAM. The journal stores a keyed HMAC of the six old secret objects, using a separate random 0600 key, permitting preservation verification after a crash without recording values or unkeyed credential hashes. The runtime configuration snapshot stays in RAM; only its digest is saved. No token/body/exception text is printed.

### One attempt, drift and limits

- Fixed local operation lock, create-only event files, file and directory fsync on Linux. The write intent must persist before the HTTP request. Lock survives failure; no automatic delete/reset/retry.
- Exact old-name set required; candidate absent/unreferenced across all revision templates and app config; complete enumeration; baseline latest/ready and only active revision Healthy; one ready/started replica with restart count zero; core refs and OFF flags; no mounts; health 200; no active RG deployments.
- Immediately repeat runtime and all six secret-value comparisons before intent. Only a `properties.configuration.secrets` PATCH is constructed; complete prior entries carried forward with one new candidate. Unknown secret fields, duplicate names, Key Vault references or unavailable plaintext old values fail closed in this version.
- urllib HTTP with default validated TLS context, no redirects or retry policy. At most one PATCH call per controller and per durable operation. Error responses are withheld; timeouts/interruptions remain uncertain until inspection.
- PASS requires all seven returned secrets equal the expected merged objects in RAM and unchanged runtime/revision/replica metadata with health 200. A 202/200 response alone is insufficient; eventual read lag can cause STOP rather than false PASS.
- Cloud Shell lock cannot prove the Windows lock is absent. Windows helper checks it and the Cloudinary STOP record without modification; execution additionally requires explicit `--windows-journals-verified` after fresh operator/agent verification. Do not execute both controllers.
- No claim of globally atomic CAS: another operator can race a PATCH between reads. `--exclusive-window-confirmed` is required; no competing operator/deployment may operate during the window. No usable ETag concurrency guarantee is assumed.
- Cloud Shell local state loss, expired requests, lost wrapping/HMAC keys or tampered baselines are blockers; do not initialize another operation or delete history to continue. Candidate existence also blocks any new seed/write attempt.
- Cryptographic protection does not defend a compromised Windows/Cloud Shell account. Python memory is not guaranteed securely zeroized; no transcript/debugging/core dumps should be enabled. Linux permissions/fsync are implemented but need live Cloud Shell confirmation. Windows synthetic tests do not prove Cloud Shell storage persistence.

Crypto API references: [AES-GCM authenticated data and InvalidTag](https://cryptography.io/en/latest/hazmat/primitives/aead/), [RSA/OAEP and key serialization](https://cryptography.io/en/latest/hazmat/primitives/asymmetric/rsa/). No custom cryptographic primitive is implemented.

## Step-by-step procedure — only after transport approval

### 1. Upload code, verify bundle and self-check

Use the existing authenticated private Cloud Shell upload. Compare bundle SHA-256 with the handoff value before extraction. Do not create Cloud Shell storage/resources. Commands below contain no credentials:

```bash
sha256sum "$HOME/cloud-shell-gemini-write-prepared.zip"
python3 -m zipfile -e "$HOME/cloud-shell-gemini-write-prepared.zip" "$HOME/uninet-gemini-write-code"
cd "$HOME/uninet-gemini-write-code"
python3 -c 'import sys, cryptography; print(sys.version.split()[0], cryptography.__version__)'
python3 -m unittest discover -s . -p test_gemini_secure_stage.py -v
python3 cloud-shell-gemini-write.py preflight
```

Fixtures use a separate temporary directory with synthetic keys, never the operation state path. No Azure calls from tests. Require tests and fresh preflight PASS.

### 2. Create private transport state

```bash
umask 077
python3 cloud-shell-gemini-write.py init
```

Require `LOCAL_TRANSFER_REQUEST_CREATED`. Record the displayed public fingerprint and operation ID. Privately download **only** `~/.uninet-gemini-stage-20261127r1/transfer-request.json`. Never download wrapping-key.pem or preservation-hmac.key. If init is interrupted or state exists, STOP; no automatic re-init.

### 3. Seal on Windows from root

Save the public request outside Git, for example in the existing protected artifacts directory. Independently confirm its fingerprint from the Cloud Shell output. Replace the non-secret fingerprint placeholder in this command:

```powershell
python D:/uninet/UniNet_BE/scripts/azure/seal-root-gemini.py `
  --request D:/uninet/artifacts/production-integrations-20261127/transfer-request.json `
  --expected-fingerprint <FINGERPRINT_FROM_AUTHENTICATED_CLOUD_SHELL> `
  --output D:/uninet/artifacts/production-integrations-20261127/gemini.envelope.json
```

The output contains only operation ID, envelope SHA-256 and guard results. The actual API key is never an argument or printed. Output must be new; do not overwrite a previous envelope. No true source credential was used by the agent during this preparation.

### 4. Upload encrypted envelope and execute once

Upload only `gemini.envelope.json` via the private authenticated Portal channel. Recheck Windows original journal unchanged and no Gemini Windows operation lock, confirm exclusive deployment window, then use the **local sealing output** digest:

```bash
python3 cloud-shell-gemini-write.py execute \
  --envelope "$HOME/gemini.envelope.json" \
  --expected-envelope-sha256 <HASH_FROM_WINDOWS_SEALING_OUTPUT> \
  --approve-one-gemini-patch \
  --exclusive-window-confirmed \
  --windows-journals-verified
```

Do not run this command until Cloud Shell write-transport approval is explicitly given. The prior Windows-controller approval does not authorize this invocation automatically. The script does fresh reads during this execution; old preflight output is not consumed as authorization or readiness evidence.

Expected terminal success: `PASS_STAGED_UNBOUND`, one PATCH, six old values preserved, candidate matching the decrypted root-derived envelope, runtime unchanged. No environment binding or feature E2E is claimed.

## Recovery — no replay

Any error, interruption or missing terminal output: do not repeat execute. Do not delete or rename the state directory, lock, events or envelope. Do not rerun Windows sealing just to evade an operation. Check only sanitized output and known metadata.

If `baseline.json` and transport files exist, use:

```bash
python3 cloud-shell-gemini-write.py inspect \
  --envelope "$HOME/gemini.envelope.json" \
  --expected-envelope-sha256 <HASH_FROM_WINDOWS_SEALING_OUTPUT>
```

Inspect performs semantic listSecrets reads and metadata GETs only; it compares old-value HMAC, envelope value and runtime baseline without local journal writes. It accepts expiry for authenticated inspection only. `geminiPresent=true` plus matching proofs resolves persisted output; it does not rewrite the original STOP or authorize another PATCH. `geminiPresent=false` likewise does not authorize replay after an uncertain request.

If baseline is absent, inspect stops: preserve the local events and perform the existing read-only metadata preflight. Absence before a write intent is evidence of a prewrite stop, but if the journal/state itself is lost the prior write outcome remains unresolved. If candidate is present, six-secret preflight will intentionally reject; obtain scoped metadata reconciliation rather than modifying it to pass. No root cause should be inferred from an absent record alone.

No cleanup is automatic. After terminal outcome and review, separately authorize removal of the ephemeral wrapping/HMAC keys and encrypted envelope, retaining safe journal/report evidence. Deleting those keys before reconciliation prevents restoring the plaintext envelope or old-secret proof.

## Exact authorized mutation proposal

`PATCH https://management.azure.com/subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.App/containerApps/uninet-backend-api?api-version=2024-03-01`

Only `properties.configuration.secrets`: preserve six existing entries and append `{name: uninet-gemini-apikey-20261127r1, value: <RAM only>}`. Never literalize that placeholder into a request. No other body fields; no revision, image, traffic, env binding, scaling, volume, DP, database, provider activation, OAuth, email or later-group operation.

## Local validation

25 unittest methods, including nine subcases for actual adapter guard scenarios: crypto roundtrip; wrong fingerprint/hash/destination/challenge; corrupted ciphertext rejected with InvalidTag; truncated envelope; expiry; old/new secret mutation; interruption/uncertain write; read denial; lock/replay; init collision; failed intent fsync path prevents submission; journal redaction; private-mode/symlink checks; actual HTTP adapter timeout sends once; exact URL/body rejection; redirect rejection; worker/revision/secret/volume/restart/deployment/reference guards. All fixtures use synthetic data.

These are local tests. Cloud Shell execution, Linux filesystem durability, installed dependency availability and live PATCH remain **NOT VERIFIED**. User-provided earlier read-preflight PASS remains separately recorded; Gemini staging remains NOT_STAGED. No actual transfer request/key/envelope was created in the fixed production operation directory during this task.
