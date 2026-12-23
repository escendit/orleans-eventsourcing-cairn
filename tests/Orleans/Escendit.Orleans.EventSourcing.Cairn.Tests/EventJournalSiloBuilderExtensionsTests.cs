// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests what <c>AddEventJournal</c> registers on a silo.
/// </summary>
public class EventJournalSiloBuilderExtensionsTests
{
    /// <summary>
    /// The options are configured as given.
    /// </summary>
    [Fact]
    public void GivenOptionsWhenAddingThenTheyAreConfigured()
    {
        using var provider = Build(silo => silo.AddEventJournal(options =>
        {
            options.Source = "/sales/order-service";
            options.MaxExecuteAttempts = 5;
        }));

        var options = provider.GetRequiredService<IOptions<EventJournalOptions>>().Value;

        Assert.Equal(("/sales/order-service", 5), (options.Source, options.MaxExecuteAttempts));
    }

    /// <summary>
    /// Invalid options fail when they're read, and the silo validates them when it starts.
    /// </summary>
    [Fact]
    public void GivenInvalidOptionsWhenReadingThenThrows()
    {
        using var provider = Build(silo => silo.AddEventJournal(_ => { }));

        var exception = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<EventJournalOptions>>().Value);

        Assert.Contains(nameof(EventJournalOptions.Source), exception.Message, StringComparison.Ordinal);
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());
    }

    /// <summary>
    /// Without a clock or an id generator of the application's own, the system clock and UUIDv7 ids are registered.
    /// </summary>
    [Fact]
    public void GivenNoClockOrIdGeneratorWhenAddingThenRegistersTheDefaults()
    {
        using var provider = Build(silo => silo.AddEventJournal(options => options.Source = "/sales"));

        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.IsType<UuidV7JournalEventIdGenerator>(provider.GetRequiredService<IJournalEventIdGenerator>());
    }

    /// <summary>
    /// A clock or an id generator the application registered is kept.
    /// </summary>
    [Fact]
    public void GivenAClockAndAnIdGeneratorWhenAddingThenKeepsThem()
    {
        var clock = new FixedTimeProvider(DateTimeOffset.UnixEpoch);
        var ids = new SequentialJournalEventIdGenerator();

        using var provider = Build(silo =>
        {
            silo.Services.AddSingleton<TimeProvider>(clock).AddSingleton<IJournalEventIdGenerator>(ids);
            silo.AddEventJournal(options => options.Source = "/sales");
        });

        Assert.Same(clock, provider.GetRequiredService<TimeProvider>());
        Assert.Same(ids, provider.GetRequiredService<IJournalEventIdGenerator>());
    }

    /// <summary>
    /// Adding the journal twice registers the validator once.
    /// </summary>
    [Fact]
    public void GivenTwoCallsWhenAddingThenTheValidatorIsRegisteredOnce()
    {
        using var provider = Build(silo => silo
            .AddEventJournal(options => options.Source = "/sales")
            .AddEventJournal(options => options.MaxExecuteAttempts = 2));

        Assert.Single(provider.GetServices<IValidateOptions<EventJournalOptions>>());
        Assert.Equal(2, provider.GetRequiredService<IOptions<EventJournalOptions>>().Value.MaxExecuteAttempts);
    }

    /// <summary>
    /// The journal's telemetry is registered once, however often the journal is added, with its meter from the
    /// silo's meter factory.
    /// </summary>
    [Fact]
    public void GivenTwoCallsWhenAddingThenTheTelemetryIsRegisteredOnceOnTheSilosMeterFactory()
    {
        var silo = new ServiceSiloBuilder();
        silo.AddEventJournal(options => options.Source = "/sales").AddEventJournal(_ => { });
        using var provider = silo.Services.BuildServiceProvider();
        using var capture = new TelemetryCapture(provider.GetRequiredService<IMeterFactory>());

        var telemetry = provider.GetRequiredService<JournalTelemetry>();
        telemetry.CompleteRead(telemetry.StartRead("sales.order", JournalReadReason.Activation), 0, fromSnapshot: false);

        Assert.Single(silo.Services, service => service.ServiceType == typeof(JournalTelemetry));
        Assert.Same(telemetry, provider.GetRequiredService<JournalTelemetry>());
        Assert.Single(capture.Of("cairn.journal.read.events"));
    }

    /// <summary>
    /// The arguments are required.
    /// </summary>
    [Fact]
    public void GivenNullArgumentsWhenAddingThenThrows()
    {
        Assert.Throws<ArgumentNullException>(() => EventJournalSiloBuilderExtensions.AddEventJournal(null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new ServiceSiloBuilder().AddEventJournal(null!));
    }

    private static ServiceProvider Build(Action<ServiceSiloBuilder> configure)
    {
        var silo = new ServiceSiloBuilder();
        configure(silo);
        return silo.Services.BuildServiceProvider();
    }
}
