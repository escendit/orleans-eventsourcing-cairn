// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Hosting;

using System.Reflection;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using global::Orleans;
using global::Orleans.EventSourcing;
using global::Orleans.Providers;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using CustomStorageProvider = global::Orleans.EventSourcing.CustomStorage.LogConsistencyProvider;

/// <summary>
/// Validates the journal aggregates when the silo starts, at <see cref="ServiceLifecycleStage.RuntimeInitialize"/>, so
/// a misconfigured silo never becomes active.
/// </summary>
/// <remarks>
/// <para>
/// First it runs the checks on the registrations, which stop the silo on any problem. Then, for the aggregates whose
/// log-consistency provider is <c>CustomStorage</c>, it checks the journal with the store's
/// <see cref="IJournalValidator"/>, trying again while the journal is unavailable, for up to
/// <see cref="EventJournalOptions.StartupRetryTimeout"/>. Such an aggregate needs both an <see cref="IJournalStore"/>
/// and its validator: without either, the silo doesn't start. Something missing stops the silo; excess rights follow
/// <see cref="EventJournalOptions.PrivilegeCheck"/>; an aggregate type the build doesn't register is a warning. The
/// outcome is recorded in <see cref="JournalValidationState"/>, for the health check.
/// </para>
/// <para>
/// For the aggregates among them that take snapshots, it also checks the snapshot store with its
/// <see cref="IJournalSnapshotValidator"/>, the same way. Such an aggregate needs both a
/// <see cref="IJournalSnapshotStore"/> and its validator: without either, the silo doesn't start.
/// </para>
/// <para>
/// Under <c>LogStorage</c>, or another provider, the journal isn't used, so it isn't checked.
/// </para>
/// </remarks>
/// <param name="services">The silo's services, resolved when the silo starts.</param>
internal sealed partial class JournalStartupValidator(IServiceProvider services) : ILifecycleParticipant<ISiloLifecycle>
{
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    private enum FindingOutcome
    {
        Ignored,
        Warning,
        Failure,
    }

    /// <inheritdoc />
    public void Participate(ISiloLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        lifecycle.Subscribe(nameof(JournalStartupValidator), ServiceLifecycleStage.RuntimeInitialize, Validate);
    }

    private static string FormatProblems(IReadOnlyList<string> problems) =>
        $"The journal can't serve the silo's aggregates ({problems.Count} problem(s)):"
        + string.Concat(problems.Select(problem => $"{Environment.NewLine}- {problem}"));

    private static string Quote(IEnumerable<string> aggregateTypes) =>
        string.Join(", ", aggregateTypes.Select(aggregateType => $"'{aggregateType}'"));

    // Something missing always stops the silo, excess rights follow the privilege check, and an aggregate type the
    // build doesn't register is only a warning.
    private static FindingOutcome Classify(JournalFindingKind kind, JournalPrivilegeCheck privilegeCheck) =>
        kind switch
        {
            JournalFindingKind.ExcessPrivilege => privilegeCheck switch
            {
                JournalPrivilegeCheck.Off => FindingOutcome.Ignored,
                JournalPrivilegeCheck.Warn => FindingOutcome.Warning,
                _ => FindingOutcome.Failure,
            },
            JournalFindingKind.UnknownAggregate => FindingOutcome.Warning,
            _ => FindingOutcome.Failure,
        };

    private static string AggregateType(JournalAggregateRegistration registration) =>
        JournalAggregateChecks.FindAggregateType(registration.GrainType)!;

