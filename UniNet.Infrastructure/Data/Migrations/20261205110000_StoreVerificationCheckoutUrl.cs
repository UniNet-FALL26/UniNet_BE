using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261205110000_StoreVerificationCheckoutUrl")]
public sealed class StoreVerificationCheckoutUrl : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "VerificationCheckoutUrl", table: "Transactions", type: "text", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "VerificationCheckoutUrl", table: "Transactions");
    }
}
