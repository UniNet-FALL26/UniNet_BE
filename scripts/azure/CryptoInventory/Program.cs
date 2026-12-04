using System.Data;
using System.Text.Json;
using Npgsql;

// Deliberately does NOT reference ASP.NET Data Protection or invoke Unprotect.
// Input arrives on stdin, never via arguments or a persisted credentials file.
static Guid? HeaderKey(string value)
{
    try
    {
        var text = value.Replace('-', '+').Replace('_', '/');
        text += new string('=', (4 - text.Length % 4) % 4);
        var bytes = Convert.FromBase64String(text);
        return bytes.Length >= 20 && bytes[0] == 0x09 && bytes[1] == 0xf0 && bytes[2] == 0xc9 && bytes[3] == 0xf0
            ? new Guid(bytes.AsSpan(4, 16)) : null;
    }
    catch (FormatException) { return null; }
}
if (args.SequenceEqual(new[] { "--self-test" }))
{
    var id = Guid.NewGuid(); var bytes = new byte[30];
    new byte[] { 0x09, 0xf0, 0xc9, 0xf0 }.CopyTo(bytes, 0); id.ToByteArray().CopyTo(bytes, 4);
    var header = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    if (HeaderKey(header) != id || HeaderKey("not-a-protected-payload") is not null) return 1;
    Console.WriteLine("{\"headerFixturesPassed\":2,\"decryptionPerformed\":false}"); return 0;
}
try
{
    using var input = JsonDocument.Parse(await Console.In.ReadToEndAsync());
    var root = input.RootElement;
    var mode = root.GetProperty("mode").GetString();
    var cs = new NpgsqlConnectionStringBuilder(root.GetProperty("connection").GetString())
    { Pooling = false, Timeout = 15, CommandTimeout = 15, ApplicationName = "UniNet.ReadOnlyCryptoInventory" };
    if (string.IsNullOrWhiteSpace(cs.Host)) throw new InvalidOperationException();
    if (mode is "AzureNeon" or "LocalNeon")
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(cs.Host, @"^[a-zA-Z0-9.-]+\.neon\.tech$") || cs.Port != 5432 ||
            cs.SslMode is not (SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull)) throw new InvalidOperationException();
    }
    else if (mode != "FeE2E" || cs.Host != "127.0.0.1" || cs.Port != 55433 ||
             cs.Database != "uninet_github_fe_e2e_20261121") throw new InvalidOperationException();
    var rings = root.GetProperty("rings").EnumerateArray().ToDictionary(x => x.GetProperty("area").GetString()!,
        x => x.GetProperty("ids").EnumerateArray().Select(v => Guid.Parse(v.GetString()!)).ToHashSet());
    await using var connection = new NpgsqlConnection(cs.ConnectionString);
    await connection.OpenAsync();
    await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
    await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='15s';", connection, tx))
        await readOnly.ExecuteNonQueryAsync();
    await using var check = new NpgsqlCommand("SHOW transaction_read_only", connection, tx);
    if ((string?)await check.ExecuteScalarAsync() != "on") throw new InvalidOperationException();
    var columns = new List<(string Table, string Column, string Type)>();
    await using (var query = new NpgsqlCommand("""
        SELECT table_name,column_name,data_type FROM information_schema.columns
        WHERE table_schema='public' AND
          (column_name ~* '(Encrypted|Ciphertext|Protected)' OR
           (table_name LIKE 'Assessor%' AND column_name='OtpHash'))
        ORDER BY table_name,column_name
        """, connection, tx))
    await using (var reader = await query.ExecuteReaderAsync())
        while (await reader.ReadAsync()) columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
    var results = new List<object>(); var allKeys = new HashSet<Guid>(); long nonEmpty = 0, unclassified = 0, gitHubValues = 0;
    var gaps = new List<string>(); var quote = new NpgsqlCommandBuilder();
    foreach (var column in columns)
    {
        if (column.Type is not ("text" or "character varying")) { gaps.Add("Non-text protected column requires separate review: " + column.Table + "." + column.Column); continue; }
        var table = quote.QuoteIdentifier(column.Table); var name = quote.QuoteIdentifier(column.Column);
        await using var query = new NpgsqlCommand($"SELECT left({name},28),count(*) FROM public.{table} WHERE {name} IS NOT NULL AND {name}<>'' GROUP BY left({name},28)", connection, tx);
        long total = 0, unknown = 0; var keys = new HashSet<Guid>();
        await using (var reader = await query.ExecuteReaderAsync())
            while (await reader.ReadAsync())
            {
                var count = reader.GetInt64(1); total += count;
                var id = HeaderKey(reader.GetString(0));
                if (id is { } key) { keys.Add(key); allKeys.Add(key); } else unknown += count;
            }
        nonEmpty += total; unclassified += unknown;
        if (column.Table.StartsWith("GitHub", StringComparison.Ordinal)) gitHubValues += total;
        results.Add(new { column.Table, column.Column, Count = total, UnclassifiedHeaders = unknown, DistinctKeyIds = keys.Count,
            CandidateMatches = rings.ToDictionary(x => x.Key, x => keys.Count(id => x.Value.Contains(id))) });
    }
    // A missing expected table is NOT silently equated with an empty current schema.
    foreach (var expected in new[] { "GitHubOAuthConnections", "GitHubOAuthAuthorizationFlows", "GitHubAppUserCredentials", "GitHubAppWebhookDeliveries" })
        if (!columns.Any(x => x.Table == expected)) gaps.Add("Expected protected-field table/columns absent: " + expected);
    await using var identity = new NpgsqlCommand("SELECT current_database(),current_user", connection, tx);
    string database, role;
    await using (var reader = await identity.ExecuteReaderAsync()) { await reader.ReadAsync(); database = reader.GetString(0); role = reader.GetString(1); }
    await tx.RollbackAsync();
    Console.WriteLine(JsonSerializer.Serialize(new { Mode = mode, Database = database, RoleMatchesConfigured = role == cs.Username, TransactionReadOnly = true,
        DecryptionPerformed = false, RowsModified = 0, ProtectedColumns = results, NonEmptyProtectedValues = nonEmpty,
        GitHubProtectedValues = gitHubValues,
        UnclassifiedHeaders = unclassified, DistinctRequiredKeys = allKeys.Count,
        CandidateMatches = rings.ToDictionary(x => x.Key, x => allKeys.Count(id => x.Value.Contains(id))),
        EmptyRingPotentiallySafe = nonEmpty == 0 && gaps.Count == 0, Gaps = gaps }));
    return 0;
}
catch
{
    // Never expose a provider exception, connection string, payload, account ID or token.
    Console.WriteLine("{\"status\":\"READ_ONLY_INVENTORY_FAILED\",\"decryptionPerformed\":false,\"rowsModified\":0}");
    return 1;
}
