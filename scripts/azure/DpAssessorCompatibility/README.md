# Synthetic Assessor/GitHub compatibility fixture

Local only. Never supply root/E2E ENV, Production certificates, XML or database credentials.

`Program.cs` accepts only the synthetic modes described here, a fixed `/fixture` volume and fixed internal Docker database hostname `uninet-assessor-dp-fixture-db`. It creates synthetic PFX/keys and stores synthetic protected payloads in a disposable PostgreSQL table. It does not import Production keys or accept arbitrary connection configuration.

Prerequisites: private Docker network, PostgreSQL fixture (user `fixture`, database `synthetic`, password `synthetic-fixture-only`), and a newly created owned volume at `/fixture`, owned by1654 with0700 mode. These credentials are intentionally public test constants; never use them outside this isolated fixture. No database port needs publishing.

```powershell
dotnet publish scripts/azure/DpAssessorCompatibility/DpAssessorCompatibility.csproj -c Release -o D:/uninet/artifacts/assessor-dp-20261201/harness
```

Run seed once and verify in a different container, both as1654:1654 using .NET8 ASP.NET runtime linux/amd64. Mount harness read-only at `/harness`, shared owned synthetic volume at `/fixture`, join only the fixture network; invoke `dotnet /harness/DpAssessorCompatibility.dll seed` or `verify`. Restart the verify container and require another PASS/exit0. Never rerun seed against existing state: it rejects replay.

Checks: legacy `UniNet` Assessor profile/email decrypt with new registration; GitHub `UniNet.GitHubIntegration` remains compatible; wrong purpose and cross-application payloads reject specifically with CryptographicException. PostgreSQL contains synthetic ciphertext only, not a DP key repository. Keys remain on the synthetic volume.

The seed/verify modes alone test local Docker filesystem-volume persistence, not Azure SMB validation, Production historical decryption, or the full business workflow. Additional full PostgreSQL business acceptance modes are described below. Real DI consumers/email queue also have synthetic SQLite fixtures in `AssessorDataProtectionRegistrationTests`; HTTP Brevo requests are intercepted by a fake handler.

## Full fresh-data PostgreSQL acceptance modes

The additional `flow-seed`/`flow-verify` modes in [BusinessFixture.cs](BusinessFixture.cs) use the newly created fixed database `synthetic_business`, not a database supplied through ENV/arguments. `flow-seed` creates it once and fails if it already exists; it runs EF EnsureCreated only there, not migrations. Run these modes using the freshly built Backend image with `--entrypoint dotnet` and the harness mounted read-only, so the real V2 template and Linux font are available under `/app`.

Prerequisite: the `seed` mode above has created the synthetic ring/PFX and the fixture PostgreSQL role is allowed to create this disposable database. `flow-seed` adds unreadable old profile/queue/approval rows and invokes real invite, fake Brevo send and profile submit/PDF generation. `flow-verify` in a different container decrypts the persisted new profile, invokes generation, send and auto-approval selection, and asserts old rows are not leased/retried/cancelled/approved. Running the same verify container again asserts no duplicate notification is sent. The UTC cutoff `2026-01-01T00:00:00Z` is a fixed SYNTHETIC constant, never a Production proposal.

`health` mode is a bounded localhost-only GET to `http://127.0.0.1:10000/health` for execution inside the synthetic API container. It does not accept a target URL. Full API fixtures use Production environment mode, synthetic Files/PFX, master workers OFF and Assessor worker OFF, Brevo dummy configuration, and no certificate Base64. Brevo requests from business modes are intercepted in memory; the API makes no business requests/provider calls. Do not enable its actual worker against the dummy Brevo configuration.

After successful flow verification, run `worker-verify` ONCE in another fixture container. It creates one new synthetic invitation, starts the actual AssessorContractWorker with synthetic DI/fake Brevo, waits for the persisted sent marker with a 20-second deadline, stops the worker, and asserts the historical rows/queue remain untouched. It fails on replay through the existing open-invitation uniqueness guard; do not reset its database to bypass that guard. This directly exercises the background loop; the 36 flag combinations and non-Assessor registration preservation are tested separately in RuntimeWorkerConfigurationTests.

These modes prove local PostgreSQL business persistence, real PDF creation and service-level processing across container processes. They are not HTTP acceptance of authenticated onboarding endpoints, an Azure SMB test, a real Brevo account check or Production historical decryption. See [final readiness evidence](../../../docs/azure/UNINET_ASSESSOR_FRESH_DATA_PRODUCTION_READINESS_20261201.md).

Cleanup only containers/network/volume created by the fixture after checking their names and ownership label. Never reuse/remove `uninet-step2-concurrency`, an existing E2E database, Production Files share or backup. No Azure resources, public image publication or service-provider calls are necessary.
