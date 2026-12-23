// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

using System.Globalization;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Npgsql;

/// <summary>
/// Checks the journal on PostgreSQL, connected as the store is, so it sees the rights of the silo's role. It only
/// reads: the role, the schema version in <c>journals.schema_version</c>, the catalog <c>journals.aggregates</c>, each
/// journal table's rights, and each table's columns, with a query that returns no rows. It checks the snapshot tables
/// the same way, for the aggregate types that take snapshots.
/// </summary>
/// <param name="dataSource">The data source of the journal store.</param>
internal sealed class PostgreSqlJournalValidator(NpgsqlDataSource dataSource) : IJournalValidator, IJournalSnapshotValidator
{
    private const string SchemaVersionView = $"{JournalSchema.Name}.{JournalSchema.SchemaVersionView}";
    private const string Catalog = $"{JournalSchema.Name}.{JournalSchema.Catalog}";

    private const string RoleQuery =
        "SELECT current_user::text, rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user";

    private const string VersionQuery = $"SELECT version FROM {SchemaVersionView}";

    private const string CatalogQuery =
        $"SELECT {JournalSchema.AggregateTypeColumn}, {JournalSchema.TableNameColumn} FROM {Catalog}";

    // Constant: the table names and the schema are parameters. The tables are looked up in pg_class by name, not with to_regclass,
    // which fails for a role without USAGE on the schema; the column probe then reports that. The role owns a table
    // when it's a member of the owner at all: without inheriting its rights, it can still SET ROLE to it.
    private const string TablesQuery =
        $"""
        SELECT expected.table_name,
               relation.oid IS NOT NULL,
               coalesce(has_table_privilege(relation.oid, 'SELECT'), false),
               coalesce(has_table_privilege(relation.oid, 'INSERT'), false),
               coalesce(has_table_privilege(relation.oid, 'UPDATE'), false),
               coalesce(has_table_privilege(relation.oid, 'DELETE'), false),
               coalesce(has_table_privilege(relation.oid, 'TRUNCATE'), false),
               coalesce(pg_has_role(relation.relowner, 'MEMBER'), false)
        FROM unnest($1::text[]) WITH ORDINALITY AS expected(table_name, ordinal)
        LEFT JOIN pg_catalog.pg_class AS relation
            ON relation.relname = expected.table_name
           AND relation.relnamespace =
               (SELECT namespace.oid FROM pg_catalog.pg_namespace AS namespace
                WHERE namespace.nspname = $2)
        ORDER BY expected.ordinal
        """;

    /// <summary>
    /// Gets the data source the validator uses.
    /// </summary>
    /// <value>The data source.</value>
    public NpgsqlDataSource DataSource { get; } = dataSource;

    /// <summary>
    /// Tells whether an error means the journal can't be reached right now: the connection failed or timed out, or
    /// the server is starting or out of connections.
    /// </summary>
    /// <param name="exception">The error.</param>
    /// <returns><see langword="true"/> if retrying later may succeed.</returns>
    public static bool IsUnavailable(Exception exception) => exception switch
    {
        PostgresException postgres =>
            postgres.SqlState.StartsWith("08", StringComparison.Ordinal)
            || postgres.SqlState is PostgresErrorCodes.CannotConnectNow or PostgresErrorCodes.TooManyConnections,
        NpgsqlException npgsql => npgsql.IsTransient,
        _ => false,
    };

    /// <inheritdoc />
    /// <remarks>
    /// The role, the schema, the catalog, and every table are checked, so all that's wrong is reported at once. A
    /// superuser is reported once, for the whole journal, and its rights on each table aren't.
    /// </remarks>
    public async Task<IReadOnlyList<JournalValidationFinding>> ValidateAsync(
        IReadOnlyList<string> aggregateTypes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aggregateTypes);
        var expected = aggregateTypes
            .Distinct(StringComparer.Ordinal)
            .Select(aggregateType => new Expected(aggregateType, JournalTableStatements.For(aggregateType)))
            .ToList();

