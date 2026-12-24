// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;

using System.Data;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using FluentMigrator.Builders.Create;
using FluentMigrator.Builders.Delete;
using FluentMigrator.Expressions;
using FluentMigrator.Infrastructure;

/// <summary>
/// Grants and revokes what the relay's role needs, in an application's migrations:
/// <c>Create.RelayAccess("cairn_relay")</c>, <c>Create.RelayAccess("cairn_relay", "sales.order")</c>, and
/// <c>Delete.RelayAccess("cairn_relay")</c> (see ADR 0007).
/// </summary>
/// <remarks>
/// Run Cairn's migrations first: they create the <c>relays</c> schema and its checkpoints. The relay's role is its
/// own, never the silo's or the eraser's: it reads the journal, and can't change or delete an event.
/// <c>Create.JournalTable</c> grants nothing to it, so call <c>Create.RelayAccess</c> again in the migration that adds
/// an aggregate type.
/// </remarks>
public static class RelayAccessExpressionRootExtensions
{
    private const string Catalog = $"{JournalSchema.Name}.{JournalSchema.Catalog}";

    private const string Checkpoints = $"{RelaySchema.Name}.{RelaySchema.Checkpoints}";

    private const string RelaySchemaQuery =
        $"SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = '{RelaySchema.Name}'";

    // Lists the listed aggregate types that have no catalog row naming the table derived from them. Constant, with
    // the aggregate types and their table names as parameters.
    private const string UncataloguedQuery =
        $"""
        SELECT listed.aggregate_type
        FROM unnest(@aggregate_types, @table_names) AS listed (aggregate_type, table_name)
        WHERE NOT EXISTS (
            SELECT 1 FROM {Catalog} AS catalog
            WHERE catalog.aggregate_type = listed.aggregate_type AND catalog.table_name = listed.table_name)
        ORDER BY listed.aggregate_type
        """;

    /// <summary>
    /// Grants the relay's role what it needs to relay every aggregate type in the catalog: <c>SELECT</c> on each
    /// journal table, on <c>journals.aggregates</c>, and on <c>journals.schema_version</c>; <c>SELECT</c>,
    /// <c>INSERT</c>, and <c>UPDATE</c> on <c>relays.checkpoints</c>; and <c>USAGE</c> on the <c>journals</c> and
    /// <c>relays</c> schemas.
    /// </summary>
    /// <remarks>
    /// It grants the tables catalogued when the migration runs, and can run again: call it again in the migration that
    /// adds an aggregate type. When the migration runs, it first checks that the <c>relays</c> schema exists, and
    /// throws an <see cref="InvalidOperationException"/> if it doesn't, granting nothing.
    /// </remarks>
    /// <param name="root">The migration's <c>Create</c>.</param>
    /// <param name="role">The role the relay runs as.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="role"/> is empty, holds a NUL, is longer than 63 bytes, or is <c>public</c>.
    /// </exception>
    public static void RelayAccess(this ICreateExpressionRoot root, string role)
    {
        ArgumentNullException.ThrowIfNull(root);
        var grantee = QuoteRole(role);
        var context = GetContext(root);

        context.Expressions.Add(EnsureRelaySchema());
        context.Expressions.Add(Sql(GrantShared(grantee)));
        context.Expressions.Add(Sql(ForEachCatalogued("GRANT SELECT ON TABLE {0}.%I TO %I", role)));
    }

    /// <summary>
    /// Grants the relay's role what it needs to relay the listed aggregate types only: <c>SELECT</c> on their journal
    /// tables, and what <see cref="RelayAccess(ICreateExpressionRoot, string)"/> grants besides the journal tables.
    /// </summary>
    /// <remarks>
    /// It can run again, and can be called again with more aggregate types. When the migration runs, it first checks
    /// that the <c>relays</c> schema exists, and that each aggregate type has a catalog row that names the table
    /// derived from it. If not, it throws an <see cref="InvalidOperationException"/> that names them, and grants
    /// nothing.
    /// </remarks>
    /// <param name="root">The migration's <c>Create</c>.</param>
    /// <param name="role">The role the relay runs as.</param>
    /// <param name="aggregateTypes">The aggregate types, such as <c>sales.order</c>. At least one.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="role"/> is empty, holds a NUL, is longer than 63 bytes, or is <c>public</c>;
    /// <paramref name="aggregateTypes"/> is empty; or the table name derived from one of them breaks the rules.
    /// </exception>
    public static void RelayAccess(this ICreateExpressionRoot root, string role, params string[] aggregateTypes)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(aggregateTypes);
        var grantee = QuoteRole(role);
        if (aggregateTypes.Length == 0)
        {
            throw new ArgumentException(
                "List at least one aggregate type, or call RelayAccess(role) to grant every catalogued one.",
                nameof(aggregateTypes));
        }

        var listed = aggregateTypes
            .Distinct(StringComparer.Ordinal)
            .Select(aggregateType => (AggregateType: aggregateType, TableName: JournalTableName.FromAggregateType(aggregateType)))
            .ToArray();
        var context = GetContext(root);

