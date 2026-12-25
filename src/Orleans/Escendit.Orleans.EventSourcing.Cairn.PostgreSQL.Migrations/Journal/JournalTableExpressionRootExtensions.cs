// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;

using System.Data;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using FluentMigrator;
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
/// create the <c>journals</c> schema, the catalog, and the shared sequence these tables use.
/// </remarks>
public static class JournalTableExpressionRootExtensions
{
    // Lists what already takes a name Create.JournalTable would use, or Create.RelaySource would later: a table,
    // index, or sequence in the journal or the snapshot schema (they share one namespace in each), a catalog row for
    // the aggregate type or the table name, or a catalogued table whose relay index would have the table's name.
    // Constant, with the names as parameters.
    private const string TakenNamesQuery =
        $"""
        SELECT 'the relation ' || namespace.nspname || '.' || relation.relname
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname IN ('{JournalSchema.Name}', '{SnapshotSchema.Name}')
          AND relation.relname IN (@table_name, @primary_key, @id_unique_key, @relay_index)
        UNION ALL
        SELECT 'the catalog row ' || catalog.aggregate_type || ' -> ' || catalog.table_name
        FROM {JournalSchema.Name}.{JournalSchema.Catalog} AS catalog
        WHERE catalog.aggregate_type = @aggregate_type OR catalog.table_name = @table_name
        UNION ALL
        SELECT 'the relay index name of the catalogued table ' || catalog.table_name
        FROM {JournalSchema.Name}.{JournalSchema.Catalog} AS catalog
        WHERE catalog.table_name || '{JournalTableName.RelayIndexSuffix}' = @table_name
        """;

    // Reads the aggregate type's catalog row, and whether its table exists, and locks the row until the migration's
    // transaction ends. Constant, with the aggregate type as a parameter.
    private const string CatalogQuery =
        $"""
        SELECT catalog.table_name,
               EXISTS (
                   SELECT 1 FROM pg_catalog.pg_tables AS journal_table
                   WHERE journal_table.schemaname = '{JournalSchema.Name}'
                     AND journal_table.tablename = catalog.table_name)
        FROM {JournalSchema.Name}.{JournalSchema.Catalog} AS catalog
        WHERE catalog.aggregate_type = @aggregate_type
        FOR UPDATE
        """;

