# Assessor Production crypto metadata inventory

Standalone .NET8 console app; only package dependency Npgsql8.0.6, matching the existing isolated inventory tooling. No reference to UniNet API/Application, Data Protection, certificate loaders, providers, hosted services, migration or import commands. No runtime configuration changes to Backend.

**Current Production assessment: UNKNOWN; NO-GO for historical worker activation until evidence is collected and compatibility separately verified.** This tool has not been run against Production. The operator-supplied Files key ID is not automatically treated as a complete ring.

## Build and synthetic tests

From Backend root:

```powershell
dotnet build scripts/azure/AssessorCryptoMetadata/AssessorCryptoMetadata.csproj -c Release
dotnet scripts/azure/AssessorCryptoMetadata/bin/Release/net8.0/AssessorCryptoMetadata.dll --self-test
python scripts/azure/AssessorCryptoMetadata/test_disposable.py
```

Self-test performs112 assertions, including a literal mixed-endian GUID fixture,27/28-char prefix decoding, magic bytes, invalid alphabet/padding/noncanonical encoding/empty GUID/truncation and100 roundtrips. No database connection. Integration tests provision only an owned local PostgreSQL16 Docker container with loopback random port and synthetic constants; do not load any ENV file. They cover missing credential/authorization/schema, empty values, repeated payload references, absent/present key table, encrypted markers, duplicates, revocation/unknown records, missing IDs, read-only credential, RLS detection and unchanged row counts. Docker fixture is removed after ownership-label verification. Python/psql are needed only on the developer test environment, not on the Production container.

Publish a portable framework-dependent distribution:

```powershell
dotnet publish scripts/azure/AssessorCryptoMetadata/AssessorCryptoMetadata.csproj -c Release --self-contained false -p:UseAppHost=false -o D:/uninet/artifacts/assessor-crypto-metadata-20261201
```

Transfer the complete published directory (DLL/deps/runtimeconfig/Npgsql dependencies), not just the main DLL. .NET8 runtime is required. No Docker image or Azure revision is deployed by these commands. The published folder must not include .env, PFX, PEM, key XML or connection files.

## Authorized execution conditions

Use an **isolated authorized .NET8 environment**, preferably with a dedicated SELECT-only PostgreSQL credential already supplied through a platform secret/environment mechanism. The only credential source is `ConnectionStrings__UniNet`; no root/E2E ENV loader, command-line connection string, file upload, interactive credential print or password fallback.

- Exact expected database/host/resource must be verified by the operator before execution; tool output deliberately omits host, database, username and connection string.
- Do not request/export the existing `neon-connection` value just to run the tool. Use an existing authorized environment that already injects it, or have an authorized administrator configure an isolated environment with read-only credentials through the approved secret channel.
- The Healthy production container having dotnet does not mean the tool/dependencies are present. This task does not copy tools into it or create an execution environment. No command here changes revision12, its secrets or workers.
- If permissions, trust, secure injection or network access are unavailable: STOP. Do not create roles, RBAC, SAS, resources or grant access automatically.
- Remote PostgreSQL connections require `SSL Mode=VerifyFull`; certificate verification is never disabled. Loopback-only disposable tests can use non-TLS. Connection Options, passfile, client-certificate/private-key/root-certificate file overrides and PersistSecurityInfo are rejected. The tool does not access PFX/private keys. Use the default platform trust store; unsupported trust requirements are a blocker, not an insecure fallback.
- Prefer short-lived, dedicated read-only access. With existing write-capable credentials, the session default and transaction are read-only, but **database privileges are not downgraded**; output states NOT_ATTESTED_MAY_HAVE_WRITE_PERMISSIONS.

Once the published files are present and ENV securely supplied, Bash command:

```bash
dotnet /approved-tool/AssessorCryptoMetadata.dll \
  --authorized-read-only \
  --known-file-key-id 6b3773e3-a53d-4168-afe1-a332af064188
```

The file path is an operator-chosen installation path, not a claimed existing container location. Arguments contain only public metadata. The command does not inventory Files; key IDs must come from a separately reviewed operator inventory. To pass multiple IDs, repeat `--known-file-key-id`. **Do not append `--file-inventory-complete` merely because one known key exists.** Use that flag only after exhaustive authoritative Files inventory, including scope/revocation review; without it, absent IDs are labeled not in an incomplete inventory, not definitively lost.

Do not run through `dotnet UniNet.API.dll`, import-onboarding-key-ring or application startup. Do not start workers. No key recovery/transfer/decryption is part of this tool.

## Read-only protocol and bounded reads

