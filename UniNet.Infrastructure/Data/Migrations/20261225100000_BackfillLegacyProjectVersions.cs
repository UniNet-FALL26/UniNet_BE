using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261225100000_BackfillLegacyProjectVersions")]
public sealed class BackfillLegacyProjectVersions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Version 1 is the baseline at introduction of version tracking. Preserve
        // existing official decisions, not just cases with an early snapshot.
        // Never modify status, score, report, snapshot, dates or a numbered case.
        migrationBuilder.Sql("""
            UPDATE "ProjectVerifications"
            SET "ProjectVersion" = 1
            WHERE "ProjectVersion" IS NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Data repair cannot be reversed safely: genuine v1 cases are indistinguishable
        // from backfilled v1 cases. Preserve the version associations on rollback.
    }
}