    /// <summary>
    /// Creates the journal table of an aggregate type in the <c>journals</c> schema, in the current shape, records it
    /// in the catalog <c>journals.aggregates</c>, and creates its snapshot table in the <c>snapshots</c> schema.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The table name is derived from the aggregate type: each <c>.</c> becomes <c>_</c>, so <c>sales.order</c> gets
    /// <c>journals.sales_order</c>. It must match <c>^[a-z][a-z0-9_]*$</c>, be at most 49 bytes long, so its
    /// constraint names (<c>sales_order_pkey</c>, <c>sales_order_id_key</c>, <c>sales_order_version_check</c>) fit
    /// PostgreSQL's 63-byte limit, and not be <c>aggregates</c>, <c>position</c>, or <c>schema_version</c>.
    /// </para>
    /// <para>
    /// The table hasn't the relay's column and index, so its appends cost what they did in version 1 (see ADR 0009).
    /// To relay the aggregate type from its first event, call <c>Create.RelaySource</c> after it, in the same
    /// migration. <c>Create.JournalTable</c> grants nothing to the relay's role: call <c>Create.RelayAccess</c> again
    /// too.
    /// </para>
    /// <para>
    /// When the migration runs, it first checks that nothing in the <c>journals</c> or <c>snapshots</c> schema
    /// already takes a name it would use (the table, <c>&lt;table&gt;_pkey</c>, <c>&lt;table&gt;_id_key</c>,
    /// <c>&lt;table&gt;_relay_idx</c>, which it keeps free for <c>Create.RelaySource</c>), that the catalog has no row
    /// for the aggregate type or the table name, and that the table name isn't a catalogued table's relay index name.
    /// If something does, it throws an
    /// <see cref="InvalidOperationException"/> that names it, and the migration's transaction rolls back with nothing
    /// created. So <c>sales.order.pkey</c>, whose table would be <c>sales_order_pkey</c>, can't be created next to
    /// <c>sales.order</c>, whose primary key has that name, nor <c>sales.order.relay.idx</c>, whose table would take
    /// the name of <c>sales.order</c>'s relay index.
    /// </para>
    /// <para>
    /// With a <paramref name="role"/>, that role gets <c>SELECT</c> and <c>INSERT</c> on the table, and what it needs
    /// to use it: <c>USAGE</c> on the <c>journals</c> schema and the <c>journals.position</c> sequence, and
    /// <c>SELECT</c> on the catalog and on <c>journals.schema_version</c>, which the startup validation reads. The view
    /// is granted only if it exists; Cairn's migration that creates it grants it to the roles granted before. With
    /// none, nothing is granted.
    /// </para>
    /// <para>
    /// The snapshot table has the journal table's name, in the <c>snapshots</c> schema: <c>snapshots.sales_order</c>.
    /// With a <paramref name="role"/>, that role gets <c>SELECT</c>, <c>INSERT</c>, and <c>UPDATE</c> on it, never
    /// <c>DELETE</c>, and <c>USAGE</c> on the schema. The snapshot table is created only if the <c>snapshots</c> schema
    /// exists: Cairn's migration that creates the schema creates the snapshot table of every aggregate type in the
    /// catalog, so it creates this one if it runs later.
    /// </para>
    /// </remarks>
    /// <param name="root">The migration's <c>Create</c>.</param>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <param name="role">The role the silo runs as, or <see langword="null"/> to grant nothing.</param>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules, or <paramref name="role"/> is
    /// empty, holds a NUL, is longer than 63 bytes, or is <c>public</c>.
    /// </exception>
    public static void JournalTable(this ICreateExpressionRoot root, string aggregateType, string? role = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        var tableName = JournalTableName.FromAggregateType(aggregateType);
        var grantee = role is null ? null : QuoteRole(role);
        var context = GetContext(root);

        context.Expressions.Add(new PerformDBOperationExpression
        {
            Description = $"Check that the names of the journal table of '{aggregateType}' are free",
            Operation = (connection, transaction) =>
                EnsureNamesAreFree(connection, transaction, aggregateType, tableName),
        });
        CreateTable(root, tableName);
        root.UniqueConstraint(JournalTableName.IdUniqueKey(tableName))
            .OnTable(tableName)
            .WithSchema(JournalSchema.Name)
            .Column("id");

        // FluentMigrator has no check constraints.
        context.Expressions.Add(Sql(VersionCheck(tableName)));
        context.Expressions.Add(new InsertDataExpression
        {
            SchemaName = JournalSchema.Name,
            TableName = JournalSchema.Catalog,
            Rows =
            {
                new InsertionDataDefinition
                {
                    new(JournalSchema.AggregateTypeColumn, aggregateType),
                    new(JournalSchema.TableNameColumn, tableName),
                },
            },
        });

        // FluentMigrator has no grants.
        if (grantee is not null)
        {
            context.Expressions.Add(Sql(Grant(tableName, grantee)));
        }

        // FluentMigrator can't create a table only if its schema exists.
        context.Expressions.Add(Sql(CreateSnapshotTable(tableName, grantee)));
    }

    /// <summary>
    /// Deletes the journal table of an aggregate type, its snapshot table, and its row in the catalog. This reverses
    /// <see cref="JournalTable(ICreateExpressionRoot, string, string?)"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The table holds event data, which is deleted with it.</b> The snapshot table goes too, with its snapshots.
    /// The grants on the tables go with them; the grants on the shared schemas, sequence, and catalog stay, since other
    /// journal and snapshot tables still need them.
    /// </para>
    /// <para>
    /// When the migration runs, it first checks that the catalog has a row for <paramref name="aggregateType"/> that
    /// names the derived table, and that the table exists. If not, it throws an
    /// <see cref="InvalidOperationException"/>, and the migration's transaction rolls back with nothing deleted. So it
    /// never drops a table that isn't this aggregate type's journal table, such as another aggregate type's with the
    /// same derived name. A snapshot table that's already gone, or a <c>snapshots</c> schema that doesn't exist yet,
    /// doesn't stop it: a snapshot is a cache.
    /// </para>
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

