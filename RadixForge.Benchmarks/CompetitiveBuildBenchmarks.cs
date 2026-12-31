// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;
using KTrie;
using TrieHard.PrefixLookup;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class CompetitiveBuildBenchmarks
{
    private KeyValuePair<string, string>[] _entries = null!;

    [Params(StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase)]
    public StringComparison Comparison { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _entries = CompetitiveIndexHelpers.PrepareEntries(
            BenchmarkData.CreateUniqueEntries(50_000),
            Comparison);
    }

    [Benchmark]
    public int Build_RadixForgeBuffered()
    {
        using var index = RadixForgeBenchmarkFactory.Create(Comparison);
        index.AddRange(_entries);
        index.Compact();
        return index.Count;
    }

    [Benchmark]
    public int Build_RadixForgeDirect()
    {
        using var index = RadixForgeBenchmarkFactory.Create(
            Comparison,
            RadixIndexMutationMode.Direct);
        index.AddRange(_entries);
        return index.Count;
    }

    [Benchmark]
    public int Build_KTrie()
    {
        TrieDictionary<string> index = CompetitiveIndexHelpers.CreateKTrie(Comparison);
        foreach (var entry in _entries)
        {
            index.Add(entry.Key, entry.Value);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_PrefixLookup()
    {
        PrefixLookup<string> index = CompetitiveIndexHelpers.CreatePrefixLookup(Comparison);
        foreach (var entry in _entries)
        {
            index[entry.Key] = entry.Value;
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_Dictionary()
    {
        var comparer = Comparison == StringComparison.Ordinal
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var index = new Dictionary<string, string>(_entries.Length, comparer);
        foreach (var entry in _entries)
        {
            index.Add(entry.Key, entry.Value);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_SortedArray()
    {
        var comparer = Comparison == StringComparison.Ordinal
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var index = _entries.OrderBy(static entry => entry.Key, comparer).ToArray();
        return index.Length;
    }
}
