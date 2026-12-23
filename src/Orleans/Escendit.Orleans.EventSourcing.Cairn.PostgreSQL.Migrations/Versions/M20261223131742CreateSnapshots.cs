// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using System.Data;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// Creates the <c>snapshots</c> schema, and a snapshot table for every aggregate type already in the catalog, with the
/// same name as its journal table, granted to every role that may append to that journal table (see ADR 0004).
/// </summary>
/// <remarks>
/// Never edit it once merged; a change is a new migration. It fails if a <c>snapshots</c> schema already exists, so it
/// never shares one with tables Cairn doesn't own. <c>Create.JournalTable</c> creates the snapshot tables of aggregate
/// types added after it.
/// </remarks>
[Migration(20261223131742, "Create the snapshot schema and a snapshot table for every aggregate type")]
internal sealed class M20261223131742CreateSnapshots : Migration
{
    private const string Catalog = $"{JournalSchema.Name}.{JournalSchema.Catalog}";

    // Creates the snapshot table of every catalogued aggregate type, and grants it to every role that may insert into
    // its journal table: the silo's roles, which Create.JournalTable granted before this migration. PUBLIC (grantee 0)
    // and the owner are left out. The lock keeps an application from adding a table to the catalog meanwhile.
    private const string CreateSnapshotTables =
        $"""
        DO $$
        DECLARE snapshot_table text;
        DECLARE writer text;
        BEGIN
            LOCK TABLE {Catalog} IN SHARE ROW EXCLUSIVE MODE;
            FOR snapshot_table IN SELECT table_name FROM {Catalog} ORDER BY table_name LOOP
                EXECUTE format(
                    '{SnapshotTable.CreateStatement}',
                    snapshot_table,
                    snapshot_table || '{JournalTableName.PrimaryKeySuffix}',
                    snapshot_table || '{JournalTableName.VersionCheckSuffix}');
                FOR writer IN
                    SELECT DISTINCT role.rolname
                    FROM pg_catalog.pg_class AS journal_table
                    CROSS JOIN LATERAL aclexplode(journal_table.relacl) AS privilege
                    JOIN pg_catalog.pg_roles AS role ON role.oid = privilege.grantee
                    WHERE journal_table.oid = to_regclass(format('{JournalSchema.Name}.%I', snapshot_table))
                      AND privilege.privilege_type = 'INSERT'
                      AND privilege.grantee <> journal_table.relowner
                    ORDER BY role.rolname
                LOOP
                    EXECUTE format(
                        'GRANT {SnapshotTable.SiloPrivileges} ON TABLE {SnapshotSchema.Name}.%I TO %I',
                        snapshot_table,
                        writer);
                    EXECUTE format('GRANT USAGE ON SCHEMA {SnapshotSchema.Name} TO %I', writer);
                END LOOP;
            END LOOP;
        END
        $$;
        """;

    // Drops the snapshot table of every catalogued aggregate type. IF EXISTS: a snapshot is a cache, so a table that's
    // already gone doesn't stop the rollback. Anything else left in the schema does, when it's dropped.
    private const string DropSnapshotTables =
        $"""
        DO $$
        DECLARE snapshot_table text;
        BEGIN
            LOCK TABLE {Catalog} IN SHARE ROW EXCLUSIVE MODE;
            FOR snapshot_table IN SELECT table_name FROM {Catalog} ORDER BY table_name LOOP
                EXECUTE format('DROP TABLE IF EXISTS {SnapshotSchema.Name}.%I', snapshot_table);
            END LOOP;
        END
        $$;
        """;

    private const string SchemaQuery =
        $"SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = '{SnapshotSchema.Name}'";

    /// <inheritdoc />
    public override void Up()
    {
        Execute.WithConnection(EnsureSchemaIsFree);
        Create.Schema(SnapshotSchema.Name);
        Execute.Sql(CreateSnapshotTables);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Drops every snapshot table with its snapshots. They're a cache of state, so nothing is lost but replays: each
    /// stream is read from its first event again. The schema is dropped without <c>CASCADE</c>, so the rollback fails
    /// if anything Cairn didn't create is left in it.
    /// </remarks>
    public override void Down()
    {
        Execute.Sql(DropSnapshotTables);
        Delete.Schema(SnapshotSchema.Name);
    }

    private static void EnsureSchemaIsFree(IDbConnection connection, IDbTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SchemaQuery;
        if (command.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException(
                $"The schema {SnapshotSchema.Name} already exists. Cairn creates it for its snapshot tables, and "
                + "doesn't share it with tables it doesn't own: rename or drop it, and run the migration again. "
                + "Nothing was created.");
        }
    }
}