        context.Expressions.Add(new PerformDBOperationExpression
        {
            Description = $"Check that '{aggregateType}' has the journal table {JournalSchema.Name}.{tableName}",
            Operation = (connection, transaction) =>
                EnsureJournalTable(connection, transaction, aggregateType, tableName),
        });
        context.Expressions.Add(new DeleteDataExpression
        {
            SchemaName = JournalSchema.Name,
            TableName = JournalSchema.Catalog,
            Rows =
            {
                new DeletionDataDefinition
                {
                    new(JournalSchema.AggregateTypeColumn, aggregateType),
                    new(JournalSchema.TableNameColumn, tableName),
                },
            },
        });

        // FluentMigrator can't drop a table only if it exists. A snapshot is a cache, so one that's already gone, or
        // a schema Cairn's migration hasn't created yet, doesn't stop the journal table being deleted.
        context.Expressions.Add(Sql($"DROP TABLE IF EXISTS {SnapshotSchema.Name}.\"{tableName}\";"));
        root.Table(tableName).InSchema(JournalSchema.Name);
    }

    private static IMigrationContext GetContext(object root) =>
        root is IMigrationContextAccessor accessor
            ? accessor.GetMigrationContext()
            : throw new InvalidOperationException(
                "The journal table helpers need FluentMigrator's own Create and Delete expression roots.");

    // PostgreSQL reads "public", even quoted, as PUBLIC: every role, present and future. A journal table is only
    // ever granted to the role the silo runs as.
    private static string QuoteRole(string role) =>
        string.Equals(role, "public", StringComparison.Ordinal)
            ? throw new ArgumentException(
                "The role must not be 'public', which PostgreSQL reads as PUBLIC and would grant to every role.",
                nameof(role))
            : PostgreSqlIdentifier.Quote(role, nameof(role));

    private static ExecuteSqlStatementExpression Sql(string sql) => new() { SqlStatement = sql };

    // When the shape changes, a Cairn migration changes every catalogued table, and this changes in the same pull
    // request (see docs/agents/schema-migrations.md). The constraints are named, so FluentMigrator's naming
    // conventions don't apply.
    private static void CreateTable(ICreateExpressionRoot root, string tableName)
    {
        var primaryKey = JournalTableName.PrimaryKey(tableName);
        root.Table(tableName).InSchema(JournalSchema.Name)
            .WithColumn("organization").AsString().NotNullable().PrimaryKey(primaryKey)
            .WithColumn("aggregate_id").AsString().NotNullable().PrimaryKey(primaryKey)
            .WithColumn("version").AsInt32().NotNullable().PrimaryKey(primaryKey)
            .WithColumn("position").AsInt64().NotNullable()
                .WithDefaultValue(RawSql.Insert(
                    $"nextval('{JournalSchema.Name}.{JournalSchema.PositionSequence}')"))
            .WithColumn("id").AsGuid().NotNullable()
            .WithColumn("source").AsString().NotNullable()
            .WithColumn("type").AsString().NotNullable()
            .WithColumn("datacontenttype").AsString().NotNullable()
            .WithColumn("dataschema").AsString().Nullable()
            .WithColumn("partitionkey").AsString().Nullable()
            .WithColumn("data").AsCustom("json").Nullable()
            .WithColumn("dataref").AsString().Nullable()
            .WithColumn("correlationid").AsGuid().Nullable()
            .WithColumn("causationid").AsGuid().Nullable()
            .WithColumn("traceparent").AsString().Nullable()
            .WithColumn("tracestate").AsString().Nullable()
            .WithColumn("authtype").AsString().NotNullable()
            .WithColumn("authid").AsString().NotNullable()
            .WithColumn("occurred_at").AsDateTimeOffset().NotNullable()
            .WithColumn("raised_at").AsDateTimeOffset().NotNullable()
            .WithColumn("recorded_at").AsDateTimeOffset().NotNullable()
                .WithDefault(SystemMethods.CurrentDateTimeOffset);
    }

    private static string VersionCheck(string tableName) =>
        $"""
        ALTER TABLE {JournalSchema.Name}."{tableName}"
            ADD CONSTRAINT "{JournalTableName.VersionCheck(tableName)}" CHECK (version > 0);
        """;

    private static string Grant(string tableName, string grantee) =>
        $"""
        GRANT SELECT, INSERT ON TABLE {JournalSchema.Name}."{tableName}" TO {grantee};
        GRANT USAGE ON SCHEMA {JournalSchema.Name} TO {grantee};
        GRANT USAGE ON SEQUENCE {JournalSchema.Name}.{JournalSchema.PositionSequence} TO {grantee};
        GRANT SELECT ON TABLE {JournalSchema.Name}.{JournalSchema.Catalog} TO {grantee};
        {GrantSchemaVersion(grantee)}
        """;

    // The snapshot schema comes with a later Cairn migration than the catalog, so an application's migration may run
    // before it. Then the snapshot table isn't created here; that migration creates it, and grants it to every role
    // that may insert into the journal table. The statement is the migration's, so both give the same shape. The
    // block's body is a quoted string, so every quote in it, the role's included, is doubled.
    private static string CreateSnapshotTable(string tableName, string? grantee)
    {
        var create =
            $"EXECUTE format('{SnapshotTable.CreateStatement}', '{tableName}', "
            + $"'{tableName}{JournalTableName.PrimaryKeySuffix}', "
            + $"'{tableName}{JournalTableName.VersionCheckSuffix}'); ";
        var grant = grantee is null
            ? string.Empty
            : $"GRANT {SnapshotTable.SiloPrivileges} ON TABLE {SnapshotSchema.Name}.\"{tableName}\" TO {grantee}; "
                + $"GRANT USAGE ON SCHEMA {SnapshotSchema.Name} TO {grantee}; ";
        var body = $"BEGIN IF to_regnamespace('{SnapshotSchema.Name}') IS NOT NULL THEN {create}{grant}END IF; END";
        return $"DO '{body.Replace("'", "''", StringComparison.Ordinal)}';";
    }

    // The view comes with a later Cairn migration than the catalog, so an application's migration may run before it.
    // Then the view isn't granted here; that migration grants it to every role that reads the catalog. The block's
    // body is a quoted string, so every quote in it, the role's included, is doubled.
    private static string GrantSchemaVersion(string grantee)
    {
        const string View = $"{JournalSchema.Name}.{JournalSchema.SchemaVersionView}";
        var body =
            $"BEGIN IF to_regclass('{View}') IS NOT NULL THEN GRANT SELECT ON TABLE {View} TO {grantee}; END IF; END";
        return $"DO '{body.Replace("'", "''", StringComparison.Ordinal)}';";
    }

    private static void EnsureNamesAreFree(
        IDbConnection connection,
        IDbTransaction transaction,
        string aggregateType,
        string tableName)
    {
        using var command = CreateCommand(connection, transaction, TakenNamesQuery);
        AddParameter(command, JournalSchema.AggregateTypeColumn, aggregateType);
        AddParameter(command, JournalSchema.TableNameColumn, tableName);
        AddParameter(command, "primary_key", JournalTableName.PrimaryKey(tableName));
        AddParameter(command, "id_unique_key", JournalTableName.IdUniqueKey(tableName));
        AddParameter(command, "relay_index", JournalTableName.RelayIndex(tableName));

        List<string> taken = [];
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                taken.Add(reader.GetString(0));
            }
        }

        if (taken.Count > 0)
        {
            throw new InvalidOperationException(
                $"The journal table of the aggregate type '{aggregateType}' can't be created, because a name it "
                + $"needs is already taken: {string.Join("; ", taken)}. "
                + "Nothing was created.");
        }
    }

    private static void EnsureJournalTable(
        IDbConnection connection,
        IDbTransaction transaction,
        string aggregateType,
        string tableName)
    {
        using var command = CreateCommand(connection, transaction, CatalogQuery);
        AddParameter(command, JournalSchema.AggregateTypeColumn, aggregateType);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException(
                $"The aggregate type '{aggregateType}' has no row in {JournalSchema.Name}.{JournalSchema.Catalog}, "
                + $"so {JournalSchema.Name}.{tableName} isn't its journal table. Nothing was deleted.");
        }

        var cataloguedTableName = reader.GetString(0);
        if (!string.Equals(cataloguedTableName, tableName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The aggregate type '{aggregateType}' is catalogued with the table '{cataloguedTableName}', not "
                + $"'{tableName}'. Nothing was deleted.");
        }

        if (!reader.GetBoolean(1))
        {
            throw new InvalidOperationException(
                $"The journal table {JournalSchema.Name}.{tableName} of the aggregate type '{aggregateType}' is in "
                + $"{JournalSchema.Name}.{JournalSchema.Catalog} but doesn't exist. Nothing was deleted.");
        }
    }

    private static IDbCommand CreateCommand(IDbConnection connection, IDbTransaction transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static void AddParameter(IDbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
