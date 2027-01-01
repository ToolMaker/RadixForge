// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class BenchmarkData
{
    public static KeyValuePair<string, string>[] CreateUniqueEntries(
        int count,
        string prefix = "customer")
    {
        var result = new KeyValuePair<string, string>[count];
        for (var id = 0; id < count; id++)
        {
            var mixed = unchecked((uint)(id * 2_654_435_761));
            var value = $"{prefix}-{id % 1000:D3}-{id:D8}-{mixed:x8}";
            var physicalKey = $"storage/{id:D8}.dat";
            result[id] = new KeyValuePair<string, string>(value, physicalKey);
        }

        return result;
    }

    public static KeyValuePair<string, string>[] CreateReplacementEntries(
        IReadOnlyList<KeyValuePair<string, string>> existing)
    {
        var result = new KeyValuePair<string, string>[existing.Count];
        for (var id = 0; id < existing.Count; id++)
        {
            var mixed = unchecked((uint)(id * 2_246_822_519));
            var value = $"replacement-{id % 1000:D3}-{id:D8}-{mixed:x8}";
            result[id] = new KeyValuePair<string, string>(value, existing[id].Value);
        }

        return result;
    }

    public static KeyValuePair<string, string>[] CreateHighFanInEntries(int count)
        => Enumerable.Range(0, count)
            .Select(static id => new KeyValuePair<string, string>("active", $"record/{id:D8}"))
            .ToArray();
}
