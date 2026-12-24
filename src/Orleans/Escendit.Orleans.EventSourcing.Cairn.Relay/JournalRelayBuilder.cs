// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Configures one relay in <see cref="JournalRelayServiceCollectionExtensions.AddCairnRelay"/>: its publisher, its
/// provider and strategy, and its options. A relay has exactly one publisher and one strategy.
/// </summary>
public sealed class JournalRelayBuilder
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JournalRelayBuilder"/> class.
    /// </summary>
    /// <param name="name">The relay's name.</param>
    /// <param name="services">The services the relay is added to.</param>
    internal JournalRelayBuilder(string name, IServiceCollection services)
    {
        Name = name;
        Services = services;
    }

    /// <summary>
    /// Gets the relay's name, which keys its publisher, its strategy, its options, and its progress.
    /// </summary>
    /// <value>The name, such as <c>orders-to-streams</c>.</value>
    public string Name { get; }

    /// <summary>
    /// Gets the services the relay is added to.
    /// </summary>
    /// <value>The services.</value>
    public IServiceCollection Services { get; }

    /// <summary>
    /// Gets a value indicating whether the relay has a publisher.
    /// </summary>
    /// <value><see langword="true"/> once a publisher is set.</value>
    internal bool HasPublisher { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the relay has a provider and strategy.
    /// </summary>
    /// <value><see langword="true"/> once a strategy is set.</value>
    internal bool HasStrategy { get; private set; }

    /// <summary>
    /// Publishes the relay's events with a publisher created from the services, such as
    /// <see cref="Streams.OrleansStreamJournalEventPublisher"/>.
    /// </summary>
    /// <typeparam name="TPublisher">The publisher.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The relay has a publisher already.</exception>
    public JournalRelayBuilder WithPublisher<TPublisher>()
        where TPublisher : class, IJournalEventPublisher =>
        WithPublisher(services => ActivatorUtilities.CreateInstance<TPublisher>(services));

    /// <summary>
    /// Publishes the relay's events with the publisher a factory creates.
    /// </summary>
    /// <param name="factory">Creates the publisher, once, from the services.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The relay has a publisher already.</exception>
    public JournalRelayBuilder WithPublisher(Func<IServiceProvider, IJournalEventPublisher> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (HasPublisher)
        {
            throw new InvalidOperationException($"The relay '{Name}' has a publisher already: a relay has exactly one.");
        }

        Services.AddKeyedSingleton(Name, (services, _) => factory(services));
        HasPublisher = true;
        return this;
    }

    /// <summary>
    /// Reads the journal with the strategy a factory creates. A provider package calls it from its own registration
    /// method, such as <c>UsePostgreSql(...)</c>.
    /// </summary>
    /// <param name="factory">Creates the strategy, once, from the services.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The relay has a provider and strategy already.</exception>
    public JournalRelayBuilder UseStrategy(Func<IServiceProvider, IJournalRelayStrategy> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (HasStrategy)
        {
            throw new InvalidOperationException(
                $"The relay '{Name}' has a provider and strategy already: a relay has exactly one of each.");
        }

        Services.AddKeyedSingleton(Name, (services, _) => factory(services));
        HasStrategy = true;
        return this;
    }

    /// <summary>
    /// Stops the relay when it starts if its strategy guarantees less than an ordering, such as
    /// <see cref="RelayOrdering.CommitOrder"/> for consumers that join across aggregate types.
    /// </summary>
    /// <param name="ordering">The weakest ordering the relay accepts.</param>
    /// <returns>The same builder, for chaining.</returns>
    public JournalRelayBuilder RequireOrdering(RelayOrdering ordering) =>
        Configure(options => options.RequiredOrdering = ordering);

    /// <summary>
    /// Configures the relay's options.
    /// </summary>
    /// <param name="configure">Configures the options.</param>
    /// <returns>The same builder, for chaining.</returns>
    public JournalRelayBuilder Configure(Action<JournalRelayOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        Services.Configure(Name, configure);
        return this;
    }
}
