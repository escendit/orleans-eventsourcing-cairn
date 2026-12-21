// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;

using FluentMigrator.Builders.Create;
using FluentMigrator.Builders.Delete;
using FluentMigrator.Expressions;
using FluentMigrator.Infrastructure;
using FluentMigrator.Model;

/// <summary>
/// Creates and deletes journal tables in an application's migrations: <c>Create.JournalTable("sales.order")</c> and
/// <c>Delete.JournalTable("sales.order")</c>.
/// </summary>
/// <remarks>
/// Run Cairn's own migrations (see <see cref="JournalMigrationRunnerBuilderExtensions.AddCairnJournal"/>) first: they
/// create the <c>journal</c> schema, the catalog, and the shared sequence these tables use.
/// </remarks>
public static class JournalTableExpressionRootExtensions
{
    /// <summary>
    /// Creates the journal table of an aggregate type in the <c>journal</c> schema, in the current shape, and records
    /// it in the catalog <c>journal.aggregates</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The table name is derived from the aggregate type: each <c>.</c> becomes <c>_</c>, so <c>sales.order</c> gets
    /// <c>journal.sales_order</c>. It must match <c>^[a-z][a-z0-9_]*$</c> and fit PostgreSQL's 63-byte limit.
    /// </para>
    /// <para>
    /// With a <paramref name="role"/>, that role gets <c>SELECT</c> and <c>INSERT</c> on the table, and what it needs
    /// to use it: <c>USAGE</c> on the <c>journal</c> schema and the <c>journal.position</c> sequence, and
    /// <c>SELECT</c> on the catalog. With none, nothing is granted.
    /// </para>
    /// </remarks>
    /// <param name="root">The migration's <c>Create</c>.</param>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <param name="role">The role the silo runs as, or <see langword="null"/> to grant nothing.</param>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules, or <paramref name="role"/> is
    /// empty, holds a NUL, or is longer than 63 bytes.
    /// </exception>
    public static void JournalTable(this ICreateExpressionRoot root, string aggregateType, string? role = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        var tableName = JournalTableName.FromAggregateType(aggregateType);
        var grantee = role is null ? null : PostgreSqlIdentifier.Quote(role, nameof(role));
        var context = GetContext(root);

        context.Expressions.Add(Sql(CreateTable(tableName)));
        context.Expressions.Add(new InsertDataExpression
        {
            SchemaName = JournalSchema.Name,
            TableName = JournalSchema.Catalog,
            Rows =
            {
                new InsertionDataDefinition
                {
                    new("aggregate_type", aggregateType),
                    new("table_name", tableName),
                },
            },
        });

        if (grantee is not null)
        {
            context.Expressions.Add(Sql(Grant(tableName, grantee)));
        }
    }

    /// <summary>
    /// Deletes the journal table of an aggregate type, and its row in the catalog. This reverses
    /// <see cref="JournalTable(ICreateExpressionRoot, string, string?)"/>.
    /// </summary>
    /// <remarks>
    /// <b>The table holds event data, which is deleted with it.</b> The grants on the table go with it; the grants on
    /// the shared schema, sequence, and catalog stay, since other journal tables still need them.
    /// </remarks>
    /// <param name="root">The migration's <c>Delete</c>.</param>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    public static void JournalTable(this IDeleteExpressionRoot root, string aggregateType)
    {
        ArgumentNullException.ThrowIfNull(root);
        var tableName = JournalTableName.FromAggregateType(aggregateType);
        var context = GetContext(root);

        context.Expressions.Add(new DeleteDataExpression
        {
            SchemaName = JournalSchema.Name,
            TableName = JournalSchema.Catalog,
            Rows =
            {
                new DeletionDataDefinition
                {
                    new("aggregate_type", aggregateType),
                },
            },
        });
        context.Expressions.Add(Sql($"""DROP TABLE {JournalSchema.Name}."{tableName}";"""));
    }

    private static IMigrationContext GetContext(object root) =>
        root is IMigrationContextAccessor accessor
            ? accessor.GetMigrationContext()
            : throw new InvalidOperationException(
                "The journal table helpers need FluentMigrator's own Create and Delete expression roots.");

    private static ExecuteSqlStatementExpression Sql(string sql) => new() { SqlStatement = sql };

    // The SQL is written out, not generated: Create.JournalTable must create the same shape whatever FluentMigrator
    // version runs it. When the shape changes, a Cairn migration changes every catalogued table, and this changes in
    // the same pull request (see docs/agents/schema-migrations.md). PostgreSQL names the constraints and the index,
    // and keeps the names unique within the schema however long the table name is.
    private static string CreateTable(string tableName) =>
        $"""
        CREATE TABLE {JournalSchema.Name}."{tableName}" (
            organization text NOT NULL,
            aggregate_id text NOT NULL,
            version integer NOT NULL CHECK (version > 0),
            "position" bigint NOT NULL DEFAULT nextval('{JournalSchema.Name}.{JournalSchema.PositionSequence}'),
            id uuid NOT NULL UNIQUE,
            source text NOT NULL,
            type text NOT NULL,
            datacontenttype text NOT NULL,
            dataschema text,
            partitionkey text,
            data json,
            dataref text,
            correlationid uuid,
            causationid uuid,
            traceparent text,
            tracestate text,
            authtype text NOT NULL,
            authid text NOT NULL,
            occurred_at timestamptz NOT NULL,
            raised_at timestamptz NOT NULL,
            recorded_at timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY (organization, aggregate_id, version)
        );
        """;

    private static string Grant(string tableName, string grantee) =>
        $"""
        GRANT SELECT, INSERT ON TABLE {JournalSchema.Name}."{tableName}" TO {grantee};
        GRANT USAGE ON SCHEMA {JournalSchema.Name} TO {grantee};
        GRANT USAGE ON SEQUENCE {JournalSchema.Name}.{JournalSchema.PositionSequence} TO {grantee};
        GRANT SELECT ON TABLE {JournalSchema.Name}.{JournalSchema.Catalog} TO {grantee};
        """;
}
