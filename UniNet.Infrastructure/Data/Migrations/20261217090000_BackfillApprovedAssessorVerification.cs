using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261217090000_BackfillApprovedAssessorVerification")]
public sealed class BackfillApprovedAssessorVerification : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "Users" AS profile
            SET "IsVerified" = TRUE
            FROM "Accounts" AS account
            WHERE profile."AccountId" = account."Id"
              AND profile."IsVerified" = FALSE
              AND account."Role" = 2
              AND account."Status" <> 3
              AND EXISTS (
                  SELECT 1
                  FROM "AssessorOnboardings" AS onboarding
                  WHERE onboarding."AccountId" = account."Id"
                    AND onboarding."Status" IN (4, 5)
                    AND onboarding."ReviewedAt" IS NOT NULL
                    AND onboarding."SignedAt" IS NOT NULL
                    AND onboarding."EmailConfirmedAt" IS NOT NULL
                    AND NULLIF(BTRIM(onboarding."ContractSha256"), '') IS NOT NULL
              );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // A verified profile may predate this migration, so rolling back must preserve verification.
    }
}
