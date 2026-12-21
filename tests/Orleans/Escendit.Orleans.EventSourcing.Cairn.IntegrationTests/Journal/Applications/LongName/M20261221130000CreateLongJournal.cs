// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.LongName;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of an aggregate type at the 49-byte limit, so its longest
/// constraint name is exactly 63 bytes.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000CreateLongJournal : Migration
{
    /// <summary>
    /// The aggregate type: <c>sales.</c> and 43 <c>o</c>s, which gives a 49-byte table name.
    /// </summary>
    public static readonly string AggregateType = "sales." + new string('o', 43);

    /// <inheritdoc />
    public override void Up() => Create.JournalTable(AggregateType);

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable(AggregateType);
}
