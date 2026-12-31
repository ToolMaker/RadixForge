// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge.Benchmarks.Prototypes;
using System.Diagnostics;
using KTrie;
using TrieHard.PrefixLookup;

namespace RadixForge.Benchmarks;

internal static class PrototypeRetainedMemoryProbe
{
    private static readonly string[] Implementations =
    [
        "radix-forge",
        "path-compressed-char",
        "byte-radix-utf8",
        "byte-radix-utf16",
        "patricia-utf8",
        "prefix-lookup",
        "ktrie",
        "dictionary"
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
            throw new ArgumentException($"Unknown prototype memory implementation '{implementation}'.");
        }

        Measure(implementation);
    }

    private static object Build(string implementation, string[] keys, out int count)
    {
        switch (implementation)
        {
            case "radix-forge":
                {
                    var index = new RadixIndex<string, int>(
                        RadixKeyCodecs.Utf16Ordinal,
                        new RadixIndexOptions
                        {
                            MutationMode = RadixIndexMutationMode.Direct
                        });
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index.Add(keys[id], id + 1);
                    }

                    count = index.Count;
                    return index;
                }
            case "path-compressed-char":
                {
                    var index = new PathCompressedCharIndex();
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index.Set(keys[id], id + 1);
                    }

                    count = index.Count;
                    return index;
                }
            case "byte-radix-utf8":
                {
                    var index = new Utf8AdaptiveRadixStringIndex();
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index.Set(keys[id], id + 1);
                    }

                    count = index.Count;
                    return index;
                }
            case "byte-radix-utf16":
                {
                    var index = new Utf16AdaptiveRadixStringIndex();
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index.Set(keys[id], id + 1);
                    }

                    count = index.Count;
                    return index;
                }
            case "patricia-utf8":
                {
                    var index = new Utf8PatriciaStringIndex();
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index.Set(keys[id], id + 1);
                    }

                    count = index.Count;
                    return index;
                }
            case "prefix-lookup":
                {
                    var index = new PrefixLookup<int>(caseSensitive: true);
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index[keys[id]] = id + 1;
                    }

                    // PrefixLookup.Count reports its internal structural count,
                    // not the number of inserted keys for this dataset.
                    count = keys.Length;
                    return index;
                }
            case "ktrie":
                {
                    var index = new TrieDictionary<int>();
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index.Add(keys[id], id + 1);
                    }

                    count = index.Count;
                    return index;
                }
            case "dictionary":
                {
                    var index = new Dictionary<string, int>(keys.Length, StringComparer.Ordinal);
                    for (var id = 0; id < keys.Length; id++)
                    {
                        index.Add(keys[id], id + 1);
                    }

                    count = index.Count;
                    return index;
                }
            default:
                throw new UnreachableException();
        }
    }

    private static void Measure(string implementation)
    {
        const int entryCount = 50_000;
        var keys = BenchmarkData.CreateUniqueEntries(entryCount)
            .Select(static entry => entry.Key)
            .ToArray();
        RetainedMemoryProbe.ForceCollection();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();
        var index = Build(implementation, keys, out var count);
        stopwatch.Stop();
        RetainedMemoryProbe.ForceCollection();
        var retainedBytes = GC.GetTotalMemory(forceFullCollection: true) - before;

        RetainedMemoryProbe.Write(new
        {
            Scenario = "prototype-retained-memory",
            Implementation = implementation,
            Count = count,
            BuildMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            RetainedManagedBytes = retainedBytes,
            BytesPerEntry = retainedBytes / (double)entryCount
        });

        (index as IDisposable)?.Dispose();
        GC.KeepAlive(index);
        GC.KeepAlive(keys);
    }
}
