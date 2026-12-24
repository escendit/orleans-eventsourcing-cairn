// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations.Journal;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;
using FluentMigrator.Builders.Create;
using FluentMigrator.Builders.Delete;
using FluentMigrator.Expressions;
using FluentMigrator.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests what <c>Create.JournalTable</c> and <c>Delete.JournalTable</c> add to a migration, without a database. The
/// integration tests run them on PostgreSQL.
/// </summary>
public class JournalTableExpressionRootExtensionsTests
{
    /// <summary>
    /// An aggregate type whose table name breaks the rules is rejected before anything is added to the migration.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    [Theory]
    [InlineData("Sales.Order")]
    [InlineData("sales-order")]
    [InlineData("sales.order\"; DROP SCHEMA journals; --")]
    public void GivenInvalidAggregateTypeWhenCreatingAJournalTableThenThrowsAndAddsNothing(string aggregateType)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(
            () => new CreateExpressionRoot(context).JournalTable(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// An aggregate type whose table name breaks the rules is rejected by <c>Delete.JournalTable</c> too, including
    /// the names of the shared catalog and sequence, so it can never drop them.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    [Theory]
    [InlineData("Sales.Order")]
    [InlineData("aggregates")]
    [InlineData("position")]
    public void GivenInvalidAggregateTypeWhenDeletingAJournalTableThenThrowsAndAddsNothing(string aggregateType)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(
            () => new DeleteExpressionRoot(context).JournalTable(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// A role that can't be an identifier is rejected before anything is added to the migration, and so is
    /// <c>public</c>: PostgreSQL reads it, even quoted, as <c>PUBLIC</c>, which would grant to every role.
    /// </summary>
    /// <param name="role">The role.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("journal\0writer")]
    [InlineData("public")]
    public void GivenInvalidRoleWhenCreatingAJournalTableThenThrowsAndAddsNothing(string role)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(
            () => new CreateExpressionRoot(context).JournalTable("sales.order", role));

        Assert.Equal("role", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// The role is quoted in every grant, so it can't change the statement.
    /// </summary>
    [Fact]
    public void GivenRoleWhenCreatingAJournalTableThenGrantsToTheQuotedRole()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order", "journal \"writer\"");

        var grants = Assert.Single(Sql(context), sql => sql.StartsWith("GRANT", StringComparison.Ordinal));
        Assert.Equal(
            """"
            GRANT SELECT, INSERT ON TABLE journals."sales_order" TO "journal ""writer""";
            GRANT USAGE ON SCHEMA journals TO "journal ""writer""";
            GRANT USAGE ON SEQUENCE journals.position TO "journal ""writer""";
            GRANT SELECT ON TABLE journals.aggregates TO "journal ""writer""";
            DO 'BEGIN IF to_regclass(''journals.schema_version'') IS NOT NULL THEN GRANT SELECT ON TABLE journals.schema_version TO "journal ""writer"""; END IF; END';
            """",
            grants);
    }

    /// <summary>
    /// The view is granted in a quoted block, so a role with a quote in its name can't end the block early.
    /// </summary>
    [Fact]
    public void GivenRoleWithAQuoteWhenCreatingAJournalTableThenEscapesItInTheViewGrant()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order", "journal'writer");

        var grants = Assert.Single(Sql(context), sql => sql.StartsWith("GRANT", StringComparison.Ordinal));
        Assert.EndsWith(
            """
            DO 'BEGIN IF to_regclass(''journals.schema_version'') IS NOT NULL THEN GRANT SELECT ON TABLE journals.schema_version TO "journal''writer"; END IF; END';
            """,
            grants,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// With no role, nothing is granted.
    /// </summary>
    [Fact]
    public void GivenNoRoleWhenCreatingAJournalTableThenGrantsNothing()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        Assert.NotEmpty(context.Expressions);
        Assert.DoesNotContain(Sql(context), sql => sql.Contains("GRANT", StringComparison.Ordinal));
    }

    /// <summary>
    /// The table is recorded in the catalog under its aggregate type.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenCreatingAJournalTableThenRecordsItInTheCatalog()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        var insert = Assert.Single(context.Expressions.OfType<InsertDataExpression>());
        Assert.Equal("journals", insert.SchemaName);
        Assert.Equal("aggregates", insert.TableName);
        var row = Assert.Single(insert.Rows);
        Assert.Equal(
            [new("aggregate_type", "sales.order"), new("table_name", "sales_order")],
            row);
    }

    /// <summary>
    /// <c>Create.JournalTable</c> first checks at migration time that its names are free, then creates the table, its
    /// named constraints, and its catalog row, in that order, then grants, and then creates the snapshot table.
    /// </summary>
    [Fact]
    public void GivenRoleWhenCreatingAJournalTableThenAddsTheExpressionsInOrder()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order", "journal_writer");

        Assert.Collection(
            context.Expressions,
            expression => Assert.NotNull(Assert.IsType<PerformDBOperationExpression>(expression).Operation),
            expression => Assert.IsType<CreateTableExpression>(expression),
            expression => Assert.IsType<CreateConstraintExpression>(expression),
            expression => Assert.IsType<CreateIndexExpression>(expression),
            expression => Assert.IsType<ExecuteSqlStatementExpression>(expression),
            expression => Assert.IsType<InsertDataExpression>(expression),
            expression => Assert.IsType<ExecuteSqlStatementExpression>(expression),
            expression => Assert.IsType<ExecuteSqlStatementExpression>(expression));
    }

    /// <summary>
    /// The table is created in the <c>journals</c> schema with every column, in order, and the named primary key.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenCreatingAJournalTableThenCreatesEveryColumnWithTheNamedPrimaryKey()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        var table = Assert.Single(context.Expressions.OfType<CreateTableExpression>());
        Assert.Equal("journals", table.SchemaName);
        Assert.Equal("sales_order", table.TableName);
        Assert.Equal(
            [
                "organization", "aggregate_id", "version", "position", "id", "source", "type", "datacontenttype",
                "dataschema", "partitionkey", "data", "dataref", "correlationid", "causationid", "traceparent",
                "tracestate", "authtype", "authid", "occurred_at", "raised_at", "recorded_at", "transaction_id",
            ],
            table.Columns.Select(column => column.Name));
        Assert.Equal(
            ["organization", "aggregate_id", "version"],
            table.Columns.Where(column => column.IsPrimaryKey).Select(column => column.Name));
        Assert.All(
            table.Columns.Where(column => column.IsPrimaryKey),
            column => Assert.Equal("sales_order_pkey", column.PrimaryKeyName));
        Assert.Equal("json", Assert.Single(table.Columns, column => column.Name == "data").CustomType);
    }

    /// <summary>
    /// The table has the relay's column, <c>transaction_id xid8 NOT NULL</c>, whose default is the inserting
    /// transaction's id, and the relay's index on <c>(transaction_id, position)</c> (ADR 0007).
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenCreatingAJournalTableThenAddsTheRelayColumnAndIndex()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        var table = Assert.Single(context.Expressions.OfType<CreateTableExpression>());
        var column = Assert.Single(table.Columns, column => column.Name == "transaction_id");
        Assert.Equal("xid8", column.CustomType);
        Assert.False(column.IsNullable);
        Assert.Equal("pg_current_xact_id()", Assert.IsType<RawSql>(column.DefaultValue).Value);
        var index = Assert.Single(context.Expressions.OfType<CreateIndexExpression>()).Index;
        Assert.Equal("sales_order_relay_idx", index.Name);
        Assert.Equal("journals", index.SchemaName);
        Assert.Equal("sales_order", index.TableName);
        Assert.Equal(["transaction_id", "position"], index.Columns.Select(indexColumn => indexColumn.Name));
    }

    /// <summary>
    /// <c>id</c> is unique, and <c>version</c> is checked, under names of their own.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenCreatingAJournalTableThenNamesTheUniqueAndCheckConstraints()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        var unique = Assert.Single(context.Expressions.OfType<CreateConstraintExpression>());
        Assert.Equal("sales_order_id_key", unique.Constraint.ConstraintName);
        Assert.Equal("journals", unique.Constraint.SchemaName);
        Assert.Equal("sales_order", unique.Constraint.TableName);
        Assert.Equal(["id"], unique.Constraint.Columns);
        Assert.Equal(
            """
            ALTER TABLE journals."sales_order"
                ADD CONSTRAINT "sales_order_version_check" CHECK (version > 0);
            """,
            Assert.Single(Sql(context), sql => sql.StartsWith("ALTER TABLE", StringComparison.Ordinal)));
    }

    /// <summary>
    /// <c>Delete.JournalTable</c> first checks the catalog and the tables at migration time, then deletes the catalog
    /// row of that aggregate type and table, then drops the snapshot table, if the <c>snapshots</c> schema exists, and
    /// then the journal table.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenDeletingAJournalTableThenChecksThenDeletesTheRowThenDropsTheTables()
    {
        var context = CreateContext();

        new DeleteExpressionRoot(context).JournalTable("sales.order");

        Assert.Collection(
            context.Expressions,
            expression => Assert.NotNull(Assert.IsType<PerformDBOperationExpression>(expression).Operation),
            expression =>
            {
                var delete = Assert.IsType<DeleteDataExpression>(expression);
                Assert.Equal("journals", delete.SchemaName);
                Assert.Equal("aggregates", delete.TableName);
                Assert.Equal(
                    [new("aggregate_type", "sales.order"), new("table_name", "sales_order")],
                    Assert.Single(delete.Rows));
            },
            expression => Assert.Equal(
                """DROP TABLE IF EXISTS snapshots."sales_order";""",
                Assert.IsType<ExecuteSqlStatementExpression>(expression).SqlStatement),
            expression =>
            {
                var drop = Assert.IsType<DeleteTableExpression>(expression);
                Assert.Equal("journals", drop.SchemaName);
                Assert.Equal("sales_order", drop.TableName);
            });
    }

    /// <summary>
    /// The snapshot table is created from the one statement Cairn's migration also uses, only if the
    /// <c>snapshots</c> schema exists, and granted to the quoted role: <c>SELECT</c>, <c>INSERT</c>, and
    /// <c>UPDATE</c>, and <c>USAGE</c> on the schema.
    /// </summary>
    [Fact]
    public void GivenRoleWhenCreatingAJournalTableThenCreatesAndGrantsTheSnapshotTable()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order", "journal \"writer\"");

        Assert.Equal(
            "DO 'BEGIN IF to_regnamespace(''snapshots'') IS NOT NULL THEN "
            + $"EXECUTE format(''{SnapshotTable.CreateStatement}'', ''sales_order'', ''sales_order_pkey'', "
            + "''sales_order_version_check''); "
            + "GRANT SELECT, INSERT, UPDATE ON TABLE snapshots.\"sales_order\" TO \"journal \"\"writer\"\"\"; "
            + "GRANT USAGE ON SCHEMA snapshots TO \"journal \"\"writer\"\"\"; "
            + "END IF; END';",
            Assert.Single(Sql(context), sql => sql.StartsWith("DO 'BEGIN IF to_regnamespace", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The snapshot table is created in a quoted block, so a role with a quote in its name can't end it early.
    /// </summary>
    [Fact]
    public void GivenRoleWithAQuoteWhenCreatingAJournalTableThenEscapesItInTheSnapshotGrant()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order", "journal'writer");

        Assert.EndsWith(
            "GRANT USAGE ON SCHEMA snapshots TO \"journal''writer\"; END IF; END';",
            Assert.Single(Sql(context), sql => sql.StartsWith("DO 'BEGIN IF to_regnamespace", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// With no role, the snapshot table is still created, and granted to nobody.
    /// </summary>
    [Fact]
    public void GivenNoRoleWhenCreatingAJournalTableThenCreatesTheSnapshotTableWithoutGrants()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        Assert.Equal(
            "DO 'BEGIN IF to_regnamespace(''snapshots'') IS NOT NULL THEN "
            + $"EXECUTE format(''{SnapshotTable.CreateStatement}'', ''sales_order'', ''sales_order_pkey'', "
            + "''sales_order_version_check''); "
            + "END IF; END';",
            Assert.Single(Sql(context), sql => sql.StartsWith("DO 'BEGIN IF to_regnamespace", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The snapshot table's statement has the columns of ADR 0004, all <c>NOT NULL</c>, its primary key on the
    /// stream, and its check, and no quote, so it can be nested in a quoted block.
    /// </summary>
    [Fact]
    public void GivenSnapshotTableWhenReadingItsStatementThenHasTheShapeAndNoQuote()
    {
        Assert.Equal(
            "CREATE TABLE snapshots.%1$I ("
            + "organization text NOT NULL, aggregate_id text NOT NULL, version integer NOT NULL, "
            + "event_id uuid NOT NULL, state_version integer NOT NULL, state_hash text NOT NULL, data json NOT NULL, "
            + "recorded_at timestamptz NOT NULL DEFAULT now(), "
            + "CONSTRAINT %2$I PRIMARY KEY (organization, aggregate_id), "
            + "CONSTRAINT %3$I CHECK (version > 0 AND state_version > 0))",
            SnapshotTable.CreateStatement);
    }

    private static MigrationContext CreateContext() =>
        new(querySchema: null!, new ServiceCollection().BuildServiceProvider(), connection: null);

    private static IEnumerable<string> Sql(MigrationContext context) =>
        context.Expressions.OfType<ExecuteSqlStatementExpression>().Select(expression => expression.SqlStatement);
}