        try
        {
            await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
            List<JournalValidationFinding> findings = [];
            var (role, superuser) = await ReadRoleAsync(connection, cancellationToken);
            if (superuser)
            {
                var message =
                    $"The role '{role}' is a superuser, so it can change and delete every event in the journal. "
                    + "Connect the silo as a role with only the rights Create.JournalTable grants.";
                findings.Add(new(null, JournalFindingKind.ExcessPrivilege, message));
            }

            await CheckVersionAsync(connection, role, findings, cancellationToken);
            await CheckCatalogAsync(connection, role, expected, findings, cancellationToken);
            await CheckTablesAsync(connection, role, superuser, expected, findings, cancellationToken);
            return findings;
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            throw new JournalUnavailableException(
                $"The journal's database can't be reached right now: {exception.Message}",
                exception);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Each snapshot table must exist, and the role must have <c>SELECT</c>, <c>INSERT</c>, and <c>UPDATE</c> on it,
    /// and be able to select every column the store uses. <c>DELETE</c>, <c>TRUNCATE</c>, or owning the table are
    /// excess rights. A superuser's rights aren't reported here: <see cref="ValidateAsync"/> reports a superuser once.
    /// </remarks>
    public async Task<IReadOnlyList<JournalValidationFinding>> ValidateSnapshotsAsync(
        IReadOnlyList<string> aggregateTypes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aggregateTypes);
        var expected = aggregateTypes
            .Distinct(StringComparer.Ordinal)
            .Select(aggregateType => new Expected(aggregateType, JournalTableStatements.For(aggregateType)))
            .ToList();

        try
        {
            await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
            List<JournalValidationFinding> findings = [];
            var (role, superuser) = await ReadRoleAsync(connection, cancellationToken);
            await CheckSnapshotTablesAsync(connection, role, superuser, expected, findings, cancellationToken);
            return findings;
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            throw new JournalUnavailableException(
                $"The snapshot store's database can't be reached right now: {exception.Message}",
                exception);
        }
    }

    private static async Task<(string Role, bool Superuser)> ReadRoleAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(RoleQuery, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (reader.GetString(0), reader.GetBoolean(1))
            : (connection.UserName ?? string.Empty, false);
    }

    private static async Task CheckVersionAsync(
        NpgsqlConnection connection,
        string role,
        List<JournalValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        string? message = null;
        try
        {
            await using var command = new NpgsqlCommand(VersionQuery, connection);
            var version = await command.ExecuteScalarAsync(cancellationToken) as long?;
            if (version is not { } current || current < JournalSchema.RequiredVersion)
            {
                var found = version?.ToString(CultureInfo.InvariantCulture) ?? "none";
                message =
                    $"Cairn's schema is at version {found}, but this build needs version "
                    + $"{JournalSchema.RequiredVersion} or later. Run Cairn's migrations.";
            }
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            message =
                $"Cairn's schema has no {SchemaVersionView}, so it's older than version "
                + $"{JournalSchema.RequiredVersion}, which this build needs, or Cairn's migrations never ran. Run "
                + "Cairn's migrations.";
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            message =
                $"The role '{role}' has no SELECT on {SchemaVersionView}, so the schema version can't be checked. "
                + "Create.JournalTable grants it to the role it's given, and Cairn's migrations grant it to every "
                + "role that reads the catalog.";
        }

        if (message is not null)
        {
            findings.Add(new(null, JournalFindingKind.Missing, message));
        }
    }

    private static async Task CheckCatalogAsync(
        NpgsqlConnection connection,
        string role,
        List<Expected> expected,
        List<JournalValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        var rows = await ReadCatalogAsync(connection, role, findings, cancellationToken);
        if (rows is null)
        {
            return;
        }

        foreach (var (aggregateType, table) in expected)
        {
            if (!rows.Remove(aggregateType, out var tableName))
            {
                var message =
                    $"The aggregate type '{aggregateType}' has no row in the catalog {Catalog}. Create its journal "
                    + $"table with Create.JournalTable(\"{aggregateType}\", role) in a migration of the application.";
                findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
            }
            else if (!string.Equals(tableName, table.TableName, StringComparison.Ordinal))
            {
                var message =
                    $"The catalog {Catalog} names the table '{tableName}' for the aggregate type '{aggregateType}', "
                    + $"not '{table.TableName}'. Only Create.JournalTable and Delete.JournalTable should change it.";
                findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
            }
        }

        foreach (var (aggregateType, tableName) in rows.OrderBy(row => row.Key, StringComparer.Ordinal))
        {
            var message =
                $"The catalog {Catalog} has the aggregate type '{aggregateType}' (table '{tableName}'), which this "
                + "build doesn't register. Its events stay in the journal, unread.";
            findings.Add(new(aggregateType, JournalFindingKind.UnknownAggregate, message));
        }
    }

