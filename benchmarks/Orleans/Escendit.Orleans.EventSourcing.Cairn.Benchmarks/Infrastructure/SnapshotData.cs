// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using System.Globalization;
using System.Text;
using System.Text.Json;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// The JSON of a state of a given size, for the snapshot store benchmarks: the ledger's own state when it's small, or a
/// state with order lines, each with its own values, as large states tend to be.
/// </summary>
public static class SnapshotData
{
    /// <summary>
    /// Creates the JSON of a state of about a given size.
    /// </summary>
    /// <param name="bytes">The size, in bytes: up to 100 for the ledger's own state.</param>
    /// <returns>The UTF-8 JSON, at least <paramref name="bytes"/> long when larger than the ledger's state.</returns>
    public static byte[] Create(int bytes)
    {
        if (bytes <= 100)
        {
            return JsonSerializer.SerializeToUtf8Bytes(new LedgerState { Count = 1, Total = 1 }, LedgerJson.Default.LedgerState);
        }

        var json = new StringBuilder("{\"count\":1,\"total\":1,\"lines\":[");
        var line = 0;
        while (json.Length < bytes)
        {
            line++;
            if (line > 1)
            {
                json.Append(',');
            }

            json.Append(CultureInfo.InvariantCulture, $"{{\"line\":{line},\"sku\":\"sku-{(line * 7919) % 100_000:D5}\",")
                .Append(CultureInfo.InvariantCulture, $"\"quantity\":{((line * 31) % 97) + 1},\"amount\":{(line * 104_729) % 1_000_000},")
                .Append(CultureInfo.InvariantCulture, $"\"memo\":\"Line {line} of order {(line * 6_151) % 100_000:D5}, period 2026-{(line % 12) + 1:D2}\"}}");
        }

        return Encoding.UTF8.GetBytes(json.Append("]}").ToString());
    }
}