    private static async Task<IReadOnlyList<JournalValidationFinding>> ValidateWithRetriesAsync(
        Func<CancellationToken, Task<IReadOnlyList<JournalValidationFinding>>> validate,
        TimeSpan timeout,
        TimeProvider time,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var start = time.GetUtcNow();
        var deadline = timeout >= DateTimeOffset.MaxValue - start ? DateTimeOffset.MaxValue : start + timeout;
        var delay = FirstRetryDelay;
        var attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                return await validate(cancellationToken);
            }
            catch (JournalUnavailableException exception)
            {
                var remaining = deadline - time.GetUtcNow();
                if (remaining <= TimeSpan.Zero)
                {
                    throw new InvalidOperationException(
                        $"The journal couldn't be reached within {timeout} ({attempt} attempt(s)), so the silo can't "
                        + $"start: {exception.Message}",
                        exception);
                }

                var wait = delay < remaining ? delay : remaining;
                LogUnavailable(logger, exception, attempt, wait);
                await Task.Delay(wait, time, cancellationToken);
                delay = delay * 2 < MaxRetryDelay ? delay * 2 : MaxRetryDelay;
            }
        }
    }

    // Each finding is a warning, which is logged, a failure, or ignored, by its kind and the privilege check.
    private static (List<string> Warnings, List<string> Failures) SortFindings(
        IEnumerable<JournalValidationFinding> findings,
        JournalPrivilegeCheck privilegeCheck,
        ILogger logger)
    {
        List<string> warnings = [];
        List<string> failures = [];
        foreach (var finding in findings)
        {
            switch (Classify(finding.Kind, privilegeCheck))
            {
                case FindingOutcome.Warning:
                    LogFinding(logger, finding.Message);
                    warnings.Add(finding.Message);
                    break;
                case FindingOutcome.Failure:
                    failures.Add(finding.Message);
                    break;
                default:
                    break;
            }
        }

        return (warnings, failures);
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "No journal aggregate uses the CustomStorage log-consistency provider, so the journal isn't checked.")]
    private static partial void LogNoJournalAggregates(ILogger logger);

    // EventId 2 was the warning for a store without a validator, which now stops the silo. It's retired: never reuse
    // it, so a log query for it never matches something else.
    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "The journal can't be reached (attempt {Attempt}); trying again in {Delay}.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception, int attempt, TimeSpan delay);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "The journal check found: {Finding}")]
    private static partial void LogFinding(ILogger logger, string finding);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Information,
        Message = "The journal can serve the aggregate type(s) {AggregateTypes}.")]
    private static partial void LogPassed(ILogger logger, IReadOnlyList<string> aggregateTypes);

    private async Task Validate(CancellationToken cancellationToken)
    {
        var state = services.GetService<JournalValidationState>();
        IReadOnlyList<string> warnings;
        IReadOnlyList<string> failures;
        try
        {
            (warnings, failures) = await CheckAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            state?.Fail([exception.Message]);
            throw;
        }

        if (failures.Count > 0)
        {
            state?.Fail(failures);
            throw new InvalidOperationException(FormatProblems(failures));
        }

        state?.Pass(warnings);
    }

    private async Task<(IReadOnlyList<string> Warnings, IReadOnlyList<string> Failures)> CheckAsync(
        CancellationToken cancellationToken)
    {
        List<JournalAggregateRegistration> registrations = [.. services.GetServices<JournalAggregateRegistration>()];
        if (registrations.Count == 0)
        {
            return ([], []);
        }

        // Building the catalog runs the checks on the registrations, and throws with every problem.
        _ = services.GetRequiredService<JournalAggregateCatalog>();

        var logger = (ILogger?)services.GetService<ILogger<JournalStartupValidator>>()
            ?? NullLogger<JournalStartupValidator>.Instance;
        List<JournalAggregateRegistration> customStorage =
            [.. registrations.Where(registration => UsesCustomStorage(registration.GrainType))];
        List<string> aggregateTypes = [.. customStorage.Select(AggregateType)];
        if (aggregateTypes.Count == 0)
        {
            LogNoJournalAggregates(logger);
            return ([], []);
        }

        if (services.GetService<IJournalStore>() is null)
        {
            throw new InvalidOperationException(
                $"The aggregate type(s) {Quote(aggregateTypes)} use the CustomStorage log-consistency provider, but "
                + "no journal store is registered. Register one on the silo's services, such as with "
                + "AddCairnPostgreSqlJournal().");
        }

        // A store comes with its checks: one that has nothing to check registers a validator that returns no
        // findings. A store without them would take traffic unchecked.
        var validator = services.GetService<IJournalValidator>()
            ?? throw new InvalidOperationException(
                $"The aggregate type(s) {Quote(aggregateTypes)} use the CustomStorage log-consistency provider, but "
                + $"no journal validator ({nameof(IJournalValidator)}) is registered to check the journal store. "
                + "Register the store's validator with it, such as with AddCairnPostgreSqlJournal(). A store with "
                + "nothing to check registers a validator that returns no findings.");

        List<string> snapshotTypes =
            [.. customStorage.Where(registration => registration.Snapshots is not null).Select(AggregateType)];
        var snapshotValidator = GetSnapshotValidator(snapshotTypes);

        var options = services.GetService<IOptions<EventJournalOptions>>()?.Value ?? new EventJournalOptions();
        var time = services.GetService<TimeProvider>() ?? TimeProvider.System;
        List<JournalValidationFinding> findings =
        [
            .. await ValidateWithRetriesAsync(
                token => validator.ValidateAsync(aggregateTypes, token),
                options.StartupRetryTimeout,
                time,
                logger,
                cancellationToken),
        ];

        if (snapshotValidator is not null)
        {
            findings.AddRange(await ValidateWithRetriesAsync(
                token => snapshotValidator.ValidateSnapshotsAsync(snapshotTypes, token),
                options.StartupRetryTimeout,
                time,
                logger,
                cancellationToken));
        }

        var (warnings, failures) = SortFindings(findings, options.PrivilegeCheck, logger);
        if (failures.Count == 0)
        {
            LogPassed(logger, aggregateTypes);
        }

        return (warnings, failures);
    }

    // Snapshots are strict: an aggregate type that takes them needs a snapshot store and its checks, or the silo
    // doesn't start. A snapshot is a cache, but a silo that quietly reads without it is slow where nobody looks.
    private IJournalSnapshotValidator? GetSnapshotValidator(List<string> snapshotTypes)
    {
        if (snapshotTypes.Count == 0)
        {
            return null;
        }

        if (services.GetService<IJournalSnapshotStore>() is null)
        {
            throw new InvalidOperationException(
                $"The aggregate type(s) {Quote(snapshotTypes)} take snapshots, but no {nameof(IJournalSnapshotStore)} "
                + "is registered. Register one on the silo's services, such as with AddCairnPostgreSqlJournal(), "
                + "or remove WithSnapshots.");
        }

        return services.GetService<IJournalSnapshotValidator>()
            ?? throw new InvalidOperationException(
                $"The aggregate type(s) {Quote(snapshotTypes)} take snapshots, but no "
                + $"{nameof(IJournalSnapshotValidator)} is registered to check the snapshot store. Register the "
                + "snapshot store's validator with it, such as with AddCairnPostgreSqlJournal().");
    }

    // The same lookup Orleans makes when it activates the grain: the provider the grain names, or the default one.
    private bool UsesCustomStorage(Type grainType)
    {
        var attribute = grainType.GetCustomAttribute<LogConsistencyProviderAttribute>(inherit: true);
        var factory = attribute is null
            ? services.GetService<ILogViewAdaptorFactory>()
            : services.GetKeyedService<ILogViewAdaptorFactory>(attribute.ProviderName);
        return factory is CustomStorageProvider;
    }
}