    // The catalog's rows, by aggregate type, or null when the catalog can't be read, which is then a finding.
    private static async Task<Dictionary<string, string>?> ReadCatalogAsync(
        NpgsqlConnection connection,
        string role,
        List<JournalValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        string message;
        try
        {
            Dictionary<string, string> rows = new(StringComparer.Ordinal);
            await using var command = new NpgsqlCommand(CatalogQuery, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows[reader.GetString(0)] = reader.GetString(1);
            }

            return rows;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            message = $"The catalog {Catalog} doesn't exist. Run Cairn's migrations.";
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            message =
                $"The role '{role}' has no SELECT on the catalog {Catalog}. Create.JournalTable grants it to the "
                + "role it's given.";
        }

        findings.Add(new(null, JournalFindingKind.Missing, message));
        return null;
    }

    private static async Task CheckTablesAsync(
        NpgsqlConnection connection,
        string role,
        bool superuser,
        List<Expected> expected,
        List<JournalValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        if (expected.Count == 0)
        {
            return;
        }

        List<Expected> readable = [];
        var rights = await ReadRightsAsync(connection, JournalSchema.Name, expected, cancellationToken);
        for (var i = 0; i < expected.Count; i++)
        {
            if (CheckRights(expected[i], role, superuser, rights[i], findings))
            {
                readable.Add(expected[i]);
            }
        }

        foreach (var entry in readable)
        {
            await ProbeColumnsAsync(connection, entry, findings, cancellationToken);
        }
    }

    private static async Task CheckSnapshotTablesAsync(
        NpgsqlConnection connection,
        string role,
        bool superuser,
        List<Expected> expected,
        List<JournalValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        if (expected.Count == 0)
        {
            return;
        }

        List<Expected> readable = [];
        var rights = await ReadRightsAsync(connection, SnapshotSchema.Name, expected, cancellationToken);
        for (var i = 0; i < expected.Count; i++)
        {
            if (CheckSnapshotRights(expected[i], role, superuser, rights[i], findings))
            {
                readable.Add(expected[i]);
            }
        }

        foreach (var entry in readable)
        {
            await ProbeSnapshotColumnsAsync(connection, entry, findings, cancellationToken);
        }
    }

