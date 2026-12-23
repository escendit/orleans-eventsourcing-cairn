// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Diagnostics;

using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Xunit;

/// <summary>
/// Tests that the published telemetry names are the names the journal's spans and metrics use.
/// </summary>
public class CairnTelemetryTests
{
    /// <summary>
    /// The spans come from the source named <see cref="CairnTelemetry.ActivitySourceName"/>.
    /// </summary>
    [Fact]
    public void GivenTheSourceNameWhenComparingThenTheSpansSourceHasIt()
    {
        Assert.Equal("Escendit.Orleans.EventSourcing.Cairn", CairnTelemetry.ActivitySourceName);
        Assert.Equal(CairnTelemetry.ActivitySourceName, JournalTelemetry.Source.Name);
    }

    /// <summary>
    /// The metrics come from the meter named <see cref="CairnTelemetry.MeterName"/>.
    /// </summary>
    [Fact]
    public void GivenTheMeterNameWhenAnOperationIsMeasuredThenItsMeterHasIt()
    {
        using var capture = new TelemetryCapture();

        capture.Telemetry.CompleteRead(capture.Telemetry.StartRead("sales.order", JournalReadReason.Activation), 0, fromSnapshot: false);

        Assert.Equal("Escendit.Orleans.EventSourcing.Cairn", CairnTelemetry.MeterName);
        Assert.NotEmpty(capture.Measurements);
        Assert.All(capture.Measurements, measurement => Assert.Equal(CairnTelemetry.MeterName, measurement.Meter));
    }
}
