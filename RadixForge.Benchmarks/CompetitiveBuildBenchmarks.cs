// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class CompetitiveBuildBenchmarks
{
    private RadixIndex<string, string>? _direct;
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

    [IterationCleanup]
    public void Cleanup()
    {
        _direct?.Dispose();
        _direct = null;
    }

    [Benchmark]
    public int Build_RadixForgeDirect()
    {
        _direct = CompetitiveIndexHelpers.BuildDirect(_entries, Comparison);
        return _direct.Count;
    }

    [Benchmark]
    public int Build_KTrie() => CompetitiveIndexHelpers.BuildKTrie(_entries, Comparison).Count;

    [Benchmark]
    public int Build_PrefixLookup() => CompetitiveIndexHelpers.BuildPrefixLookup(_entries, Comparison).Count;

    [Benchmark]
    public int Build_Dictionary() => CompetitiveIndexHelpers.BuildDictionary(_entries, Comparison).Count;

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
