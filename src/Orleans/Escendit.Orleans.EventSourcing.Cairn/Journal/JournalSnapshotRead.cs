// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// What reading a stream's snapshot found.
/// </summary>
/// <param name="Status">Whether the snapshot may be read.</param>
/// <param name="Snapshot">
/// The snapshot when <paramref name="Status"/> is <see cref="JournalSnapshotStatus.Usable"/>; otherwise
/// <see langword="null"/>.
/// </param>
public sealed record JournalSnapshotRead(JournalSnapshotStatus Status, JournalSnapshot? Snapshot);
