// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;
using FluentMigrator.Runner.Initialization;
using Xunit;

/// <summary>
/// Tests which runner options Cairn's runner accepts: one of Cairn's migrations must run outside a transaction, so
/// the runner can't hold one transaction for the whole session.
/// </summary>
public class JournalRunnerOptionsValidatorTests
{
    /// <summary>
    /// FluentMigrator's default, one transaction per migration, is accepted.
    /// </summary>
    [Fact]
    public void GivenDefaultRunnerOptionsWhenValidatingThenSucceeds()
    {
        var result = new JournalRunnerOptionsValidator().Validate(name: null, new RunnerOptions());

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>
    /// One transaction for the whole session is rejected, with a message that names the option and says why.
    /// </summary>
    [Fact]
    public void GivenTransactionPerSessionWhenValidatingThenFailsNamingIt()
    {
        var options = new RunnerOptions { TransactionPerSession = true };

        var result = new JournalRunnerOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(RunnerOptions.TransactionPerSession), result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("outside a transaction", result.FailureMessage, StringComparison.Ordinal);
    }
}
