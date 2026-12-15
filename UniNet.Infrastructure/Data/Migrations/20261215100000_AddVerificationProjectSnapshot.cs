using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261215100000_AddVerificationProjectSnapshot")]
public sealed class AddVerificationProjectSnapshot : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("ProjectSnapshotJson", "ProjectVerifications", type: "jsonb", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("ProjectSnapshotCapturedAt", "ProjectVerifications",
            type: "timestamp with time zone", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ProjectSnapshotJson", "ProjectVerifications");
        migrationBuilder.DropColumn("ProjectSnapshotCapturedAt", "ProjectVerifications");
    }
}
