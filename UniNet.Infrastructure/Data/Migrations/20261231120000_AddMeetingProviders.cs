using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261231120000_AddMeetingProviders")]
public sealed class AddMeetingProviders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("MeetingProvider", "ProjectVerifications", type: "character varying(20)", maxLength: 20, nullable: true);
        migrationBuilder.AddColumn<string>("MeetingJoinUrl", "ProjectVerifications", type: "character varying(500)", maxLength: 500, nullable: true);
        migrationBuilder.AddColumn<string>("ExternalMeetingId", "ProjectVerifications", type: "character varying(200)", maxLength: 200, nullable: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("MeetingProvider", "ProjectVerifications");
        migrationBuilder.DropColumn("MeetingJoinUrl", "ProjectVerifications");
        migrationBuilder.DropColumn("ExternalMeetingId", "ProjectVerifications");
    }
}
