using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261226130000_AddProjectVersionSnapshots")]
public sealed class AddProjectVersionSnapshots : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "ProjectVersions" (
                "Id" uuid NOT NULL CONSTRAINT "PK_ProjectVersions" PRIMARY KEY,
                "ProjectId" uuid NOT NULL CONSTRAINT "FK_ProjectVersions_Projects_ProjectId" REFERENCES "Projects" ("Id") ON DELETE CASCADE,
                "VersionNumber" integer NOT NULL,
                "SnapshotJson" jsonb NOT NULL,
                "CreatedByUserId" uuid NOT NULL CONSTRAINT "FK_ProjectVersions_Users_CreatedByUserId" REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "CK_ProjectVersions_Number" CHECK ("VersionNumber" >= 1),
                CONSTRAINT "AK_ProjectVersions_Id_ProjectId_VersionNumber" UNIQUE ("Id", "ProjectId", "VersionNumber")
            );
            CREATE UNIQUE INDEX "IX_ProjectVersions_ProjectId_VersionNumber" ON "ProjectVersions" ("ProjectId", "VersionNumber");
            CREATE INDEX "IX_ProjectVersions_CreatedByUserId" ON "ProjectVersions" ("CreatedByUserId");
            ALTER TABLE "ProjectVerifications" ADD COLUMN "ProjectVersionId" uuid NULL;
            ALTER TABLE "ProjectVerifications" ADD CONSTRAINT "CK_ProjectVerifications_ReleaseNumber" CHECK ("ProjectVersionId" IS NULL OR "ProjectVersion" IS NOT NULL);
            -- Preserve only genuine existing snapshots; prefer the last finalized decision.
            INSERT INTO "ProjectVersions" ("Id", "ProjectId", "VersionNumber", "SnapshotJson", "CreatedByUserId", "CreatedAt")
            SELECT gen_random_uuid(), "ProjectId", COALESCE("ProjectVersion", 1), "ProjectSnapshotJson", "RequestByUserId",
                   COALESCE("ProjectSnapshotCapturedAt", "SubmittedAt")
            FROM (
                SELECT DISTINCT ON ("ProjectId", COALESCE("ProjectVersion", 1)) *
                FROM "ProjectVerifications"
                WHERE "ProjectSnapshotJson" IS NOT NULL AND jsonb_typeof("ProjectSnapshotJson") = 'object'
                  AND "Status" IN (0, 1, 2)
                ORDER BY "ProjectId", COALESCE("ProjectVersion", 1),
                    CASE WHEN "Status" IN (1, 2) THEN 0 ELSE 1 END,
                    COALESCE("FinalizedAt", "SubmittedAt") DESC, "CreatedAt" DESC, "Id"
            ) AS legacy;
            -- A legacy case is bound only when its stored snapshot actually matches the release.
            UPDATE "ProjectVerifications" v SET "ProjectVersionId" = p."Id"
            FROM "ProjectVersions" p
            WHERE p."ProjectId" = v."ProjectId" AND p."VersionNumber" = v."ProjectVersion"
              AND p."SnapshotJson" = v."ProjectSnapshotJson";
            -- Freeze existing linked CV entries at the current version at migration time.
            -- If the release does not yet exist, its number is retained and the actual
            -- pre-edit content will be frozen by the application; manual entries are unchanged.
            UPDATE "CareerProfiles" c
            SET "ProjectsJson" = (
                SELECT COALESCE(jsonb_agg(
                    CASE WHEN p."Id" IS NOT NULL AND (entry.value->>'projectVersionId') IS NULL
                              AND (entry.value->>'version') IS NULL
                        THEN entry.value || jsonb_build_object('version', p."Version", 'projectVersionId', r."Id")
                        ELSE entry.value END ORDER BY entry.ordinality), '[]'::jsonb)
                FROM jsonb_array_elements(c."ProjectsJson") WITH ORDINALITY AS entry(value, ordinality)
                LEFT JOIN "Projects" p ON p."Id"::text = entry.value->>'projectId' AND p."Status" = 2
                LEFT JOIN "ProjectVersions" r ON r."ProjectId" = p."Id" AND r."VersionNumber" = p."Version"
            )
            WHERE jsonb_typeof(c."ProjectsJson") = 'array';
            CREATE INDEX "IX_ProjectVerifications_Release" ON "ProjectVerifications" ("ProjectVersionId", "ProjectId", "ProjectVersion");
            ALTER TABLE "ProjectVerifications" ADD CONSTRAINT "FK_ProjectVerifications_ProjectVersions_Release"
                FOREIGN KEY ("ProjectVersionId", "ProjectId", "ProjectVersion")
                REFERENCES "ProjectVersions" ("Id", "ProjectId", "VersionNumber") ON DELETE RESTRICT;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE "ProjectVerifications" DROP CONSTRAINT "FK_ProjectVerifications_ProjectVersions_Release";
            DROP INDEX "IX_ProjectVerifications_Release";
            ALTER TABLE "ProjectVerifications" DROP CONSTRAINT "CK_ProjectVerifications_ReleaseNumber";
            ALTER TABLE "ProjectVerifications" DROP COLUMN "ProjectVersionId";
            DROP TABLE "ProjectVersions";
            """);
    }
}
