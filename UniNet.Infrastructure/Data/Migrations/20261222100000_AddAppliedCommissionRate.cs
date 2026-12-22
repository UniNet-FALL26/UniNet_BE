using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261222100000_AddAppliedCommissionRate")]
public sealed class AddAppliedCommissionRate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>("AppliedCommissionRate", "Transactions", type: "smallint", nullable: true);
        migrationBuilder.AddCheckConstraint("CK_Transactions_AppliedCommissionRate", "Transactions", "\"AppliedCommissionRate\" BETWEEN 0 AND 100");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_Transactions_AppliedCommissionRate", "Transactions");
        migrationBuilder.DropColumn("AppliedCommissionRate", "Transactions");
    }
}
