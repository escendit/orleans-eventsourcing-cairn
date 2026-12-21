// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans.EventSourcing;
using global::Orleans.EventSourcing.CustomStorage;
using global::Orleans.Providers;

/// <summary>
/// A journaled grain on the <c>CustomStorage</c> provider that records how Orleans calls its storage, to pin what
/// Orleans does when <c>ApplyUpdatesToStorage</c> reports a conflict.
/// </summary>
/// <remarks>
/// Test code only. It raises with plain <c>RaiseEvent</c> in <see cref="RaiseMode.Unconditional"/> on purpose, to show
/// what the "commands raise with <c>RaiseConditionalEvents</c>" rule guards against. Its key format,
/// <c>&lt;aggregate-id&gt;/&lt;writer&gt;</c>, is not Cairn's <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c>.
/// </remarks>
/// <param name="log">The shared event log.</param>
[LogConsistencyProvider(ProviderName = ProviderName)]
public sealed class ConflictProbeGrain(IConflictProbeLog log)
    : JournaledGrain<ConflictProbeState, ConflictProbeEvent>,
    IConflictProbeGrain,
    ICustomStorageInterface<ConflictProbeState, ConflictProbeEvent>
{
    /// <summary>
    /// The log-consistency provider name the grain uses.
    /// </summary>
    public const string ProviderName = "Journal";

    /// <summary>
    /// How many times a command may run before it gives up.
    /// </summary>
    private const int MaxAttempts = 3;

    private readonly List<StorageCall> _storageCalls = [];
    private int _commandExecutions;
    private bool? _firstConditionalRaiseResult;
    private int? _versionAfterFailedConditionalRaise;

    private string Stream
    {
        get
        {
            var key = this.GetPrimaryKeyString();
            var separator = key.LastIndexOf('/');
            return separator > 0
                ? key[..separator]
                : throw new InvalidOperationException($"The key '{key}' isn't '<aggregate-id>/<writer>'.");
        }
    }

    /// <inheritdoc />
    public async Task<ConflictProbeReport> Load(CancellationToken cancellationToken)
    {
        await RefreshNow();
        return CreateReport();
    }

    /// <inheritdoc />
    public Task<WithdrawalResult> Withdraw(int amount, string eventId, RaiseMode mode, CancellationToken cancellationToken) =>
        mode switch
        {
            RaiseMode.Unconditional => WithdrawUnconditionally(amount, eventId),
            RaiseMode.Conditional => WithdrawConditionally(amount, eventId),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown raise mode."),
        };

    /// <inheritdoc />
    public Task<ConflictProbeReport> GetReport(CancellationToken cancellationToken) => Task.FromResult(CreateReport());

    /// <inheritdoc />
    public async Task<KeyValuePair<int, ConflictProbeState>> ReadStateFromStorage()
    {
        var events = await log.ReadAsync(Stream, CancellationToken.None);
        var state = new ConflictProbeState();
        foreach (var @event in events)
        {
            state.Apply(@event);
        }

        return new KeyValuePair<int, ConflictProbeState>(events.Count, state);
    }

    /// <inheritdoc />
    public async Task<bool> ApplyUpdatesToStorage(IReadOnlyList<ConflictProbeEvent> updates, int expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(updates);
        var result = await log.AppendAsync(Stream, expectedVersion, updates, CancellationToken.None);
        _storageCalls.Add(new StorageCall(expectedVersion, [.. updates.Select(update => update.EventId)], result));
        return result;
    }

    /// <inheritdoc />
    public Task ClearStoredState() =>
        throw new NotSupportedException("The conflict probe never clears its stream.");

    /// <inheritdoc />
    protected override void TransitionState(ConflictProbeState state, ConflictProbeEvent @event)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Apply(@event);
    }

    private async Task<WithdrawalResult> WithdrawUnconditionally(int amount, string eventId)
    {
        _commandExecutions++;
        if (State.Balance < amount)
        {
            return new WithdrawalResult(WithdrawalOutcome.Rejected, 1);
        }

        RaiseEvent(new Withdrawn(amount, eventId));
        await ConfirmEvents();
        return new WithdrawalResult(WithdrawalOutcome.Accepted, 1);
    }

    private async Task<WithdrawalResult> WithdrawConditionally(int amount, string eventId)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            _commandExecutions++;
            if (State.Balance < amount)
            {
                return new WithdrawalResult(WithdrawalOutcome.Rejected, attempt);
            }

            var raised = await RaiseConditionalEvent(new Withdrawn(amount, eventId));
            _firstConditionalRaiseResult ??= raised;
            if (raised)
            {
                return new WithdrawalResult(WithdrawalOutcome.Accepted, attempt);
            }

            _versionAfterFailedConditionalRaise ??= Version;
            await RefreshNow();
        }

        throw new InvalidOperationException($"The withdrawal lost {MaxAttempts} conflicts in a row.");
    }

    private ConflictProbeReport CreateReport() =>
        new()
        {
            Version = Version,
            Balance = State.Balance,
            CommandExecutions = _commandExecutions,
            StorageCalls = [.. _storageCalls],
            FirstConditionalRaiseResult = _firstConditionalRaiseResult,
            VersionAfterFailedConditionalRaise = _versionAfterFailedConditionalRaise,
        };
}