        context.Expressions.Add(EnsureRelaySchema());
        context.Expressions.Add(new PerformDBOperationExpression
        {
            Description = "Check that every aggregate type granted to the relay is catalogued",
            Operation = (connection, transaction) => EnsureCatalogued(connection, transaction, listed),
        });
        context.Expressions.Add(Sql(GrantShared(grantee)));
        foreach (var (_, tableName) in listed)
        {
            context.Expressions.Add(Sql($"GRANT SELECT ON TABLE {JournalSchema.Name}.\"{tableName}\" TO {grantee};"));
        }
    }

    /// <summary>
    /// Revokes from the relay's role what <see cref="RelayAccess(ICreateExpressionRoot, string)"/> grants:
    /// <c>SELECT</c> on every catalogued journal table, and the catalog, the version view, the checkpoints, and the
    /// schemas. This is the <c>Down()</c> of either <c>Create.RelayAccess</c>.
    /// </summary>
    /// <remarks>
    /// When the migration runs, it first checks that the <c>relays</c> schema exists, and throws an
    /// <see cref="InvalidOperationException"/> if it doesn't, revoking nothing. Roll the application's migrations back
    /// before Cairn's.
    /// </remarks>
    /// <param name="root">The migration's <c>Delete</c>.</param>
    /// <param name="role">The role the relay runs as.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="role"/> is empty, holds a NUL, is longer than 63 bytes, or is <c>public</c>.
    /// </exception>
    public static void RelayAccess(this IDeleteExpressionRoot root, string role)
    {
        ArgumentNullException.ThrowIfNull(root);
        var grantee = QuoteRole(role);
        var context = GetContext(root);

        context.Expressions.Add(EnsureRelaySchema());
        context.Expressions.Add(Sql(ForEachCatalogued("REVOKE SELECT ON TABLE {0}.%I FROM %I", role)));
        context.Expressions.Add(Sql(
            $"""
            REVOKE SELECT, INSERT, UPDATE ON TABLE {Checkpoints} FROM {grantee};
            REVOKE USAGE ON SCHEMA {RelaySchema.Name} FROM {grantee};
            REVOKE SELECT ON TABLE {JournalSchema.Name}.{JournalSchema.SchemaVersionView} FROM {grantee};
            REVOKE SELECT ON TABLE {Catalog} FROM {grantee};
            REVOKE USAGE ON SCHEMA {JournalSchema.Name} FROM {grantee};
            """));
    }

    private static IMigrationContext GetContext(object root) =>
        root is IMigrationContextAccessor accessor
            ? accessor.GetMigrationContext()
            : throw new InvalidOperationException(
                "The relay access helpers need FluentMigrator's own Create and Delete expression roots.");

    // PostgreSQL reads "public", even quoted, as PUBLIC: every role, present and future.
    private static string QuoteRole(string role) =>
        string.Equals(role, "public", StringComparison.Ordinal)
            ? throw new ArgumentException(
                "The role must not be 'public', which PostgreSQL reads as PUBLIC and would grant to every role.",
                nameof(role))
            : PostgreSqlIdentifier.Quote(role, nameof(role));

    private static ExecuteSqlStatementExpression Sql(string sql) => new() { SqlStatement = sql };

    private static string GrantShared(string grantee) =>
        $"""
        GRANT USAGE ON SCHEMA {JournalSchema.Name} TO {grantee};
        GRANT SELECT ON TABLE {Catalog} TO {grantee};
        GRANT SELECT ON TABLE {JournalSchema.Name}.{JournalSchema.SchemaVersionView} TO {grantee};
        GRANT USAGE ON SCHEMA {RelaySchema.Name} TO {grantee};
        GRANT SELECT, INSERT, UPDATE ON TABLE {Checkpoints} TO {grantee};
        """;

    // Runs one statement for every catalogued journal table, with the table and the role quoted by format('%I'). The
    // role is a literal in the block, and the block's body is a quoted string, so every quote in it is doubled. The
    // lock keeps an application from adding a table to the catalog meanwhile.
    private static string ForEachCatalogued(string statement, string role)
    {
        var template = string.Format(System.Globalization.CultureInfo.InvariantCulture, statement, JournalSchema.Name);
        var body =
            "DECLARE journal_table text; BEGIN "
            + $"LOCK TABLE {Catalog} IN SHARE ROW EXCLUSIVE MODE; "
            + $"FOR journal_table IN SELECT table_name FROM {Catalog} ORDER BY table_name LOOP "
            + $"EXECUTE format('{template}', journal_table, {Literal(role)}); "
            + "END LOOP; END";
        return $"DO {Literal(body)};";
    }

    private static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static PerformDBOperationExpression EnsureRelaySchema() =>
        new()
        {
            Description = $"Check that Cairn's migrations created the {RelaySchema.Name} schema",
            Operation = (connection, transaction) =>
            {
                using var command = CreateCommand(connection, transaction, RelaySchemaQuery);
                if (command.ExecuteScalar() is null)
                {
                    throw new InvalidOperationException(
                        $"The schema {RelaySchema.Name} doesn't exist, so the relay's role can't be granted its "
                        + "checkpoints: run Cairn's migrations first. Nothing was granted.");
                }
            },
        };

    private static void EnsureCatalogued(
        IDbConnection connection,
        IDbTransaction transaction,
        (string AggregateType, string TableName)[] listed)
    {
        using var command = CreateCommand(connection, transaction, UncataloguedQuery);
        AddParameter(command, "aggregate_types", listed.Select(type => type.AggregateType).ToArray());
        AddParameter(command, "table_names", listed.Select(type => type.TableName).ToArray());

        List<string> uncatalogued = [];
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                uncatalogued.Add(reader.GetString(0));
            }
        }

        if (uncatalogued.Count > 0)
        {
            throw new InvalidOperationException(
                "The relay's role can't be granted aggregate types that aren't in "
                + $"{Catalog}: {string.Join(", ", uncatalogued.Select(type => $"'{type}'"))}. Nothing was granted.");
        }
    }

    private static IDbCommand CreateCommand(IDbConnection connection, IDbTransaction transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static void AddParameter(IDbCommand command, string name, string[] value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
