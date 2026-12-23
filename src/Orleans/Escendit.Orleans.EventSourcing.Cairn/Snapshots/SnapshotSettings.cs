// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Snapshots;

/// <summary>
/// How one aggregate type's snapshots are written, read, and told apart from those of another build's state.
/// </summary>
internal sealed class SnapshotSettings
{
    private readonly SnapshotRegistration _registration;

    private SnapshotSettings(SnapshotRegistration registration, string stateHash)
    {
        _registration = registration;
        StateHash = stateHash;
    }

    /// <summary>
    /// Gets the state's CLR type.
    /// </summary>
    /// <value>The type.</value>
    public Type StateType => _registration.StateType;

    /// <summary>
    /// Gets the state's version, from the registration.
    /// </summary>
    /// <value>The version, from 1.</value>
    public int StateVersion => _registration.StateVersion;

    /// <summary>
    /// Gets how many events past its last snapshot an activation takes another.
    /// </summary>
    /// <value>The number of events, from 1.</value>
    public int Every => _registration.Every;

    /// <summary>
    /// Gets the hash of the state's JSON contract (see <see cref="StateContractHash"/>).
    /// </summary>
    /// <value>64 lowercase hexadecimal digits.</value>
    public string StateHash { get; }

    /// <summary>
    /// Builds the settings of a registration, computing the hash of its state's contract.
    /// </summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The settings.</returns>
    public static SnapshotSettings Create(SnapshotRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        return new SnapshotSettings(registration, StateContractHash.Compute(registration.TypeInfo));
    }

    /// <summary>
    /// Writes a state as UTF-8 JSON.
    /// </summary>
    /// <param name="state">The state, of <see cref="StateType"/>.</param>
    /// <returns>The JSON.</returns>
    public byte[] Serialize(object state) => _registration.Serialize(state);

    /// <summary>
    /// Reads UTF-8 JSON as a state.
    /// </summary>
    /// <param name="data">The JSON.</param>
    /// <returns>The state, or <see langword="null"/> for a JSON <c>null</c>.</returns>
    /// <exception cref="System.Text.Json.JsonException">The JSON isn't a state.</exception>
    public object? Deserialize(ReadOnlyMemory<byte> data) => _registration.Deserialize(data);
}
