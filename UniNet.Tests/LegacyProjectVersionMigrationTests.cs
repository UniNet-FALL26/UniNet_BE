using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using UniNet.Infrastructure.Data.Migrations;
using Xunit;

namespace UniNet.Tests;

public sealed class LegacyProjectVersionMigrationTests
{
    [Fact]
    public async Task BackfillOnlyChangesNullVersionAndIsIdempotent()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE "ProjectVerifications" ("Id" INTEGER, "ProjectVersion" INTEGER, "Status" INTEGER, "Snapshot" TEXT);
            INSERT INTO "ProjectVerifications" VALUES (1, NULL, 1, NULL), (2, NULL, 2, 'old'), (3, 2, 1, 'new'), (4, 1, 0, 'first'), (5, NULL, 3, NULL);
            """;
        await command.ExecuteNonQueryAsync();
        var operation = Assert.Single(new BackfillLegacyProjectVersions().UpOperations);
        command.CommandText = Assert.IsType<SqlOperation>(operation).Sql;
        Assert.Equal(3, await command.ExecuteNonQueryAsync());
        Assert.Equal(0, await command.ExecuteNonQueryAsync());
        command.CommandText = "SELECT Id, ProjectVersion, Status, Snapshot FROM ProjectVerifications ORDER BY Id";
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(int Id, int Version, int Status, string? Snapshot)>();
        while (await reader.ReadAsync()) rows.Add((reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
        Assert.Equal(new (int, int, int, string?)[] { (1,1,1,null), (2,1,2,"old"), (3,2,1,"new"), (4,1,0,"first"), (5,1,3,null) }, rows);
    }
}
