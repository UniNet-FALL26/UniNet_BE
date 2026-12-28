using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261228100000_AddTransactionPaidAmount")]
public sealed class AddTransactionPaidAmount : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>("PaidAmount", "Transactions", type: "numeric(18,0)", nullable: true);
        migrationBuilder.AddCheckConstraint("CK_Transactions_PaidAmount", "Transactions", "\"PaidAmount\" >= 0");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_Transactions_PaidAmount", "Transactions");
        migrationBuilder.DropColumn("PaidAmount", "Transactions");
    }
}
