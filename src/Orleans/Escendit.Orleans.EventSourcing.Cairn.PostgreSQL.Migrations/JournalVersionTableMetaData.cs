// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;

using FluentMigrator.Runner.VersionTableInfo;
using Microsoft.Extensions.Options;

/// <summary>
/// Describes Cairn's own version table, so Cairn's migration history is kept apart from the application's.
/// </summary>
/// <param name="options">The options that name the table.</param>
internal sealed class JournalVersionTableMetaData(IOptions<JournalMigrationOptions> options) : IVersionTableMetaData
{
    /// <summary>
    /// The suffix of the unique index on the version column, appended to the table name.
    /// </summary>
    public const string UniqueIndexSuffix = "_version_key";

    private readonly JournalMigrationOptions _options = options.Value;

    /// <inheritdoc />
    /// <remarks>
    /// The schema isn't Cairn's: FluentMigrator neither creates nor drops it, so Cairn's first migration can create
    /// the <c>journals</c> schema itself.
    /// </remarks>
    public bool OwnsSchema => false;

    /// <inheritdoc />
    public string SchemaName => _options.VersionTableSchemaName;

    /// <inheritdoc />
    public string TableName => _options.VersionTableName;

    /// <inheritdoc />
    public string ColumnName => "version";

    /// <inheritdoc />
    public string DescriptionColumnName => "description";

    /// <inheritdoc />
    /// <remarks>
    /// Derived from the table name: an index name is unique within its schema, so FluentMigrator's default,
    /// <c>UC_Version</c>, would clash with an application's version table in the same schema.
    /// </remarks>
    public string UniqueIndexName => _options.VersionTableName + UniqueIndexSuffix;

    /// <inheritdoc />
    public string AppliedOnColumnName => "applied_on";

    /// <inheritdoc />
    public bool CreateWithPrimaryKey => false;
}
