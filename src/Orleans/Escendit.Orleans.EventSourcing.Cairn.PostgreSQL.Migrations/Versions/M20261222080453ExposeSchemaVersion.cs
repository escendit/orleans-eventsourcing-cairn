// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using FluentMigrator;
using Microsoft.Extensions.Options;

/// <summary>
/// Creates the view <c>journals.schema_version</c>, which reports Cairn's schema version, the highest version in
/// Cairn's own version table, so the silo's role can check it at startup without a right on the version table.
/// </summary>
/// <remarks>
/// Never edit it once merged; a change is a new migration. The view reads the version table live, so later Cairn
/// migrations raise the version it reports without changing it. The view runs with its owner's rights, the role that
/// runs the migrations.
/// </remarks>
/// <param name="options">The options that name Cairn's version table.</param>
[Migration(20261222080453, "Expose Cairn's schema version to the roles granted a journal table")]
internal sealed class M20261222080453ExposeSchemaVersion(IOptions<JournalMigrationOptions> options) : Migration
{
    private const string View = $"{JournalSchema.Name}.{JournalSchema.SchemaVersionView}";

    // Grants the view to every role that may read the catalog: the roles of journal tables created before this
    // migration, which Create.JournalTable granted the shared objects but not the view. PUBLIC (grantee 0) and the
    // owner are left out.
    private const string GrantToCatalogReaders =
        $"""
        DO $$
        DECLARE reader text;
        BEGIN
            FOR reader IN
                SELECT DISTINCT role.rolname
                FROM pg_catalog.pg_class AS catalog
                CROSS JOIN LATERAL aclexplode(catalog.relacl) AS privilege
                JOIN pg_catalog.pg_roles AS role ON role.oid = privilege.grantee
                WHERE catalog.oid = '{JournalSchema.Name}.{JournalSchema.Catalog}'::regclass
                  AND privilege.privilege_type = 'SELECT'
                  AND privilege.grantee <> catalog.relowner
                ORDER BY role.rolname
            LOOP
                EXECUTE format('GRANT SELECT ON TABLE {View} TO %I', reader);
            END LOOP;
        END
        $$;
        """;

    private readonly JournalMigrationOptions _options = options.Value;

    /// <inheritdoc />
    public override void Up()
    {
        // The names are validated by JournalMigrationOptionsValidator as simple identifiers, and quoted.
        var versionTable =
            $"{PostgreSqlIdentifier.Quote(_options.VersionTableSchemaName, nameof(options))}."
            + PostgreSqlIdentifier.Quote(_options.VersionTableName, nameof(options));
        Execute.Sql($"CREATE VIEW {View} AS SELECT max(version) AS version FROM {versionTable};");
        Execute.Sql(GrantToCatalogReaders);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Drops the view, and its grants with it. A silo that needs this version then reports the schema as too old.
    /// </remarks>
    public override void Down() => Execute.Sql($"DROP VIEW {View};");
}
