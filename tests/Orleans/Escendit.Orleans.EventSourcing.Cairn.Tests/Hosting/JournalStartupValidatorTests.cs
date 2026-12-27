// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using global::Orleans;
using global::Orleans.Hosting;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

/// <summary>
/// Tests <see cref="JournalStartupValidator"/>: when the silo starts, it runs the aggregate checks, then, for the
/// aggregates under <c>CustomStorage</c>, the journal store's checks, retrying while the journal is unavailable. It
/// fails the start on a problem, logs a warning, and records the outcome. The store's checks are a fake, and the
/// clock is manual.
/// </summary>
public sealed class JournalStartupValidatorTests : IDisposable
{
    private const string Order = SalesOrderRegistration.AggregateType;

    private static readonly DateTimeOffset Start = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

    private static readonly JournalValidationFinding MissingTable =
        new(Order, JournalFindingKind.Missing, "The journal table journals.sales_order doesn't exist.");

    private static readonly JournalValidationFinding ExcessUpdate =
        new(Order, JournalFindingKind.ExcessPrivilege, "The role 'journal_writer' has UPDATE on journals.sales_order.");

    private static readonly JournalValidationFinding MissingSnapshotTable =
        new(Order, JournalFindingKind.Missing, "The snapshot table snapshots.sales_order doesn't exist.");

    private static readonly JournalValidationFinding ExcessSnapshotDelete =
        new(Order, JournalFindingKind.ExcessPrivilege, "The role 'journal_writer' has DELETE on snapshots.sales_order.");

    private static readonly JournalValidationFinding UnknownInvoice =
        new("sales.invoice", JournalFindingKind.UnknownAggregate, "The catalog has the aggregate type 'sales.invoice'.");

    private readonly ManualTimeProvider _time = new(Start);
    private readonly RecordingLoggerProvider _logs = new();

    /// <summary>
    /// Gets every privilege check.
    /// </summary>
    /// <value>The privilege checks.</value>
    public static TheoryData<JournalPrivilegeCheck> PrivilegeChecks { get; } =
        [JournalPrivilegeCheck.Off, JournalPrivilegeCheck.Warn, JournalPrivilegeCheck.Fail];

    /// <summary>
    /// The validator subscribes once, at <see cref="ServiceLifecycleStage.RuntimeInitialize"/>.
    /// </summary>
    [Fact]
    public void GivenASiloLifecycleWhenParticipatingThenSubscribesAtRuntimeInitialize()
    {
        var lifecycle = new RecordingSiloLifecycle();
        var validator = new JournalStartupValidator(AggregateServices(SalesOrderRegistration.Configure));

        validator.Participate(lifecycle);

        var subscription = Assert.Single(lifecycle.Subscriptions);
        Assert.Equal(ServiceLifecycleStage.RuntimeInitialize, subscription.Stage);
        Assert.Equal(nameof(JournalStartupValidator), subscription.Name);
    }

