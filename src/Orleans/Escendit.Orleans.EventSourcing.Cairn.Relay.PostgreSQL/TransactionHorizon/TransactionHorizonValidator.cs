// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

using System.Globalization;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Npgsql;

/// <summary>
/// The transaction horizon's startup checks (see ADR 0007), connected as the relay is, so they see the rights of the
/// relay's role. They only read: the role, the schema version, the schemas' <c>USAGE</c>, the catalog, the rights on
/// and the columns of each journal table the relay reads and of <c>relays.checkpoints</c>, and the relay's indexes.
/// </summary>
/// <remarks>
/// Everything that's wrong is reported at once, apart from what makes the rest unreadable: a schema that's too old, no
/// <c>USAGE</c> on <c>journals</c>, or a catalog the role can't read. A missing or invalid index is a warning; rights
/// beyond what the relay needs are reported as <see cref="TransactionHorizonOptions.PrivilegeCheck"/> says, and a
/// superuser's only once, for the whole journal.
/// </remarks>
/// <param name="dataSource">The relay's data source.</param>
/// <param name="options">The relay's options, validated.</param>
internal sealed class TransactionHorizonValidator(NpgsqlDataSource dataSource, TransactionHorizonOptions options)
{
    private const string Catalog = $"{JournalSchema.Name}.{JournalSchema.Catalog}";
    private const string SchemaVersionView = $"{JournalSchema.Name}.{JournalSchema.SchemaVersionView}";
    private const string Checkpoints = $"{RelaySchema.Name}.{RelaySchema.Checkpoints}";

    /// <summary>
    /// Runs the checks.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The findings; none when everything is in place.</returns>
    public async Task<IReadOnlyList<RelayValidationFinding>> ValidateAsync(
        string relay,
        CancellationToken cancellationToken)
    {
        List<RelayValidationFinding> findings = [];
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var (role, superuser) = await ReadRoleAsync(connection, cancellationToken);
        if (superuser)
        {
            var message =
                $"The role '{role}' is a superuser, so it can change and delete every event in the journal. Connect the "
                + "relay as a role with only the rights Create.RelayAccess grants.";
            Excess(findings, null, message);
        }

        // Before the schema version, which is read from the journals schema: without USAGE on it, that read fails
        // for want of the USAGE, not of SELECT on the view.
        var (journals, relays) = await ReadSchemaUsageAsync(connection, cancellationToken);
        if (!journals)
        {
            var message =
                $"The role '{role}' has no USAGE on the schema {JournalSchema.Name}, so the relay can't read the "
                + "journal. Create.RelayAccess grants it.";
            findings.Add(Error(null, message));
            return findings;
        }

        if (await CheckSchemaVersionAsync(connection, role, cancellationToken) is { } versionFinding)
        {
            findings.Add(versionFinding);
            return findings;
        }

        if (!relays)
        {
            var message =
                $"The role '{role}' has no USAGE on the schema {RelaySchema.Name}, so the relay can't keep its "
                + "checkpoints. Create.RelayAccess grants it.";
            findings.Add(Error(null, message));
        }

        var catalog = await ReadCatalogAsync(connection, role, findings, cancellationToken);
        if (catalog is null)
        {
            return findings;
        }

        CheckCatalog(relay, catalog, findings);
        var aggregateTypes = TransactionHorizonStrategy.Select(catalog, options).ToList();
        await CheckJournalTablesAsync(connection, role, superuser, aggregateTypes, findings, cancellationToken);
        if (relays)
        {
            await CheckCheckpointsAsync(connection, role, superuser, findings, cancellationToken);
        }

        return findings;
    }

    private static RelayValidationFinding Error(string? aggregateType, string message) =>
        new(aggregateType, RelayFindingSeverity.Error, message);

    // The names of the rights whose condition holds, in order.
    private static string[] Named(params (bool Holds, string Right)[] rights) =>
        [.. rights.Where(right => right.Holds).Select(right => right.Right)];

    // Describes the rights on a table beyond what the relay needs, SELECT, and on the checkpoints INSERT and UPDATE,
    // or returns null if it has none.
    private static string? DescribeExcess(
        string role,
        string table,
        TableRights rights,
        string consequence,
        bool includeInsert,
        bool includeUpdate = true)
    {
        List<string> parts = [];
        if (rights.Owns)
        {
            parts.Add($"owns {table}");
        }

        var excess = Named(
            (includeInsert && rights.Insert, "INSERT"),
            (includeUpdate && rights.Update, "UPDATE"),
            (rights.Delete, "DELETE"),
            (rights.Truncate, "TRUNCATE"));
        if (excess.Length > 0)
        {
            parts.Add($"has {string.Join(", ", excess)} on {(rights.Owns ? "it" : table)}");
        }

        return parts.Count == 0
            ? null
            : $"The role '{role}' {string.Join(" and ", parts)}, so it can {consequence}. The relay needs only the "
                + "rights Create.RelayAccess grants.";
    }

    private static async Task<(string Role, bool Superuser)> ReadRoleAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(TransactionHorizonStatements.Role, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (reader.GetString(0), reader.GetBoolean(1))
            : (connection.UserName ?? string.Empty, false);
    }

