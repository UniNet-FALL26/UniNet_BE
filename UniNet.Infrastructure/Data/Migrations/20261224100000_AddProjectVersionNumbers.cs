using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261224100000_AddProjectVersionNumbers")]
public sealed class AddProjectVersionNumbers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("Version", "Projects", type: "integer", nullable: false, defaultValue: 1);
        migrationBuilder.AddColumn<int>("ProjectVersion", "ProjectVerifications", type: "integer", nullable: true);
        // Associate original submission snapshots only when recorded project, detail and
        // membership writes have not changed since capture. Uncertain history stays null.
        migrationBuilder.Sql("""
            UPDATE "ProjectVerifications" v
            SET "ProjectVersion" = 1
            FROM "Projects" p
            WHERE p."Id" = v."ProjectId"
              AND v."ProjectSnapshotJson" IS NOT NULL
              AND v."ProjectSnapshotCapturedAt" <= v."SubmittedAt"
              AND p."UpdatedAt" <= v."ProjectSnapshotCapturedAt"
              AND v."ProjectSnapshotJson" ->> 'Title' = p."Title"
              AND v."ProjectSnapshotJson" ->> 'Description' = p."Description"
              AND v."ProjectSnapshotJson" ->> 'ProjectField' = p."ProjectField"
              AND NOT EXISTS (SELECT 1 FROM "ProjectDetails" d WHERE d."ProjectId" = p."Id"
                AND d."UpdatedAt" > v."ProjectSnapshotCapturedAt")
              AND NOT EXISTS (SELECT 1 FROM "ProjectMembers" m WHERE m."ProjectId" = p."Id"
                AND m."UpdatedAt" > v."ProjectSnapshotCapturedAt");
            """);
        migrationBuilder.AddCheckConstraint("CK_Projects_Version", "Projects", "\"Version\" >= 1");
        migrationBuilder.AddCheckConstraint("CK_ProjectVerifications_ProjectVersion", "ProjectVerifications",
            "\"ProjectVersion\" IS NULL OR \"ProjectVersion\" >= 1");
        migrationBuilder.CreateIndex("IX_ProjectVerifications_ProjectId_ProjectVersion_SubmittedAt",
            "ProjectVerifications", new[] { "ProjectId", "ProjectVersion", "SubmittedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_ProjectVerifications_ProjectId_ProjectVersion_SubmittedAt", "ProjectVerifications");
        migrationBuilder.DropCheckConstraint("CK_Projects_Version", "Projects");
        migrationBuilder.DropCheckConstraint("CK_ProjectVerifications_ProjectVersion", "ProjectVerifications");
        migrationBuilder.DropColumn("Version", "Projects");
        migrationBuilder.DropColumn("ProjectVersion", "ProjectVerifications");
    }
}
