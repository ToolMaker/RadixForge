// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Diagnostics;

namespace RadixForge.Benchmarks;

internal static class RangeRetainedMemoryProbe
{
    private static readonly string[] Implementations =
    [
        "radix-forge-direct",
        "sorted-dictionary",
        "sorted-list",
        "sorted-set",
        "packed-array"
    ];

    public static void Run(string implementation)
    {
        if (string.Equals(implementation, "all", StringComparison.Ordinal))
        {
            foreach (var name in Implementations)
            {
                Measure(name);
            }

            return;
        }

        if (!Implementations.Contains(implementation, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unknown range memory implementation '{implementation}'.");
        }

        Measure(implementation);
    }

    private static object Build(string implementation, RangeEntry[] entries, out int count)
    {
        switch (implementation)
        {
            case "radix-forge-direct":
                {
                    var index = new RadixIndex<int, int>(
                        RadixKeyCodecs.Int32,
                        new RadixIndexOptions { MutationMode = RadixIndexMutationMode.Direct });
                    foreach (var entry in entries)
                    {
                        index.Add(entry.Key, entry.Value);
                    }

                    count = index.Count;
                    return index;
                }
            case "sorted-dictionary":
                {
                    var index = new SortedDictionaryScanRangeIndex(entries);
                    count = index.Count;
                    return index;
                }
            case "sorted-list":
                {
                    var index = new SortedListRangeIndex(entries);
                    count = index.Count;
                    return index;
                }
            case "sorted-set":
                {
                    var index = new SortedSetRangeIndex(entries);
                    count = index.Count;
                    return index;
                }
            case "packed-array":
                {
                    var index = new PackedRangeIndex(entries);
                    count = index.Count;
                    return index;
                }
            default:
                throw new UnreachableException();
        }
    }

    private static void Measure(string implementation)
    {
        var entries = RangeBenchmarkData.CreateEntries();
        RetainedMemoryProbe.ForceCollection();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();
        var index = Build(implementation, entries, out var count);
        stopwatch.Stop();
        RetainedMemoryProbe.ForceCollection();
        var retainedBytes = GC.GetTotalMemory(forceFullCollection: true) - before;

        RetainedMemoryProbe.Write(new
        {
            Scenario = "range-retained-memory",
            Implementation = implementation,
            Count = count,
            BuildMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            RetainedManagedBytes = retainedBytes,
            BytesPerEntry = retainedBytes / (double)entries.Length
        });

        (index as IDisposable)?.Dispose();
        GC.KeepAlive(index);
        GC.KeepAlive(entries);
    }
}
