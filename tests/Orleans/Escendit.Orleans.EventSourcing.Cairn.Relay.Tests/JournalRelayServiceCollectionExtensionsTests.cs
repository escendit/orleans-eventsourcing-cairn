// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests how <c>AddCairnRelay</c> registers a relay: exactly one publisher and one strategy, a unique name, and
/// validated options.
/// </summary>
public class JournalRelayServiceCollectionExtensionsTests
{
    private readonly RelayLog _log = new();

    /// <summary>
    /// A relay with a publisher and a strategy is one hosted service.
    /// </summary>
    [Fact]
    public void GivenPublisherAndStrategyWhenAddingARelayThenAddsOneHostedService()
    {
        using var provider = new ServiceCollection()
            .AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log)))
            .BuildServiceProvider();

        Assert.Single(provider.GetServices<IHostedService>());
    }

    /// <summary>
    /// Two relays, such as to two brokers, run side by side, each with its own publisher and strategy.
    /// </summary>
    [Fact]
    public void GivenTwoRelaysWhenAddingThemThenEachHasItsOwnPublisherAndStrategy()
    {
        var first = new RecordingPublisher(_log);
        var second = new RecordingPublisher(_log);
        using var provider = new ServiceCollection()
            .AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => first)
                .UseStrategy(_ => new FakeRelayStrategy(_log)))
            .AddCairnRelay("orders-to-archive", relay => relay
                .WithPublisher(_ => second)
                .UseStrategy(_ => new FakeRelayStrategy(_log)))
            .BuildServiceProvider();

        Assert.Equal(2, provider.GetServices<IHostedService>().Count());
        Assert.Same(first, provider.GetRequiredKeyedService<IJournalEventPublisher>("orders-to-streams"));
        Assert.Same(second, provider.GetRequiredKeyedService<IJournalEventPublisher>("orders-to-archive"));
    }

    /// <summary>
    /// A publisher type is created from the services.
    /// </summary>
    [Fact]
    public void GivenPublisherTypeWhenAddingARelayThenCreatesItFromTheServices()
    {
        using var provider = new ServiceCollection()
            .AddSingleton(_log)
            .AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher<RecordingPublisher>()
                .UseStrategy(_ => new FakeRelayStrategy(_log)))
            .BuildServiceProvider();

        Assert.IsType<RecordingPublisher>(provider.GetRequiredKeyedService<IJournalEventPublisher>("orders-to-streams"));
    }

    /// <summary>
    /// A relay without a publisher isn't added.
    /// </summary>
    [Fact]
    public void GivenNoPublisherWhenAddingARelayThenThrows()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay.UseStrategy(_ => new FakeRelayStrategy(_log))));

        Assert.Contains("no publisher", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relay without a provider and strategy isn't added.
    /// </summary>
    [Fact]
    public void GivenNoStrategyWhenAddingARelayThenThrows()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay.WithPublisher(_ => new RecordingPublisher(_log))));

        Assert.Contains("no provider and strategy", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relay has exactly one provider and strategy.
    /// </summary>
    [Fact]
    public void GivenSecondStrategyWhenAddingARelayThenThrows()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log))));

        Assert.Contains("exactly one", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relay has exactly one publisher.
    /// </summary>
    [Fact]
    public void GivenSecondPublisherWhenAddingARelayThenThrows()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .WithPublisher(_ => new RecordingPublisher(_log))));

        Assert.Contains("exactly one", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two relays can't share a name, which keys their progress.
    /// </summary>
    [Fact]
    public void GivenTakenNameWhenAddingARelayThenThrows()
    {
        var services = new ServiceCollection().AddCairnRelay("orders-to-streams", relay => relay
            .WithPublisher(_ => new RecordingPublisher(_log))
            .UseStrategy(_ => new FakeRelayStrategy(_log)));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log))));

        Assert.Contains("'orders-to-streams'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relay needs a name.
    /// </summary>
    /// <param name="name">The name.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenEmptyNameWhenAddingARelayThenThrows(string name)
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() => services.AddCairnRelay(name, relay => relay
            .WithPublisher(_ => new RecordingPublisher(_log))
            .UseStrategy(_ => new FakeRelayStrategy(_log))));
    }

    /// <summary>
    /// The relay's options are its own, by name, and <c>RequireOrdering</c> sets the ordering it requires.
    /// </summary>
    [Fact]
    public void GivenConfiguredRelayWhenReadingItsOptionsThenTheyAreItsOwn()
    {
        using var provider = new ServiceCollection()
            .AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log))
                .RequireOrdering(RelayOrdering.CommitOrder)
                .Configure(options => options.ClaimInterval = TimeSpan.FromSeconds(3)))
            .AddCairnRelay("orders-to-archive", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log)))
            .BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<JournalRelayOptions>>();

        Assert.Equal(RelayOrdering.CommitOrder, options.Get("orders-to-streams").RequiredOrdering);
        Assert.Equal(TimeSpan.FromSeconds(3), options.Get("orders-to-streams").ClaimInterval);
        Assert.Null(options.Get("orders-to-archive").RequiredOrdering);
        Assert.Equal(TimeSpan.FromSeconds(10), options.Get("orders-to-archive").ClaimInterval);
    }

    /// <summary>
    /// A relay with invalid options doesn't start: creating its hosted service fails naming the option.
    /// </summary>
    [Fact]
    public void GivenInvalidOptionsWhenCreatingTheRelayThenFailsNamingThem()
    {
        using var provider = new ServiceCollection()
            .AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log))
                .Configure(options => options.ClaimInterval = TimeSpan.Zero))
            .BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetServices<IHostedService>().ToList());

        Assert.Contains(nameof(JournalRelayOptions.ClaimInterval), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each relay registers a health check of its own, <c>cairn-relay:&lt;name&gt;</c>, with the startup and readiness
    /// tags (ADR 0008).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTwoRelaysWhenAddingThemThenEachHasAHealthCheckOfItsOwn()
    {
        await using var provider = new ServiceCollection()
            .AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log)))
            .AddCairnRelay("orders-to-archive", relay => relay
                .WithPublisher(_ => new RecordingPublisher(_log))
                .UseStrategy(_ => new FakeRelayStrategy(_log)))
            .BuildServiceProvider();

        var registrations = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        Assert.Equal(
            ["cairn-relay:orders-to-archive", "cairn-relay:orders-to-streams"],
            registrations.Select(registration => registration.Name).Order(StringComparer.Ordinal));
        Assert.All(registrations, registration => Assert.Equal(["ready", "startup"], registration.Tags.Order(StringComparer.Ordinal)));

        // Before the relay has started, its checks haven't run.
        var check = registrations.Single(registration => registration.Name == "cairn-relay:orders-to-streams").Factory(provider);
        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }
}
