using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UniNet.Infrastructure.Data;

#nullable disable

namespace UniNet.Infrastructure.Data.Migrations;

[DbContext(typeof(UniNetDbContext))]
[Migration("20261222100000_AllowIncompletePartnerJobDrafts")]
public partial class AllowIncompletePartnerJobDrafts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<short>(
            name: "WorkType",
            table: "Jobs",
            type: "smallint",
            nullable: true,
            oldClrType: typeof(short),
            oldType: "smallint");

        migrationBuilder.AlterColumn<short>(
            name: "EmploymentType",
            table: "Jobs",
            type: "smallint",
            nullable: true,
            oldClrType: typeof(short),
            oldType: "smallint");

        migrationBuilder.AlterColumn<string>(
            name: "JobField",
            table: "Jobs",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<short>(
            name: "WorkType",
            table: "Jobs",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0,
            oldClrType: typeof(short),
            oldType: "smallint",
            oldNullable: true);

        migrationBuilder.AlterColumn<short>(
            name: "EmploymentType",
            table: "Jobs",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0,
            oldClrType: typeof(short),
            oldType: "smallint",
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "JobField",
            table: "Jobs",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldNullable: true);
    }
}
