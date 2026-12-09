using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261209100000_ActivateProjectsAwaitingApproval")]
public sealed class ActivateProjectsAwaitingApproval : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE "Projects" AS p
        SET "Status" = 1, "UpdatedAt" = CURRENT_TIMESTAMP
        WHERE p."Status" = 0
          AND EXISTS (
              SELECT 1 FROM "ProjectModerations" AS m
              WHERE m."ProjectId" = p."Id" AND m."Purpose" IN (0, 2)
          );
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The previous pending state cannot be distinguished from later project edits.
    }
}
