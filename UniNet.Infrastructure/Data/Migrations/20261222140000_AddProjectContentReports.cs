using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261222140000_AddProjectContentReports")]
public sealed class AddProjectContentReports : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>("PostId", "ContentReports", type: "uuid", nullable: true,
            oldClrType: typeof(Guid), oldType: "uuid");
        migrationBuilder.AddColumn<Guid>("ProjectId", "ContentReports", type: "uuid", nullable: true);
        migrationBuilder.CreateIndex("IX_ContentReports_ProjectId", "ContentReports", "ProjectId");
        migrationBuilder.AddForeignKey("FK_ContentReports_Projects_ProjectId", "ContentReports", "ProjectId",
            "Projects", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
        migrationBuilder.AddCheckConstraint("CK_ContentReports_Target", "ContentReports",
            "(\"PostId\" IS NULL) <> (\"ProjectId\" IS NULL)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Do not silently discard project reports on rollback.
        migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT 1 FROM \"ContentReports\" WHERE \"ProjectId\" IS NOT NULL) THEN RAISE EXCEPTION 'Project reports exist; archive them before rolling back'; END IF; END $$;");
        migrationBuilder.DropCheckConstraint("CK_ContentReports_Target", "ContentReports");
        migrationBuilder.DropForeignKey("FK_ContentReports_Projects_ProjectId", "ContentReports");
        migrationBuilder.DropIndex("IX_ContentReports_ProjectId", "ContentReports");
        migrationBuilder.DropColumn("ProjectId", "ContentReports");
        migrationBuilder.AlterColumn<Guid>("PostId", "ContentReports", type: "uuid", nullable: false,
            oldClrType: typeof(Guid), oldType: "uuid", oldNullable: true);
    }
}
