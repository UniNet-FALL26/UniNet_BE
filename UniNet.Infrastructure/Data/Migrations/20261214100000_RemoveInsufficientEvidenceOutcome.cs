using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261214100000_RemoveInsufficientEvidenceOutcome")]
public sealed class RemoveInsufficientEvidenceOutcome : Migration
{
    private const string StatusConstraint = "CK_ProjectVerifications_Status";
    private const string VerificationTable = "ProjectVerifications";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "ProjectVerifications" SET "Status" = 2 WHERE "Status" = 4;
            UPDATE "VerificationReports" SET "Outcome" = 2 WHERE "Outcome" = 4;
            UPDATE "VerificationReports"
            SET "AssessmentJson" = jsonb_set("AssessmentJson", '{Outcome}', '2'::jsonb)
            WHERE "AssessmentJson" -> 'Outcome' = '4'::jsonb;
            """);

        migrationBuilder.DropCheckConstraint(StatusConstraint, VerificationTable);
        migrationBuilder.AddCheckConstraint(StatusConstraint, VerificationTable, "\"Status\" BETWEEN 0 AND 3");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Converted outcomes cannot be distinguished from existing failed results.
        migrationBuilder.DropCheckConstraint(StatusConstraint, VerificationTable);
        migrationBuilder.AddCheckConstraint(StatusConstraint, VerificationTable, "\"Status\" BETWEEN 0 AND 4");
    }
}