1. Explicit authorization flag; ENV-only credentials; no automatic retries.
2. Pooling disabled,10-second connect/command/statement timeout,2-second lock timeout,90-second total deadline. Session default_transaction_read_only=on; RepeatableRead transaction explicitly SET READ ONLY and verified by SHOW. Rollback on completion; connection disposal rolls back failures.
3. Verify public base tables/column types using information_schema, then SELECT privileges and row_security_active. Missing/incompatible columns/permission/inventory-filtering RLS stop the run. No partial success report.
4. Profile dataset: all nonempty SensitiveProfileCiphertext values. Email datasets: pending (unsent/uncancelled, including expired/leased rows), sent residual and cancelled residual. Null/empty rows counted separately.
5. PostgreSQL evaluates full-text Base64Url alphabet/length shape internally; client receives only <=28-character prefixes and aggregate counts, never full ciphertext. Prefix decoder verifies magic09f0c9f0, canonical Base64Url and .NET little-endian GUID fields. Magic/key ID are unauthenticated header metadata; this is not payload authentication/decryption.
6. DataProtectionKeys existence verified with to_regclass. If present, query only server-derived key-ID/encryption/revocation markers and counts. **Xml/FriendlyName/full row contents never selected into output/client.** SQL examines XML text server-side without XML parsing/DTD/entity expansion. Regex candidates do not prove valid XML, encryption strength, certificate identity, or exact revocation applicability. Oversized/unrecognized XML becomes unknown metadata. Max1000 header/key groups; exceeding the cap stops rather than truncating silently. Values >1MiB or invalid headers are unknown.
7. Missing IDs checked separately against operator Files IDs and PostgreSQL candidates; duplicate IDs in key-store rows are reported. Repeated references to a key in business ciphertext are normal. No KeyRing/PFX/certificate/private key or actual XML content is read on the filesystem.

Only fixed whitelisted table/column SQL is composed; user-controlled Files IDs never enter SQL. Dynamic schema guard table names are parameters. No full response/provider exception is logged. Error category and stage only; no SQL detail/credential/ciphertext snippets. Use default tracing/logging-free process configuration; do not enable Npgsql parameter logging or instrumentation that captures credentials.

## Assessment and exit codes

| Exit | Meaning |
|---|---|
|0|Inventory complete, no detected blocker; overall UNKNOWN, never a decryptability GO|
|1|STOP: schema/permission/TLS/auth/timeout/limit/config failure; results discarded; assessment UNKNOWN|
|2|Inventory complete but NO-GO markers: unknown headers/XML metadata, duplicate keys, revocation candidates, or required IDs absent from an explicitly complete Files inventory|

Even an ID present in Files is only CONFIRMED METADATA MATCH (OPERATOR ID ONLY). Key bytes, revocations, certificate compatibility and discriminator are not attested. PostgreSQL provenance is UNKNOWN: the source table has no import-time/application-discriminator provenance column. Presence there does not show migration to Files occurred. Tool never returns overall GO for historical processing.

Missing database privileges and connection/transport failures are safely classified; not all connection failures can be conclusively distinguished without provider/operator diagnostics. Never paste raw exception messages to resolve them.

## Example sanitized output (illustrative, not Production evidence)

```json
{
  "status": "METADATA_INVENTORY_COMPLETE",
  "assessment": "UNKNOWN",
  "readOnlyTransactionVerified": true,
  "credentialPrivileges": "NOT_ATTESTED_MAY_HAVE_WRITE_PERMISSIONS",
  "fileInventoryComplete": false,
  "datasets": [{
    "dataset": "AssessorProfiles",
    "totalRows": 2,
    "emptyRows": 0,
    "ciphertextRecords": 2,
    "unknownHeaders": 0,
    "keys": [{
      "keyId": "00112233-4455-6677-8899-aabbccddeeff",
      "records": 2,
      "fileMetadata": "CONFIRMED METADATA MATCH (OPERATOR ID ONLY)",
      "provider": "UNKNOWN LEGACY PROVIDER",
      "decryptability": "REQUIRES AUTHORIZED DECRYPTION TEST"
    }]
  }],
  "decryptionPerformed": false,
  "rowsModified": 0,
  "filesystemKeysRead": false,
  "keyMaterialExported": false
}
```

Example is abbreviated; actual output also includes email groups, PostgreSQL record metadata and missing-ID arrays. Key IDs/counts are metadata, not PII, but should still be kept in the authorized operations channel. No persistent output file is created; do not enable shell transcription/stdout redirection to a public artifact. No production execution occurred during implementation.
