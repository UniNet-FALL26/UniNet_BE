using System.Data;
using System.Text.Json;
using Npgsql;
using UniNet.CryptoMetadata;

if (args.SequenceEqual(new[] { "--self-test" })) return HeaderParser.SelfTest();
var stage = "ARGUMENTS";
try
{
    var known = new HashSet<Guid>(); var complete = false; var authorized = false;
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--known-file-key-id" && ++i < args.Length && Guid.TryParseExact(args[i], "D", out var id) && id != Guid.Empty) known.Add(id);
        else if (args[i] == "--file-inventory-complete") complete = true;
        else if (args[i] == "--authorized-read-only") authorized = true;
        else throw new InventoryStop("ARGUMENTS_INVALID");
    }
    if (!authorized) throw new InventoryStop("EXPLICIT_AUTHORIZED_READ_REQUIRED");
    if (complete && known.Count == 0) throw new InventoryStop("COMPLETE_FILE_INVENTORY_REQUIRES_IDS");
    stage = "CONNECTION_CONFIGURATION";
    var raw = Environment.GetEnvironmentVariable("ConnectionStrings__UniNet");
    if (string.IsNullOrWhiteSpace(raw)) throw new InventoryStop("CONNECTION_ENV_MISSING");
    var cs = new NpgsqlConnectionStringBuilder(raw)
    {
        Pooling = false, Timeout = 10, CommandTimeout = 10, IncludeErrorDetail = false,
        ApplicationName = "UniNet.AssessorCryptoMetadata.ReadOnly", Multiplexing = false
    };
    if (string.IsNullOrWhiteSpace(cs.Host) || string.IsNullOrWhiteSpace(cs.Database) ||
        cs.Host.Contains(',') || !string.IsNullOrEmpty(cs.Options) || cs.Passfile is not null ||
        !string.IsNullOrEmpty(cs.SslCertificate) || !string.IsNullOrEmpty(cs.SslKey) || !string.IsNullOrEmpty(cs.SslPassword) ||
        !string.IsNullOrEmpty(cs.RootCertificate) || cs.PersistSecurityInfo)
        throw new InventoryStop("CONNECTION_OPTIONS_REJECTED");
    var local = cs.Host is "localhost" or "127.0.0.1" or "::1";
    if (!local && cs.SslMode != SslMode.VerifyFull) throw new InventoryStop("REMOTE_VERIFYFULL_REQUIRED");
    // Server defaults protect even the connection setup/session; SQL transaction verifies it again.
    cs.Options = "-c default_transaction_read_only=on -c statement_timeout=10000 -c lock_timeout=2000";
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90)); var ct = deadline.Token;
    stage = "CONNECT";
    await using var connection = new NpgsqlConnection(cs.ConnectionString); await connection.OpenAsync(ct);
    await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
    async Task<object?> Scalar(string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return await command.ExecuteScalarAsync(ct);
    }
    stage = "READ_ONLY_GUARD";
    await Scalar("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='10s'; SET LOCAL lock_timeout='2s';");
    if ((string?)await Scalar("SHOW transaction_read_only") != "on") throw new InventoryStop("READ_ONLY_GUARD_FAILED");
    stage = "SCHEMA";
    var schema = new Dictionary<string, string>(); var baseTables = new HashSet<string>();
    await using (var command = new NpgsqlCommand("""
        SELECT c.table_name,c.column_name,c.data_type,t.table_type
        FROM information_schema.columns c
        JOIN information_schema.tables t ON c.table_schema=t.table_schema AND c.table_name=t.table_name
        WHERE c.table_schema='public' AND c.table_name IN
          ('AssessorOnboardings','AssessorOnboardingEmails','DataProtectionKeys')
        """, connection, transaction))
    await using (var reader = await command.ExecuteReaderAsync(ct))
        while (await reader.ReadAsync(ct))
        {
            schema[reader.GetString(0) + "." + reader.GetString(1)] = reader.GetString(2);
            if (reader.GetString(3) == "BASE TABLE") baseTables.Add(reader.GetString(0));
        }
    void Require(string table, string column, params string[] types)
    {
        if (!baseTables.Contains(table) || !schema.TryGetValue(table + "." + column, out var type) || !types.Contains(type))
            throw new InventoryStop("EXPECTED_SCHEMA_MISSING_OR_INCOMPATIBLE");
    }
    Require("AssessorOnboardings", "SensitiveProfileCiphertext", "text", "character varying");
    Require("AssessorOnboardingEmails", "PayloadCiphertext", "text", "character varying");
    Require("AssessorOnboardingEmails", "SentAt", "timestamp with time zone");
    Require("AssessorOnboardingEmails", "CancelledAt", "timestamp with time zone");
    var tableExists = await Scalar("SELECT to_regclass('public.\"DataProtectionKeys\"') IS NOT NULL") is true;
    if (tableExists) Require("DataProtectionKeys", "Xml", "text", "character varying");
    foreach (var table in tableExists ? new[] { "AssessorOnboardings", "AssessorOnboardingEmails", "DataProtectionKeys" } : new[] { "AssessorOnboardings", "AssessorOnboardingEmails" })
    {
        await using var guard = new NpgsqlCommand("SELECT row_security_active(@table::regclass),has_table_privilege(@table,'SELECT')", connection, transaction);
        guard.Parameters.AddWithValue("table", "public.\"" + table + "\"");
        await using var reader = await guard.ExecuteReaderAsync(ct); await reader.ReadAsync(ct);
        if (reader.GetBoolean(0)) throw new InventoryStop("ROW_SECURITY_PREVENTS_COMPLETE_INVENTORY");
        if (!reader.GetBoolean(1)) throw new InventoryStop("DATABASE_PERMISSION_DENIED");
    }
    stage = "CIPHERTEXT_HEADERS";
    var datasets = new List<Dataset>();
    // These SQL fragments are constants, never operator input. No IDs/emails/names or full ciphertext selected.
    foreach (var (name, expression) in new[] {
        ("AssessorProfiles", "SELECT \"SensitiveProfileCiphertext\" AS value FROM public.\"AssessorOnboardings\""),
        ("AssessorEmails.Pending", "SELECT \"PayloadCiphertext\" AS value FROM public.\"AssessorOnboardingEmails\" WHERE \"SentAt\" IS NULL AND \"CancelledAt\" IS NULL"),
        ("AssessorEmails.SentResidual", "SELECT \"PayloadCiphertext\" AS value FROM public.\"AssessorOnboardingEmails\" WHERE \"SentAt\" IS NOT NULL"),
        ("AssessorEmails.CancelledResidual", "SELECT \"PayloadCiphertext\" AS value FROM public.\"AssessorOnboardingEmails\" WHERE \"SentAt\" IS NULL AND \"CancelledAt\" IS NOT NULL") })
    {
        var dataset = new Dataset(name); datasets.Add(dataset);
        var sql = "WITH source AS (" + expression + """
            ), classified AS (
              SELECT value IS NULL OR value='' AS empty,
                coalesce(length(value)>=27 AND length(value)%4<>1
                  AND octet_length(value)<=1048576 AND value ~ '^[A-Za-z0-9_-]+$',false) AS shape,
                left(value,28) AS prefix FROM source)
            SELECT empty,shape,CASE WHEN NOT empty AND shape THEN prefix END,count(*)
            FROM classified GROUP BY empty,shape,CASE WHEN NOT empty AND shape THEN prefix END
            LIMIT 1001
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(ct); var groups = 0;
        while (await reader.ReadAsync(ct))
        {
            if (++groups > 1000) throw new InventoryStop("HEADER_CARDINALITY_LIMIT");
            var count = reader.GetInt64(3); dataset.TotalRows += count;
            if (reader.GetBoolean(0)) { dataset.EmptyRows += count; continue; }
            if (reader.IsDBNull(2) || !HeaderParser.TryKey(reader.GetString(2), out var key)) dataset.UnknownHeaders += count;
            else dataset.Keys[key] = dataset.Keys.GetValueOrDefault(key) + count;
        }
    }
    stage = "POSTGRES_KEY_METADATA";
    var databaseKeys = new Dictionary<Guid, long>(); long xmlRecords = 0, revocations = 0, unknownXml = 0;
    var keyMetadata = new List<object>();
    if (tableExists)
    {
        // Regex metadata candidates only; XML never leaves PostgreSQL. No XML parser/DTD/entity expansion.
        await using var command = new NpgsqlCommand("""
            WITH raw AS (
              SELECT CASE WHEN octet_length("Xml")<=1048576 THEN "Xml" END AS x FROM public."DataProtectionKeys"
            ), metadata AS (
              SELECT x ~ '<revocation([[:space:]>])' AS revocation,
                (regexp_match(x,'<key[[:space:]][^>]*id="([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})"'))[1] AS key_id,
                coalesce(x ~ 'encryptedSecret|EncryptedData',false) AS encrypted FROM raw
            ) SELECT coalesce(revocation,false),key_id,encrypted,count(*) FROM metadata
              GROUP BY coalesce(revocation,false),key_id,encrypted LIMIT 1001
            """, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(ct); var groups = 0;
        while (await reader.ReadAsync(ct))
        {
            if (++groups > 1000) throw new InventoryStop("KEY_METADATA_CARDINALITY_LIMIT");
            var revoked = reader.GetBoolean(0); var encrypted = reader.GetBoolean(2); var count = reader.GetInt64(3); xmlRecords += count;
            Guid? id = !reader.IsDBNull(1) && Guid.TryParseExact(reader.GetString(1), "D", out var parsed) && parsed != Guid.Empty ? parsed : null;
            if (revoked) revocations += count;
            else if (id is { } key) databaseKeys[key] = databaseKeys.GetValueOrDefault(key) + count;
            else unknownXml += count;
            keyMetadata.Add(new { type = revoked ? "REVOCATION_CANDIDATE" : id.HasValue ? "KEY_CANDIDATE" : "UNKNOWN_XML_METADATA", keyId = revoked ? null : id, encryptedMarker = encrypted, count });
        }
    }
    await transaction.RollbackAsync(ct);
    var referenced = datasets.SelectMany(d => d.Keys.Keys).Distinct().Order().ToArray();
    var absent = referenced.Where(id => !known.Contains(id)).ToArray();
    var duplicates = databaseKeys.Where(k => k.Value > 1).OrderBy(k => k.Key).Select(k => new { keyId = k.Key, records = k.Value }).ToArray();
    var blocked = datasets.Any(d => d.UnknownHeaders > 0) || unknownXml > 0 || duplicates.Length > 0 ||
                  (complete && absent.Length > 0) || revocations > 0;
    var assessment = blocked ? "NO-GO" : "UNKNOWN";
    Console.WriteLine(JsonSerializer.Serialize(new {
        schemaVersion = 1, status = "METADATA_INVENTORY_COMPLETE", assessment,
        readOnlyTransactionVerified = true, credentialPrivileges = "NOT_ATTESTED_MAY_HAVE_WRITE_PERMISSIONS",
        schemaVerified = true, fileInventorySource = "OPERATOR_SUPPLIED_NOT_READ_BY_TOOL", fileInventoryComplete = complete,
        datasets = datasets.Select(d => new {
            dataset = d.Name, totalRows = d.TotalRows, emptyRows = d.EmptyRows,
            ciphertextRecords = d.TotalRows-d.EmptyRows, unknownHeaders = d.UnknownHeaders,
            keys = d.Keys.OrderBy(k => k.Key).Select(k => new { keyId = k.Key, records = k.Value,
                fileMetadata = known.Contains(k.Key) ? "CONFIRMED METADATA MATCH (OPERATOR ID ONLY)" : complete ? "MISSING KEY" : "NOT_IN_INCOMPLETE_FILE_INVENTORY",
                postgresKeyCandidatePresent = databaseKeys.ContainsKey(k.Key), provider = "UNKNOWN LEGACY PROVIDER",
                decryptability = "REQUIRES AUTHORIZED DECRYPTION TEST" })
        }),
        postgresStore = new { exists = tableExists, records = xmlRecords, revocationCandidates = revocations, unknownRecords = unknownXml, duplicateKeyIds = duplicates, metadata = keyMetadata,
            provenance = "NOT_ATTESTED_TABLE_HAS_NO_DISCRIMINATOR_OR_IMPORT_HISTORY" },
        referencedIdsAbsentFromSuppliedFileInventory = absent,
        missingFromBothCandidateInventories = absent.Where(id => !databaseKeys.ContainsKey(id)),
        note = "Metadata only; regex XML markers are not XML validity, revocation, certificate or Unprotect proof. Repeated ciphertext key references are normal, not duplicate keys.",
        decryptionPerformed = false, rowsModified = 0, filesystemKeysRead = false, keyMaterialExported = false
    }, new JsonSerializerOptions { WriteIndented = true }));
    return blocked ? 2 : 0;
}
catch (Exception error)
{
    var category = error switch {
        InventoryStop stop => stop.Category,
        PostgresException pg when pg.SqlState == "42501" => "DATABASE_PERMISSION_DENIED",
        PostgresException pg when pg.SqlState == "57014" => "DATABASE_STATEMENT_TIMEOUT",
        PostgresException => "DATABASE_QUERY_REJECTED",
        OperationCanceledException => "INVENTORY_DEADLINE",
        NpgsqlException => "DATABASE_CONNECTION_OR_TRANSPORT",
        _ => "CONFIGURATION_OR_INVENTORY_FAILURE"
    };
    Console.WriteLine(JsonSerializer.Serialize(new { status = "STOP", assessment = "UNKNOWN", stage, category,
        partialResultsDiscarded = true, decryptionPerformed = false, rowsModified = 0 }));
    return 1;
}

internal sealed class InventoryStop(string category) : Exception { public string Category { get; } = category; }
internal sealed class Dataset(string name)
{
    public string Name { get; } = name;
    public long TotalRows { get; set; }
    public long EmptyRows { get; set; }
    public long UnknownHeaders { get; set; }
    public Dictionary<Guid,long> Keys { get; } = [];
}