    /// <summary>
    /// With complete registrations and no journal provider, the start goes on.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCompleteRegistrationsWhenStartingThenCompletes()
    {
        var lifecycle = new RecordingSiloLifecycle();
        new JournalStartupValidator(AggregateServices(SalesOrderRegistration.Configure)).Participate(lifecycle);

        await Assert.Single(lifecycle.Subscriptions).Observer.OnStart(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// With a problem in the registrations, the start fails, naming the aggregate type and the problem, before the
    /// journal is checked.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAMissingUpcasterWhenStartingThenThrowsNamingTheAggregateAndProblem()
    {
        var lifecycle = new RecordingSiloLifecycle();
        new JournalStartupValidator(AggregateServices(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)
            .WithEvent(SalesOrderJson.Default.OrderLineAdded, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema)))
            .Participate(lifecycle);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Assert.Single(lifecycle.Subscriptions).Observer.OnStart(TestContext.Current.CancellationToken));

        Assert.Contains("'sales.order'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("no upcaster path from 'com.example.sales.order.placed.v1'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>AddEventJournal</c> and <c>AddJournalAggregate</c> both register the validator, once.
    /// </summary>
    [Fact]
    public void GivenEventJournalAndAggregateWhenResolvingParticipantsThenHasOneValidator()
    {
        using var services = Silo(new FakeJournalValidator().Returns());

        Assert.Single(services.GetServices<ILifecycleParticipant<ISiloLifecycle>>().OfType<JournalStartupValidator>());
    }

    /// <summary>
    /// With no aggregates registered, there is nothing to check, and the outcome passes.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoAggregatesWhenStartingThenPassesWithoutCheckingTheJournal()
    {
        var validator = new FakeJournalValidator().Returns(MissingTable);
        var silo = new ServiceSiloBuilder();
        silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
        silo.AddEventJournal(options => options.Source = "/sales/order-service");
        silo.Services.AddSingleton<IJournalStore>(new InMemoryJournalStore()).AddSingleton<IJournalValidator>(validator);
        await using var services = silo.Services.BuildServiceProvider();

        await StartAsync(services);

        Assert.Empty(validator.Calls);
        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
    }

    /// <summary>
    /// Under <c>CustomStorage</c>, the journal is checked for the registered aggregate types, and with nothing found,
    /// the start goes on and the outcome passes without warnings.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCustomStorageAndAHealthyJournalWhenStartingThenChecksTheAggregatesAndPasses()
    {
        var validator = new FakeJournalValidator().Returns();
        await using var services = Silo(validator);

        await StartAsync(services);

        Assert.Equal([Order], Assert.Single(validator.Calls));
        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
        Assert.Empty(State(services).Messages);
    }

    /// <summary>
    /// Something missing always stops the silo, whatever the privilege check, naming what's missing; the outcome
    /// fails.
    /// </summary>
    /// <param name="privilegeCheck">The privilege check.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(PrivilegeChecks))]
    public async Task GivenSomethingMissingWhenStartingThenThrowsNamingIt(JournalPrivilegeCheck privilegeCheck)
    {
        await using var services = Silo(
            new FakeJournalValidator().Returns(MissingTable, UnknownInvoice),
            options => options.PrivilegeCheck = privilegeCheck);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains(MissingTable.Message, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(UnknownInvoice.Message, exception.Message, StringComparison.Ordinal);
        Assert.Equal(JournalValidationStatus.Failed, State(services).Status);
        Assert.Equal([MissingTable.Message], State(services).Messages);
    }

    /// <summary>
    /// Under <see cref="JournalPrivilegeCheck.Off"/>, excess rights are ignored: the start goes on, and nothing is
    /// logged.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenExcessRightsAndCheckOffWhenStartingThenIgnoresThem()
    {
        await using var services = Silo(
            new FakeJournalValidator().Returns(ExcessUpdate),
            options => options.PrivilegeCheck = JournalPrivilegeCheck.Off);

        await StartAsync(services);

        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
        Assert.Empty(State(services).Messages);
        Assert.DoesNotContain(Warnings(), message => message.Contains(ExcessUpdate.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// Under <see cref="JournalPrivilegeCheck.Warn"/>, the default, excess rights are logged as a warning, and the
    /// outcome passes with it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenExcessRightsAndCheckWarnWhenStartingThenWarnsAndPasses()
    {
        await using var services = Silo(new FakeJournalValidator().Returns(ExcessUpdate));

        await StartAsync(services);

        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
        Assert.Equal([ExcessUpdate.Message], State(services).Messages);
        Assert.Contains(Warnings(), message => message.Contains(ExcessUpdate.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// Under <see cref="JournalPrivilegeCheck.Fail"/>, excess rights stop the silo.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenExcessRightsAndCheckFailWhenStartingThenThrowsNamingThem()
    {
        await using var services = Silo(
            new FakeJournalValidator().Returns(ExcessUpdate),
            options => options.PrivilegeCheck = JournalPrivilegeCheck.Fail);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains(ExcessUpdate.Message, exception.Message, StringComparison.Ordinal);
        Assert.Equal(JournalValidationStatus.Failed, State(services).Status);
    }

    /// <summary>
    /// An aggregate type in the journal that this build doesn't register is only ever a warning.
    /// </summary>
    /// <param name="privilegeCheck">The privilege check.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(PrivilegeChecks))]
    public async Task GivenUnknownAggregateWhenStartingThenWarnsAndPasses(JournalPrivilegeCheck privilegeCheck)
    {
        await using var services = Silo(
            new FakeJournalValidator().Returns(UnknownInvoice),
            options => options.PrivilegeCheck = privilegeCheck);

        await StartAsync(services);

        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
        Assert.Equal([UnknownInvoice.Message], State(services).Messages);
        Assert.Contains(Warnings(), message => message.Contains(UnknownInvoice.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// A journal that's unavailable, then available, is retried after 1 second, then 2, and the start goes on.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalUnavailableThenAvailableWhenStartingThenRetriesAndPasses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var validator = new FakeJournalValidator()
            .Throws(new JournalUnavailableException("Connection refused."))
            .Throws(new JournalUnavailableException("Connection refused."))
            .Returns();
        await using var services = Silo(validator);

        var start = StartAsync(services);
        await AdvanceToNextTimerAsync(start, cancellationToken);
        await AdvanceToNextTimerAsync(start, cancellationToken);
        await start;

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], _time.Scheduled);
        Assert.Equal(3, validator.Calls.Count);
        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
    }

    /// <summary>
    /// The wait doubles from 1 second, up to 30.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLongOutageWhenStartingThenTheWaitDoublesUpToThirtySeconds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var validator = new FakeJournalValidator();
        for (var i = 0; i < 7; i++)
        {
            validator.Throws(new JournalUnavailableException("Connection refused."));
        }

        await using var services = Silo(
            validator.Returns(),
            options => options.StartupRetryTimeout = TimeSpan.FromMinutes(10));

        var start = StartAsync(services);
        for (var i = 0; i < 7; i++)
        {
            await AdvanceToNextTimerAsync(start, cancellationToken);
        }

        await start;

        Assert.Equal([1, 2, 4, 8, 16, 30, 30], _time.Scheduled.Select(delay => delay.TotalSeconds));
    }

    /// <summary>
    /// A journal unavailable for longer than the retry timeout stops the silo, naming the last cause; the last wait
    /// is cut to the time left.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalUnavailablePastTheTimeoutWhenStartingThenThrowsNamingTheCause()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var validator = new FakeJournalValidator().Throws(new JournalUnavailableException("Connection refused."));
        await using var services = Silo(validator, options => options.StartupRetryTimeout = TimeSpan.FromSeconds(4));

        var start = StartAsync(services);
        await AdvanceToNextTimerAsync(start, cancellationToken);
        await AdvanceToNextTimerAsync(start, cancellationToken);
        await AdvanceToNextTimerAsync(start, cancellationToken);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => start);

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1)], _time.Scheduled);
        Assert.Equal(4, validator.Calls.Count);
        Assert.Contains("Connection refused.", exception.Message, StringComparison.Ordinal);
        Assert.IsType<JournalUnavailableException>(exception.InnerException);
        Assert.Equal(JournalValidationStatus.Failed, State(services).Status);
    }

    /// <summary>
    /// With no retry timeout, an unavailable journal stops the silo at once, without waiting.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoRetryTimeoutWhenTheJournalIsUnavailableThenThrowsAtOnce()
    {
        var validator = new FakeJournalValidator().Throws(new JournalUnavailableException("Connection refused."));
        await using var services = Silo(validator, options => options.StartupRetryTimeout = TimeSpan.Zero);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains("Connection refused.", exception.Message, StringComparison.Ordinal);
        Assert.Single(validator.Calls);
        Assert.Empty(_time.Scheduled);
    }

    /// <summary>
    /// An error that isn't the journal being unavailable stops the silo at once, as it is.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOtherErrorWhenStartingThenThrowsItWithoutRetrying()
    {
        var error = new InvalidOperationException("Password authentication failed.");
        var validator = new FakeJournalValidator().Throws(error);
        await using var services = Silo(validator);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Same(error, exception);
        Assert.Single(validator.Calls);
        Assert.Empty(_time.Scheduled);
        Assert.Equal(JournalValidationStatus.Failed, State(services).Status);
    }

    /// <summary>
    /// Under <c>LogStorage</c>, the journal isn't used, so it's never checked, and the start goes on with no store.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLogStorageWhenStartingThenNeverChecksTheJournal()
    {
        var validator = new FakeJournalValidator().Returns(MissingTable);
        await using var services = Silo(validator, store: false, customStorage: false);

        await StartAsync(services);

        Assert.Empty(validator.Calls);
        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
    }

    /// <summary>
    /// Under <c>CustomStorage</c> with no journal store, the silo stops, naming the aggregate type and how to register
    /// a store.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCustomStorageAndNoStoreWhenStartingThenThrowsNamingTheRegistration()
    {
        await using var services = Silo(validator: null, store: false);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains("'sales.order'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("AddCairnPostgreSqlJournal()", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Under <c>CustomStorage</c>, a store with no validator, such as one of the application's own, stops the silo,
    /// naming the aggregate type and what to register: a journal is never used unchecked.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCustomStorageAndNoValidatorWhenStartingThenThrowsNamingTheRegistration()
    {
        await using var services = Silo(validator: null);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains("'sales.order'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IJournalValidator), exception.Message, StringComparison.Ordinal);
        Assert.Contains("AddCairnPostgreSqlJournal()", exception.Message, StringComparison.Ordinal);
        Assert.Equal(JournalValidationStatus.Failed, State(services).Status);
    }

    /// <summary>
    /// A snapshot validator doesn't stand in for the journal's: with snapshots checked and no journal validator, the
    /// silo still stops, and the snapshot store isn't checked either.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsAndNoValidatorWhenStartingThenThrowsNamingTheJournalValidator()
    {
        var snapshotValidator = new FakeJournalSnapshotValidator().Returns();
        await using var services = Silo(validator: null, snapshots: true, snapshotValidator: snapshotValidator);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains(nameof(IJournalValidator), exception.Message, StringComparison.Ordinal);
        Assert.Empty(snapshotValidator.Calls);
    }

    /// <summary>
    /// Under <c>CustomStorage</c>, an aggregate type with snapshots and no snapshot store stops the silo, naming the
    /// aggregate type and what to register: a misconfiguration never falls back to reading without snapshots.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsAndNoSnapshotStoreWhenStartingThenThrowsNamingTheRegistration()
    {
        await using var services = Silo(
            new FakeJournalValidator().Returns(),
            snapshots: true,
            snapshotStore: false,
            snapshotValidator: new FakeJournalSnapshotValidator().Returns());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains("'sales.order'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IJournalSnapshotStore), exception.Message, StringComparison.Ordinal);
        Assert.Equal(JournalValidationStatus.Failed, State(services).Status);
    }

    /// <summary>
    /// Under <c>CustomStorage</c>, an aggregate type with snapshots and no snapshot validator stops the silo, naming
    /// the aggregate type: the snapshot tables are never used unchecked.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsAndNoSnapshotValidatorWhenStartingThenThrowsNamingTheRegistration()
    {
        await using var services = Silo(new FakeJournalValidator().Returns(), snapshots: true);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Contains("'sales.order'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IJournalSnapshotValidator), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The snapshot validator is asked about the aggregate types with snapshots, and what's missing stops the silo,
    /// whatever the privilege check.
    /// </summary>
    /// <param name="privilegeCheck">The privilege check.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(PrivilegeChecks))]
    public async Task GivenASnapshotTableMissingWhenStartingThenThrowsNamingIt(JournalPrivilegeCheck privilegeCheck)
    {
        var snapshotValidator = new FakeJournalSnapshotValidator().Returns(MissingSnapshotTable);
        await using var services = Silo(
            new FakeJournalValidator().Returns(),
            options => options.PrivilegeCheck = privilegeCheck,
            snapshots: true,
            snapshotValidator: snapshotValidator);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(services));

        Assert.Equal([[Order]], snapshotValidator.Calls);
        Assert.Contains(MissingSnapshotTable.Message, exception.Message, StringComparison.Ordinal);
        Assert.Equal([MissingSnapshotTable.Message], State(services).Messages);
    }

    /// <summary>
    /// Excess rights on a snapshot table follow the privilege check, like those on a journal table.
    /// </summary>
    /// <param name="privilegeCheck">The privilege check.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(PrivilegeChecks))]
    public async Task GivenExcessSnapshotRightsWhenStartingThenFollowsThePrivilegeCheck(JournalPrivilegeCheck privilegeCheck)
    {
        await using var services = Silo(
            new FakeJournalValidator().Returns(),
            options => options.PrivilegeCheck = privilegeCheck,
            snapshots: true,
            snapshotValidator: new FakeJournalSnapshotValidator().Returns(ExcessSnapshotDelete));

        var exception = await Record.ExceptionAsync(() => StartAsync(services));

        Assert.Equal(privilegeCheck == JournalPrivilegeCheck.Fail, exception is InvalidOperationException);
        Assert.Equal(
            privilegeCheck == JournalPrivilegeCheck.Warn,
            Warnings().Any(message => message.Contains(ExcessSnapshotDelete.Message, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A snapshot store that's unavailable, then available, is retried, and the start goes on.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotStoreUnavailableThenAvailableWhenStartingThenRetriesAndPasses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var snapshotValidator = new FakeJournalSnapshotValidator()
            .Throws(new JournalUnavailableException("Connection refused."))
            .Returns();
        await using var services = Silo(
            new FakeJournalValidator().Returns(),
            snapshots: true,
            snapshotValidator: snapshotValidator);

        var start = StartAsync(services);
        await AdvanceToNextTimerAsync(start, cancellationToken);
        await start;

        Assert.Equal(2, snapshotValidator.Calls.Count);
        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
    }

    /// <summary>
    /// Without snapshots, the snapshot store isn't checked, nor needed.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoSnapshotsWhenStartingThenNeverChecksTheSnapshotStore()
    {
        var snapshotValidator = new FakeJournalSnapshotValidator().Returns(MissingSnapshotTable);
        await using var services = Silo(
            new FakeJournalValidator().Returns(),
            snapshotStore: false,
            snapshotValidator: snapshotValidator);

        await StartAsync(services);

        Assert.Empty(snapshotValidator.Calls);
        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
    }

    /// <summary>
    /// Under <c>LogStorage</c>, snapshots don't apply: an aggregate type with them needs no snapshot store, and none
    /// is checked.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLogStorageAndSnapshotsWhenStartingThenNeedsNoSnapshotStore()
    {
        await using var services = Silo(
            validator: null,
            store: false,
            customStorage: false,
            snapshots: true,
            snapshotStore: false);

        await StartAsync(services);

        Assert.Equal(JournalValidationStatus.Passed, State(services).Status);
    }

    /// <inheritdoc />
    public void Dispose() => _logs.Dispose();

    private static ServiceProvider AggregateServices(Action<JournalAggregateBuilder> configure) =>
        new ServiceCollection().AddJournalAggregate<SalesOrderGrain>(configure).BuildServiceProvider();

    private static JournalValidationResult State(IServiceProvider services) =>
        services.GetRequiredService<JournalValidationState>().Current;

    private static Task StartAsync(IServiceProvider services)
    {
        var lifecycle = new RecordingSiloLifecycle();
        services.GetServices<ILifecycleParticipant<ISiloLifecycle>>().OfType<JournalStartupValidator>().Single()
            .Participate(lifecycle);
        return Assert.Single(lifecycle.Subscriptions).Observer.OnStart(TestContext.Current.CancellationToken);
    }

    private ServiceProvider Silo(
        IJournalValidator? validator,
        Action<EventJournalOptions>? configure = null,
        bool store = true,
        bool customStorage = true,
        bool snapshots = false,
        bool snapshotStore = true,
        IJournalSnapshotValidator? snapshotValidator = null)
    {
        var silo = new ServiceSiloBuilder();
        if (customStorage)
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
        }
        else
        {
            silo.AddLogStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
        }

        silo.AddEventJournal(options =>
        {
            options.Source = "/sales/order-service";
            configure?.Invoke(options);
        });
        silo.Services
            .AddSingleton<TimeProvider>(_time)
            .AddLogging(logging => logging.AddProvider(_logs))
            .AddJournalAggregate<SalesOrderGrain>(snapshots
                ? aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 10)
                : SalesOrderRegistration.Configure);
        var journal = new InMemoryJournalStore();
        if (store)
        {
            silo.Services.AddSingleton<IJournalStore>(journal);
        }

        if (snapshotStore)
        {
            silo.Services.AddSingleton<IJournalSnapshotStore>(journal);
        }

        if (validator is not null)
        {
            silo.Services.AddSingleton(validator);
        }

        if (snapshotValidator is not null)
        {
            silo.Services.AddSingleton(snapshotValidator);
        }

        return silo.Services.BuildServiceProvider();
    }

    // Waits for the start to arm a timer, and fires it; fails if the start ends instead, rather than wait forever.
    private async Task AdvanceToNextTimerAsync(Task start, CancellationToken cancellationToken)
    {
        var next = _time.NextTimerAsync(cancellationToken).AsTask();
        if (await Task.WhenAny(next, start) != next)
        {
            await start;
            Assert.Fail("The start ended without waiting to retry.");
        }

        _time.Advance(await next);
    }

    private IEnumerable<string> Warnings() =>
        _logs.Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message);
}
