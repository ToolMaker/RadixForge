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
public class RadixForgeMutationBenchmarks
{
    private RadixIndex<string, string> _index = null!;
    private KeyValuePair<string, string>[] _initial = null!;
    private KeyValuePair<string, string>[] _additions = null!;
    private KeyValuePair<string, string>[] _removals = null!;

    [GlobalSetup]
    public void SetupData()
    {
        _initial = BenchmarkData.CreateUniqueEntries(50_000);
        _additions = BenchmarkData.CreateUniqueEntries(5_000, prefix: "new-customer");
        _removals = Enumerable.Range(0, 5_000)
            .Select(id => _initial[id * 7])
            .ToArray();
    }

    [IterationSetup]
    public void ResetIndex()
    {
        _index = RadixForgeBenchmarkFactory.Create();
        _index.AddRange(_initial);
        _index.Compact();
    }

    [IterationCleanup]
    public void CleanupIndex()
    {
        _index.Dispose();
    }

    [Benchmark]
    public int Add5000Pending()
    {
        _index.AddRange(_additions);
        return _index.Count;
    }

    [Benchmark]
    public int Add5000AndCompact()
    {
        _index.AddRange(_additions);
        _index.Compact();
        return _index.Count;
    }

    [Benchmark]
    public int Remove5000AndCompact()
    {
        foreach (var entry in _removals)
        {
            _index.Remove(entry.Key, entry.Value);
        }

        _index.Compact();
        return _index.Count;
    }
}
