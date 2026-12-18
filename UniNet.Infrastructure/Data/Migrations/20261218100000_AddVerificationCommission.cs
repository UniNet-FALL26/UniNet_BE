using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261218100000_AddVerificationCommission")]
public sealed class AddVerificationCommission : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "VerificationAssessorAmount", table: "Transactions",
            type: "numeric(18,0)", precision: 18, scale: 0, nullable: true);

        migrationBuilder.CreateTable(
            name: "VerificationCommissionSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                AssessorRate = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VerificationCommissionSettings", x => x.Id);
                table.CheckConstraint("CK_VerificationCommissionSettings_Id", "\"Id\" = 1");
                table.CheckConstraint("CK_VerificationCommissionSettings_Rate", "\"AssessorRate\" BETWEEN 0 AND 100");
            });
        migrationBuilder.InsertData(
            table: "VerificationCommissionSettings",
            columns: new[] { "Id", "AssessorRate" },
            columnTypes: new[] { "integer", "integer" },
            values: new object[] { 1, 80 });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("VerificationCommissionSettings");
        migrationBuilder.DropColumn("VerificationAssessorAmount", "Transactions");
    }
}