    // The rights on each expected table of a schema, in the order of the tables.
    private static async Task<List<TableRights>> ReadRightsAsync(
        NpgsqlConnection connection,
        string schema,
        List<Expected> expected,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(TablesQuery, connection);
        string[] tableNames = [.. expected.Select(entry => entry.Table.TableName)];
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = tableNames });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = schema });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<TableRights> rights = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            rights.Add(new TableRights(
                Exists: reader.GetBoolean(1),
                Select: reader.GetBoolean(2),
                Insert: reader.GetBoolean(3),
                Update: reader.GetBoolean(4),
                Delete: reader.GetBoolean(5),
                Truncate: reader.GetBoolean(6),
                Owns: reader.GetBoolean(7)));
        }

        return rights;
    }

    // Adds what's wrong with one snapshot table's rights, and tells whether its columns can be probed.
    private static bool CheckSnapshotRights(
        Expected entry,
        string role,
        bool superuser,
        TableRights rights,
        List<JournalValidationFinding> findings)
    {
        var (aggregateType, statements) = entry;
        var table = $"{SnapshotSchema.Name}.{statements.TableName}";
        if (!rights.Exists)
        {
            var message =
                $"The snapshot table {table} of the aggregate type '{aggregateType}', which takes snapshots, doesn't "
                + $"exist. Run Cairn's migrations, and create it with Create.JournalTable(\"{aggregateType}\", role) in "
                + "a migration of the application.";
            findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
            return false;
        }

        string[] missing =
            [.. Named((!rights.Select, "SELECT"), (!rights.Insert, "INSERT"), (!rights.Update, "UPDATE"))];
        if (missing.Length > 0)
        {
            var message =
                $"The role '{role}' has no {string.Join(", ", missing)} on {table}, which the aggregate type "
                + $"'{aggregateType}' needs for its snapshots. Create.JournalTable(\"{aggregateType}\", role) grants them.";
            findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
        }

        if (!superuser)
        {
            List<string> parts = [];
            if (rights.Owns)
            {
                parts.Add($"owns {table}");
            }

            string[] excess = [.. Named((rights.Delete, "DELETE"), (rights.Truncate, "TRUNCATE"))];
            if (excess.Length > 0)
            {
                parts.Add($"has {string.Join(", ", excess)} on it");
            }

            if (parts.Count > 0)
            {
                var message =
                    $"The role '{role}' {string.Join(" and ", parts)}, so it can delete the snapshots of the aggregate "
                    + $"type '{aggregateType}'. The store needs only SELECT, INSERT, and UPDATE.";
                findings.Add(new(aggregateType, JournalFindingKind.ExcessPrivilege, message));
            }
        }

        return rights.Select;
    }

    // Adds what's wrong with one table's rights, and tells whether its columns can be probed.
    private static bool CheckRights(
        Expected entry,
        string role,
        bool superuser,
        TableRights rights,
        List<JournalValidationFinding> findings)
    {
        var (aggregateType, statements) = entry;
        var table = $"{JournalSchema.Name}.{statements.TableName}";
        if (!rights.Exists)
        {
            var message =
                $"The journal table {table} of the aggregate type '{aggregateType}' doesn't exist. Create it with "
                + $"Create.JournalTable(\"{aggregateType}\", role) in a migration of the application.";
            findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
            return false;
        }

        string[] missing = [.. Named((!rights.Select, "SELECT"), (!rights.Insert, "INSERT"))];
        if (missing.Length > 0)
        {
            var message =
                $"The role '{role}' has no {string.Join(", ", missing)} on {table}, which the aggregate type "
                + $"'{aggregateType}' needs. Create.JournalTable(\"{aggregateType}\", role) grants them.";
            findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
        }

        if (!superuser)
        {
            List<string> parts = [];
            if (rights.Owns)
            {
                parts.Add($"owns {table}");
            }

            string[] excess = [.. Named((rights.Update, "UPDATE"), (rights.Delete, "DELETE"), (rights.Truncate, "TRUNCATE"))];
            if (excess.Length > 0)
            {
                parts.Add($"has {string.Join(", ", excess)} on it");
            }

            if (parts.Count > 0)
            {
                var message =
                    $"The role '{role}' {string.Join(" and ", parts)}, so it can change or delete the events of the "
                    + $"aggregate type '{aggregateType}'. The store needs only SELECT and INSERT.";
                findings.Add(new(aggregateType, JournalFindingKind.ExcessPrivilege, message));
            }
        }

        return rights.Select;
    }

    // A batch of its own per table, so an error names that table.
    private static async Task ProbeSnapshotColumnsAsync(
        NpgsqlConnection connection,
        Expected entry,
        List<JournalValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        var (aggregateType, statements) = entry;
        try
        {
            await using var batch = new NpgsqlBatch(connection);
            batch.BatchCommands.Add(new NpgsqlBatchCommand(statements.SnapshotProbe));
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
        }
        catch (PostgresException exception) when (
            exception.SqlState is PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.InsufficientPrivilege)
        {
            var message =
                $"The snapshot table {SnapshotSchema.Name}.{statements.TableName} of the aggregate type "
                + $"'{aggregateType}' can't serve this build: {exception.MessageText}. Run the application's and "
                + "Cairn's migrations.";
            findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
        }
    }

    // The names of the rights whose condition holds, in order.
    private static IEnumerable<string> Named(params (bool Holds, string Right)[] rights) =>
        rights.Where(right => right.Holds).Select(right => right.Right);

    // A batch of its own per table, so an error names that table.
    private static async Task ProbeColumnsAsync(
        NpgsqlConnection connection,
        Expected entry,
        List<JournalValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        var (aggregateType, statements) = entry;
        try
        {
            await using var batch = new NpgsqlBatch(connection);
            batch.BatchCommands.Add(new NpgsqlBatchCommand(statements.Probe));
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
        }
        catch (PostgresException exception) when (
            exception.SqlState is PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.InsufficientPrivilege)
        {
            var message =
                $"The journal table {JournalSchema.Name}.{statements.TableName} of the aggregate type "
                + $"'{aggregateType}' can't serve this build: {exception.MessageText}. Run the application's and "
                + "Cairn's migrations.";
            findings.Add(new(aggregateType, JournalFindingKind.Missing, message));
        }
    }

    private readonly record struct Expected(string AggregateType, JournalTableStatements Table);

    private readonly record struct TableRights(
        bool Exists,
        bool Select,
        bool Insert,
        bool Update,
        bool Delete,
        bool Truncate,
        bool Owns);
}
