using Npgsql;
using UniNet.Application.Common;
using Xunit;

namespace UniNet.Tests;

public sealed class VietnameseSearchPostgresTests
{
    [IsolatedPostgresFact]
    public async Task SearchPatternsWorkWithPostgresRegexDefaults()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("UNINET_TEST_POSTGRES"));
        await connection.OpenAsync();
        foreach (var (value, term, exact, expected) in new[] {
            ("TRỊNH TRỌNG QUYỀN", "trinh trong quyen", false, true),
            ("Đồng đội", "dong doi", false, true),
            ("QUYEN", "quyen", true, true),
            ("quyen.dev", "quyen", true, false),
            ("C++ [web].*", "c++ [web].*", false, true),
            ("C++ web", "[web]", false, false)
        })
        {
            // Npgsql prepends (?p) to reproduce .NET's default newline behavior.
            await using var command = new NpgsqlCommand("SELECT @value ~ ('(?p)' || @pattern)", connection);
            command.Parameters.AddWithValue("value", value);
            command.Parameters.AddWithValue("pattern", VietnameseSearch.Pattern(term, exact));
            Assert.Equal(expected, (bool)(await command.ExecuteScalarAsync())!);
        }
    }
}
