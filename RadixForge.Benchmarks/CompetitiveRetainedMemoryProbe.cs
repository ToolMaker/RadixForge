// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Diagnostics;
using KTrie;
using TrieHard.PrefixLookup;

namespace RadixForge.Benchmarks;

internal static class CompetitiveRetainedMemoryProbe
{
    private static readonly string[] Implementations =
    [
        "radix-forge-buffered",
        "radix-forge-direct",
        "ktrie",
        "prefix-lookup",
        "dictionary",
        "sorted-array"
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
            throw new ArgumentException($"Unknown competitive memory implementation '{implementation}'.");
        }

        Measure(implementation);
    }

    private static object Build(
        string implementation,
        KeyValuePair<string, string>[] entries,
        out int count)
    {
        switch (implementation)
        {
            case "radix-forge-buffered":
                {
                    var index = RadixForgeBenchmarkFactory.Create();
                    index.AddRange(entries);
                    index.Compact();
                    count = index.Count;
                    return index;
                }
            case "radix-forge-direct":
                {
                    var index = RadixForgeBenchmarkFactory.Create(
                        mutationMode: RadixIndexMutationMode.Direct);
                    index.AddRange(entries);
                    count = index.Count;
                    return index;
                }
            case "ktrie":
                {
                    TrieDictionary<string> index = CompetitiveIndexHelpers.CreateKTrie(StringComparison.Ordinal);
                    foreach (var entry in entries)
                    {
                        index.Add(entry.Key, entry.Value);
                    }

                    count = index.Count;
                    return index;
                }
            case "prefix-lookup":
                {
                    PrefixLookup<string> index = CompetitiveIndexHelpers.CreatePrefixLookup(StringComparison.Ordinal);
                    foreach (var entry in entries)
                    {
                        index[entry.Key] = entry.Value;
                    }

                    count = index.Count;
                    return index;
                }
            case "dictionary":
                {
                    var index = new Dictionary<string, string>(entries.Length, StringComparer.Ordinal);
                    foreach (var entry in entries)
                    {
                        index.Add(entry.Key, entry.Value);
                    }

                    count = index.Count;
                    return index;
                }
            case "sorted-array":
                {
                    var index = entries
                        .OrderBy(static entry => entry.Key, StringComparer.Ordinal)
                        .ToArray();
                    count = index.Length;
                    return index;
                }
            default:
                throw new UnreachableException();
        }
    }

    private static void Measure(string implementation)
    {
        const int entryCount = 50_000;
        var entries = BenchmarkData.CreateUniqueEntries(entryCount);
        RetainedMemoryProbe.ForceCollection();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();
        var index = Build(implementation, entries, out var count);
        stopwatch.Stop();
        RetainedMemoryProbe.ForceCollection();
        var retainedBytes = GC.GetTotalMemory(forceFullCollection: true) - before;

        RetainedMemoryProbe.Write(new
        {
            Scenario = "competitive-retained-memory",
            Implementation = implementation,
            Count = count,
            BuildMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            RetainedManagedBytes = retainedBytes,
            BytesPerEntry = retainedBytes / (double)entryCount
        });

        (index as IDisposable)?.Dispose();
        GC.KeepAlive(index);
        GC.KeepAlive(entries);
    }
}