    private static async Task<RelayValidationFinding?> CheckSchemaVersionAsync(
        NpgsqlConnection connection,
        string role,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var command = new NpgsqlCommand(TransactionHorizonStatements.SchemaVersion, connection);
            var version = await command.ExecuteScalarAsync(cancellationToken) as long?;
            if (version >= RelaySchema.RequiredVersion)
            {
                return null;
            }

            var found = version?.ToString(CultureInfo.InvariantCulture) ?? "none";
            var message =
                $"Cairn's schema is at version {found}, older than {RelaySchema.RequiredVersion}, which the relay "
                + "needs: run Cairn's migrations.";
            return Error(null, message);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            var message =
                $"Cairn's schema has no {SchemaVersionView}, so it's older than the version the relay needs: run "
                + "Cairn's migrations.";
            return Error(null, message);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            var message =
                $"The role '{role}' has no SELECT on {SchemaVersionView}, so the schema version can't be checked: "
                + "grant it with Create.RelayAccess.";
            return Error(null, message);
        }
    }

    private static async Task<(bool Journals, bool Relays)> ReadSchemaUsageAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(TransactionHorizonStatements.SchemaUsage, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetBoolean(0), reader.GetBoolean(1));
    }

    // The catalog's rows, or null when the role can't read it, which is then a finding.
    private static async Task<Dictionary<string, CataloguedTable>?> ReadCatalogAsync(
        NpgsqlConnection connection,
        string role,
        List<RelayValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        try
        {
            return await TransactionHorizonStrategy.ReadCatalogAsync(connection, cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            var message =
                $"The role '{role}' has no SELECT on the catalog {Catalog}, so the relay can't list the aggregate "
                + "types. Create.RelayAccess grants it.";
            findings.Add(Error(null, message));
            return null;
        }
    }

    private static async Task<List<string>> ReadIndexesAsync(
        NpgsqlConnection connection,
        List<TransactionHorizonStatements> tables,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(TransactionHorizonStatements.RelayIndexes, connection);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. tables.Select(table => table.TableName)] });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. tables.Select(table => table.IndexName)] });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<string> states = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            states.Add(reader.GetString(0));
        }

        return states;
    }

    // Runs a statement that returns no row, and tells why it failed for a missing column or right, if it did.
    private static async Task<string?> ProbeAsync(
        NpgsqlConnection connection,
        string statement,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var batch = new NpgsqlBatch(connection);
            batch.BatchCommands.Add(new NpgsqlBatchCommand(statement));
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
            return null;
        }
        catch (PostgresException exception) when (
            exception.SqlState is PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.InsufficientPrivilege)
        {
            return exception.MessageText;
        }
    }

    // Catalogued with the derived table, which exists, but without the relay's column.
    private static bool IsNotOptedIn(Dictionary<string, CataloguedTable> catalog, string aggregateType) =>
        catalog.TryGetValue(aggregateType, out var table)
        && table.IsNotOptedIn
        && string.Equals(TransactionHorizonStrategy.Derive(aggregateType), table.TableName, StringComparison.Ordinal);

    private void CheckCatalog(string relay, Dictionary<string, CataloguedTable> catalog, List<RelayValidationFinding> findings)
    {
        foreach (var (aggregateType, (tableName, _, _)) in catalog)
        {
            if (!string.Equals(TransactionHorizonStrategy.Derive(aggregateType), tableName, StringComparison.Ordinal))
            {
                var message =
                    $"The aggregate type '{aggregateType}' is catalogued with the table '{tableName}', which isn't "
                    + "the name derived from it, so the relay doesn't read it.";
                findings.Add(Error(aggregateType, message));
            }
        }

        foreach (var aggregateType in options.AggregateTypes.Where(type => !catalog.ContainsKey(type)))
        {
            var message =
                $"The aggregate type '{aggregateType}' is listed in {nameof(TransactionHorizonOptions.AggregateTypes)}, "
                + $"but isn't in {Catalog}.";
            findings.Add(Error(aggregateType, message));
        }

        foreach (var aggregateType in options.AggregateTypes.Where(type => IsNotOptedIn(catalog, type)))
        {
            var message =
                $"The journal table {JournalSchema.Name}.{catalog[aggregateType].TableName} of the aggregate type "
                + $"'{aggregateType}', listed in {nameof(TransactionHorizonOptions.AggregateTypes)}, has no "
                + $"{RelaySchema.TransactionIdColumn} column, so the relay can't read it. Opt it in with "
                + $"Create.RelaySource(\"{aggregateType}\") in a migration.";
            findings.Add(Error(aggregateType, message));
        }

        var collisions = RelayLockKey.FindCollisions(relay, TransactionHorizonStrategy.Select(catalog, options));
        if (collisions.Count > 0)
        {
            findings.Add(Error(null, TransactionHorizonStrategy.DescribeCollisions(relay, collisions)));
        }
    }

    private void Excess(List<RelayValidationFinding> findings, string? aggregateType, string message)
    {
        var severity = options.PrivilegeCheck switch
        {
            RelayPrivilegeCheck.Warn => RelayFindingSeverity.Warning,
            RelayPrivilegeCheck.Fail => RelayFindingSeverity.Error,
            _ => (RelayFindingSeverity?)null,
        };
        if (severity is { } reported)
        {
            findings.Add(new RelayValidationFinding(aggregateType, reported, message));
        }
    }

    private async Task CheckJournalTablesAsync(
        NpgsqlConnection connection,
        string role,
        bool superuser,
        List<string> aggregateTypes,
        List<RelayValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        var tables = aggregateTypes.Select(TransactionHorizonStatements.For).ToList();

        // The catalog's own rights, beyond the SELECT that reading it showed.
        string[] names = [JournalSchema.Catalog, .. tables.Select(table => table.TableName)];
        var rights = await TableRights.ReadAsync(connection, JournalSchema.Name, names, cancellationToken);
        if (!superuser)
        {
            ReportExcess(findings, null, DescribeExcess(role, Catalog, rights[0], "change the catalog", includeInsert: true));
        }

        var indexes = await ReadIndexesAsync(connection, tables, cancellationToken);
        for (var i = 0; i < tables.Count; i++)
        {
            var (aggregateType, table, tableRights) = (aggregateTypes[i], tables[i], rights[i + 1]);
            var qualified = $"{JournalSchema.Name}.{table.TableName}";
            if (!tableRights.Exists)
            {
                var message =
                    $"The journal table {qualified} of the aggregate type '{aggregateType}' doesn't exist, although "
                    + $"{Catalog} lists it. Create it with Create.JournalTable(\"{aggregateType}\", role).";
                findings.Add(Error(aggregateType, message));
                continue;
            }

            if (!superuser)
            {
                ReportExcess(
                    findings,
                    aggregateType,
                    DescribeExcess(role, qualified, tableRights, "change or delete its events", includeInsert: true));
            }

            if (!tableRights.Select)
            {
                var message =
                    $"The role '{role}' has no SELECT on {qualified}, so the relay can't read the aggregate type "
                    + $"'{aggregateType}'. Run Create.RelayAccess(role) again, or Create.RelayAccess(role, "
                    + $"\"{aggregateType}\"), in the migration that creates its journal table.";
                findings.Add(Error(aggregateType, message));
                continue;
            }

            if (await ProbeAsync(connection, table.Probe, cancellationToken) is { } problem)
            {
                var message =
                    $"The journal table {qualified} of the aggregate type '{aggregateType}' can't serve the relay: "
                    + $"{problem}. Run Cairn's migrations.";
                findings.Add(Error(aggregateType, message));
            }

            var index = $"{JournalSchema.Name}.{table.IndexName}";
            var indexProblem = indexes[i] switch
            {
                "missing" => $"has no index {index}",
                "invalid" => $"has an invalid index {index}, which a concurrent build that failed leaves behind",
                "other" => $"has an index {index} that isn't on ({RelaySchema.TransactionIdColumn}, position)",
                _ => null,
            };
            if (indexProblem is not null)
            {
                var message =
                    $"The journal table {qualified} of the aggregate type '{aggregateType}' {indexProblem}, so the "
                    + "relay reads the whole table for every batch. Run "
                    + $"Create.RelaySource(\"{aggregateType}\") again, in a migration, which builds it.";
                findings.Add(new RelayValidationFinding(aggregateType, RelayFindingSeverity.Warning, message));
            }
        }
    }

    private async Task CheckCheckpointsAsync(
        NpgsqlConnection connection,
        string role,
        bool superuser,
        List<RelayValidationFinding> findings,
        CancellationToken cancellationToken)
    {
        var rights = (await TableRights.ReadAsync(connection, RelaySchema.Name, [RelaySchema.Checkpoints], cancellationToken))[0];
        if (!rights.Exists)
        {
            findings.Add(Error(null, $"The table {Checkpoints} doesn't exist: run Cairn's migrations."));
            return;
        }

        var missing = Named((!rights.Select, "SELECT"), (!rights.Insert, "INSERT"), (!rights.Update, "UPDATE"));
        if (missing.Length > 0)
        {
            var message =
                $"The role '{role}' has no {string.Join(", ", missing)} on {Checkpoints}, which the relay keeps its "
                + "checkpoints in. Create.RelayAccess grants them.";
            findings.Add(Error(null, message));
        }

        if (!superuser)
        {
            ReportExcess(
                findings,
                null,
                DescribeExcess(role, Checkpoints, rights, "delete the relays' checkpoints", includeInsert: false, includeUpdate: false));
        }

        if (rights.Select && await ProbeAsync(connection, TransactionHorizonStatements.CheckpointsProbe, cancellationToken) is { } problem)
        {
            findings.Add(Error(null, $"The table {Checkpoints} can't serve the relay: {problem}. Run Cairn's migrations."));
        }
    }

    private void ReportExcess(List<RelayValidationFinding> findings, string? aggregateType, string? message)
    {
        if (message is not null)
        {
            Excess(findings, aggregateType, message);
        }
    }
}
