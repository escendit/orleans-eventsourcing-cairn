// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Xunit;
using RelayAll = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAll.M20261221130100GrantRelayAccess;

/// <summary>
/// Tests the transaction horizon's startup checks of the tables it reads, their columns, the checkpoints, and the
/// relay role's rights (ADR 0007), each against a journal changed by its owner the way an operator might get it wrong.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class TransactionHorizonValidatorTests(PostgreSqlContainerFixture postgres)
{
    private const string Relay = "orders-to-streams";

    /// <summary>
    /// A journal table the relay's role can't read, such as one created after <c>Create.RelayAccess</c> ran, is an
    /// error that names its aggregate type, and says to run <c>Create.RelayAccess</c> again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTableNotGrantedWhenValidatingThenFindsAnErrorToRunRelayAccessAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_select", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"REVOKE SELECT ON TABLE journals.sales_invoice FROM {RelayAll.Role}",
            cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Equal("sales.invoice", finding.AggregateType);
        Assert.Contains("SELECT", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Create.RelayAccess", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A catalogued aggregate type whose journal table is gone is an error that names it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMissingTableWhenValidatingThenFindsAnErrorNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_table", cancellationToken);
        await journal.Database.ScalarAsync<object>("DROP TABLE journals.sales_invoice", cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Equal("sales.invoice", finding.AggregateType);
        Assert.Contains("journals.sales_invoice", finding.Message, StringComparison.Ordinal);
        Assert.Contains("doesn't exist", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A journal table without a column the relay reads, other than the relay's own, is an error that names the
    /// column.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMissingColumnWhenValidatingThenFindsAnErrorNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_column", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            "ALTER TABLE journals.sales_order DROP COLUMN tracestate",
            cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Equal("sales.order", finding.AggregateType);
        Assert.Contains("tracestate", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// When the relay reads every aggregate type, a journal table without the relay's column isn't one of them, so
    /// it isn't checked.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTableWithoutTheRelayColumnWhenValidatingEveryTypeThenFindsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_not_opted_in", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            "ALTER TABLE journals.sales_order DROP COLUMN transaction_id",
            cancellationToken);

        Assert.Empty(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));
    }

    /// <summary>
    /// A listed aggregate type whose journal table hasn't the relay's column is an error that names the helper that
    /// adds it, and nothing else is reported for the table.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenListedTypeWithoutTheRelayColumnWhenValidatingThenFindsAnErrorNamingCreateRelaySource()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_listed_not_opted_in", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            "ALTER TABLE journals.sales_order DROP COLUMN transaction_id",
            cancellationToken);
        var strategy = journal.CreateStrategy(Relay, options => options.AggregateTypes = ["sales.invoice", "sales.order"]);

        var finding = Assert.Single(await strategy.ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Equal("sales.order", finding.AggregateType);
        Assert.Contains("Create.RelaySource(\"sales.order\")", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Without <c>USAGE</c> on the <c>relays</c> schema, the relay can't keep its checkpoints: an error for the whole
    /// journal.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoUsageOnRelaysSchemaWhenValidatingThenFindsAnError()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_usage", cancellationToken);
        await journal.Database.ScalarAsync<object>($"REVOKE USAGE ON SCHEMA relays FROM {RelayAll.Role}", cancellationToken);

        var findings = await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken);

        var finding = Assert.Single(findings, finding => finding.Message.Contains("USAGE", StringComparison.Ordinal));
        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("relays", finding.Message, StringComparison.Ordinal);
        Assert.All(findings, finding => Assert.Equal(RelayFindingSeverity.Error, finding.Severity));
    }

    /// <summary>
    /// Without <c>USAGE</c> on the <c>journals</c> schema, the relay can't read the journal: an error for the whole
    /// journal that names the schema and the right, not a symptom of it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoUsageOnJournalsSchemaWhenValidatingThenFindsAnErrorNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_journals_usage", cancellationToken);
        await journal.Database.ScalarAsync<object>($"REVOKE USAGE ON SCHEMA journals FROM {RelayAll.Role}", cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("USAGE", finding.Message, StringComparison.Ordinal);
        Assert.Contains("schema journals", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Without <c>SELECT</c> on the catalog, the relay can't list the aggregate types: an error naming the catalog.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoSelectOnCatalogWhenValidatingThenFindsAnErrorNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_catalog", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"REVOKE SELECT ON TABLE journals.aggregates FROM {RelayAll.Role}",
            cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("SELECT", finding.Message, StringComparison.Ordinal);
        Assert.Contains("journals.aggregates", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Without <c>relays.checkpoints</c>, the relay has nowhere to keep its progress: an error naming the table.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMissingCheckpointsWhenValidatingThenFindsAnErrorNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_checkpoints", cancellationToken);
        await journal.Database.ScalarAsync<object>("DROP TABLE relays.checkpoints", cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("relays.checkpoints", finding.Message, StringComparison.Ordinal);
        Assert.Contains("doesn't exist", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Without <c>UPDATE</c> on <c>relays.checkpoints</c>, the relay couldn't move a checkpoint: an error naming the
    /// right and the table.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoUpdateOnCheckpointsWhenValidatingThenFindsAnErrorNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_update", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"REVOKE UPDATE ON TABLE relays.checkpoints FROM {RelayAll.Role}",
            cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("UPDATE", finding.Message, StringComparison.Ordinal);
        Assert.Contains("relays.checkpoints", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A missing relay index only makes the relay slower: a warning that names the aggregate type and the index.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMissingIndexWhenValidatingThenFindsAWarningNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_no_index", cancellationToken);
        await journal.Database.ScalarAsync<object>("DROP INDEX journals.sales_order_relay_idx", cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Warning, finding.Severity);
        Assert.Equal("sales.order", finding.AggregateType);
        Assert.Contains("sales_order_relay_idx", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Create.RelaySource(\"sales.order\")", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An index that a concurrent build left invalid is a warning too, which says so.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenInvalidIndexWhenValidatingThenFindsAWarningSayingSo()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_invalid_index", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            "UPDATE pg_catalog.pg_index SET indisvalid = false WHERE indexrelid = 'journals.sales_order_relay_idx'::regclass",
            cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Warning, finding.Severity);
        Assert.Equal("sales.order", finding.AggregateType);
        Assert.Contains("invalid", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>INSERT</c> on a journal table is more than the relay needs: reported as the privilege check says.
    /// </summary>
    /// <param name="check">The privilege check.</param>
    /// <param name="expected">The severity of the finding, or <see langword="null"/> for none.</param>
    /// <param name="database">The test's database name.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(RelayPrivilegeCheck.Off, null, "relay_validator_excess_off")]
    [InlineData(RelayPrivilegeCheck.Warn, RelayFindingSeverity.Warning, "relay_validator_excess_warn")]
    [InlineData(RelayPrivilegeCheck.Fail, RelayFindingSeverity.Error, "relay_validator_excess_fail")]
    public async Task GivenInsertOnJournalTableWhenValidatingThenReportsItAsThePrivilegeCheckSays(
        RelayPrivilegeCheck check,
        RelayFindingSeverity? expected,
        string database)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, database, cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"GRANT INSERT ON TABLE journals.sales_order TO {RelayAll.Role}",
            cancellationToken);

        var findings = await journal.CreateStrategy(Relay, options => options.PrivilegeCheck = check)
            .ValidateAsync(Relay, cancellationToken);

        if (expected is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal(expected, finding.Severity);
            Assert.Equal("sales.order", finding.AggregateType);
            Assert.Contains("INSERT", finding.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// <c>DELETE</c> on the checkpoints is more than the relay needs: a warning by default.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenDeleteOnCheckpointsWhenValidatingThenFindsAWarning()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_excess_checkpoints", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"GRANT DELETE ON TABLE relays.checkpoints TO {RelayAll.Role}",
            cancellationToken);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Warning, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("DELETE", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A superuser can change and delete every event: reported once, for the whole journal, and its rights on each
    /// table aren't.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSuperuserWhenValidatingThenFindsOneWarningForTheJournal()
    {
        const string Role = "journal_relay_superuser";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_superuser", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"""
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = '{Role}') THEN
                    CREATE ROLE {Role} NOLOGIN SUPERUSER;
                END IF;
            END $$
            """,
            cancellationToken);
        await using var dataSource = RelayJournal.CreateRoleDataSource(journal.Database, Role);

        var finding = Assert.Single(await journal.CreateStrategy(Relay, dataSource, configure: null)
            .ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Warning, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("superuser", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relay whose role was granted only some aggregate types, and that lists only them, finds nothing: the
    /// tables it doesn't read aren't checked.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUngrantedTableNotListedWhenValidatingThenFindsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_validator_unlisted", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"REVOKE SELECT ON TABLE journals.sales_invoice FROM {RelayAll.Role}",
            cancellationToken);

        var findings = await journal.CreateStrategy(Relay, options => options.AggregateTypes = ["sales.order"])
            .ValidateAsync(Relay, cancellationToken);

        Assert.Empty(findings);
    }
}
