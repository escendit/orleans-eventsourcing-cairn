// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Strategies;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using Xunit;

/// <summary>
/// Tests what a batch says about the events after it (ADR 0010).
/// </summary>
public class RelayBatchTests
{
    /// <summary>
    /// A strategy that doesn't say more follows a batch claims nothing: the batch reaches the end of what it read.
    /// </summary>
    [Fact]
    public void GivenBatchWithoutHasMoreWhenReadingItThenNoMoreFollows()
    {
        var batch = new RelayBatch([TestEvents.Create(1)], new NumberedPosition(1));

        Assert.False(batch.HasMore);
    }
}
