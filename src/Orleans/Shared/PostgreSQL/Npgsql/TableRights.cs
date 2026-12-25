// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

using Npgsql;

/// <summary>
/// What the current role may do with one table: whether it exists, the rights the startup checks look at, and whether
/// the role owns it. The journal's validator and the relay's read them the same way.
/// </summary>
/// <param name="Exists">Whether the table exists.</param>
/// <param name="Select">Whether the role has <c>SELECT</c> on it.</param>
/// <param name="Insert">Whether the role has <c>INSERT</c> on it.</param>
/// <param name="Update">Whether the role has <c>UPDATE</c> on it.</param>
/// <param name="Delete">Whether the role has <c>DELETE</c> on it.</param>
/// <param name="Truncate">Whether the role has <c>TRUNCATE</c> on it.</param>
/// <param name="Owns">Whether the role owns it, or is a member of its owner.</param>
internal readonly record struct TableRights(
    bool Exists,
    bool Select,
    bool Insert,
    bool Update,
    bool Delete,
    bool Truncate,
    bool Owns)
{
    /// <summary>
    /// Reads the rights on tables of one schema: <c>$1</c> the table names, <c>$2</c> the schema. One row per table,
    /// in order; a table that doesn't exist has every right false.
    /// </summary>
    /// <remarks>
    /// The tables are looked up in <c>pg_class</c> by name, not with <c>to_regclass</c>, which fails for a role without
    /// <c>USAGE</c> on the schema; the validators' column probes report that. The role owns a table when it's a member
    /// of the owner at all: without inheriting its rights, it can still <c>SET ROLE</c> to it.
    /// </remarks>
    public const string Query =
        """
        SELECT relation.oid IS NOT NULL,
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
               (SELECT namespace.oid FROM pg_catalog.pg_namespace AS namespace WHERE namespace.nspname = $2)
        ORDER BY expected.ordinal
        """;

    /// <summary>
    /// Reads the current role's rights on tables of one schema.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="schema">The schema of the tables.</param>
    /// <param name="tableNames">The tables' names.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rights on each table, in the order of <paramref name="tableNames"/>.</returns>
    public static async Task<List<TableRights>> ReadAsync(
        NpgsqlConnection connection,
        string schema,
        string[] tableNames,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(Query, connection);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = tableNames });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = schema });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<TableRights> rights = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            rights.Add(new TableRights(
                Exists: reader.GetBoolean(0),
                Select: reader.GetBoolean(1),
                Insert: reader.GetBoolean(2),
                Update: reader.GetBoolean(3),
                Delete: reader.GetBoolean(4),
                Truncate: reader.GetBoolean(5),
                Owns: reader.GetBoolean(6)));
        }

        return rights;
    }
}
