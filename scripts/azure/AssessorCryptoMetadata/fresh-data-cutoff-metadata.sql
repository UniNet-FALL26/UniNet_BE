-- REVIEW/OPERATOR EXECUTION ONLY. No connection string or Production execution embedded.
-- Run in an authorized PostgreSQL client with a read-only credential where possible.
-- A transaction read-only setting is not proof of read-only role privileges.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout = '10s';
SET LOCAL lock_timeout = '2s';

-- Must return all listed columns. Stop on missing/different schema; never adjust by guessing.
SELECT table_name, column_name, data_type
FROM information_schema.columns
WHERE table_schema = 'public' AND
 ((table_name = 'AssessorOnboardings' AND column_name IN
   ('Id','CreatedAt','Status','AutoApprove','SensitiveProfileCiphertext','ProfileTokenExpiresAt')) OR
  (table_name = 'AssessorOnboardingEmails' AND column_name IN
   ('OnboardingId','CreatedAt','SentAt','CancelledAt','PayloadCiphertext','LeaseUntil')))
ORDER BY table_name, column_name;

-- Require both rows, SELECT allowed, and RLS flags false before trusting aggregate coverage.
-- Otherwise STOP for DBA review; do not disable RLS or elevate the role.
SELECT c.relname AS table_name, has_table_privilege(c.oid, 'SELECT') AS select_allowed,
       c.relrowsecurity AS row_security, c.relforcerowsecurity AS forced_row_security
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relname IN ('AssessorOnboardings','AssessorOnboardingEmails');

SELECT transaction_timestamp() AS snapshot_utc,
       count(*) AS onboardings,
       max("CreatedAt") AS maximum_onboarding_created_at,
       count(*) FILTER (WHERE "SensitiveProfileCiphertext" IS NOT NULL) AS protected_profiles,
       count(*) FILTER (WHERE "Status" = 0) AS invited,
       count(*) FILTER (WHERE "Status" = 0 AND "ProfileTokenExpiresAt" > transaction_timestamp()) AS unexpired_invited,
       count(*) FILTER (WHERE "Status" = 3) AS awaiting_approval,
       count(*) FILTER (WHERE "Status" = 3 AND "AutoApprove") AS pending_auto_approval,
       count(*) FILTER (WHERE "CreatedAt" > transaction_timestamp()) AS future_created_at,
       count(*) FILTER (WHERE "CreatedAt" >= transaction_timestamp() - interval '10 minutes') AS recently_created
FROM public."AssessorOnboardings";

SELECT count(*) AS emails, max(e."CreatedAt") AS maximum_email_created_at,
       count(*) FILTER (WHERE e."SentAt" IS NULL AND e."CancelledAt" IS NULL AND e."PayloadCiphertext" IS NOT NULL) AS pending_protected_emails,
       count(*) FILTER (WHERE e."LeaseUntil" > transaction_timestamp()) AS active_leases,
       count(*) FILTER (WHERE o."Id" IS NULL) AS orphan_emails,
       count(*) FILTER (WHERE e."CreatedAt" > transaction_timestamp()) AS future_created_at,
       count(*) FILTER (WHERE e."CreatedAt" >= transaction_timestamp() - interval '10 minutes') AS recently_created
FROM public."AssessorOnboardingEmails" e
LEFT JOIN public."AssessorOnboardings" o ON o."Id" = e."OnboardingId";

SELECT "Status" AS status_code, count(*) AS records, max("CreatedAt") AS maximum_created_at
FROM public."AssessorOnboardings" GROUP BY "Status" ORDER BY "Status";

-- Only counts, no statements, identities or query text. Active sessions do not prove writes;
-- zero sessions does not prove future writer exclusion.
SELECT count(*) FILTER (WHERE state = 'active') AS other_active_sessions,
       count(*) FILTER (WHERE state = 'idle in transaction') AS other_idle_transactions
FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid();
COMMIT;

-- This file cannot prove that no writer crosses a future boundary. Establish an approved
-- onboarding write-quiescence window and repeat the snapshot in a NEW transaction.
-- Choose a fixed UTC cutoff strictly greater than both observed CreatedAt maxima,
-- allowing for verified application clock skew and any delayed/in-flight commits.
-- Before enabling work, run the parameterized verification in the rollout report with
-- the operator-approved cutoff. Never derive or refresh the cutoff at application startup.
