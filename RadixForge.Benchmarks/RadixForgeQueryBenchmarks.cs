// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class RadixForgeQueryBenchmarks
{
    private RadixIndex<string, string> _index = null!;
    private string _exactHit = null!;
    private string[] _exactHits = null!;
    private string[] _selectivePrefixes = null!;

    [GlobalSetup]
    public void Setup()
    {
        var entries = BenchmarkData.CreateUniqueEntries(50_000);
        _index = RadixForgeBenchmarkFactory.Create();
        _index.AddRange(entries);
        _index.Compact();
        _exactHit = entries[24_321].Key;
        _exactHits = Enumerable.Range(0, 1_000)
            .Select(id => entries[(id * 7_919) % entries.Length].Key)
            .ToArray();
        _selectivePrefixes = Enumerable.Range(0, 100)
            .Select(static id => $"customer-{id:D3}-")
            .ToArray();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _index.Dispose();
    }

    [Benchmark]
    public int ExactHit()
        => _index.FindExact<List<string>>(_exactHit).Count;

    [Benchmark]
    public int ExactMiss()
        => _index.FindExact<List<string>>("missing-00000000").Count;

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int ExactHitBatch1000()
    {
        var count = 0;
        foreach (var exact in _exactHits)
        {
            count += _index.FindExact<List<string>>(exact).Count;
        }

        return count;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int CountExactHitBatch1000()
    {
        var count = 0;
        foreach (var exact in _exactHits)
        {
            count += _index.CountExact(exact);
        }

        return count;
    }

    [Benchmark]
    public int PrefixWith50Results()
        => _index.FindByPrefix<List<string>>("customer-042-").Count;

    [Benchmark(OperationsPerInvoke = 100)]
    public int PrefixWith50ResultsBatch100()
    {
        var count = 0;
        foreach (var prefix in _selectivePrefixes)
        {
            count += _index.FindByPrefix<List<string>>(prefix).Count;
        }

        return count;
    }

    [Benchmark(OperationsPerInvoke = 100)]
    public int CountPrefixWith50ResultsBatch100()
    {
        var count = 0;
        foreach (var prefix in _selectivePrefixes)
        {
            count += _index.CountByPrefix(prefix);
        }

        return count;
    }

    [Benchmark]
    public int PrefixWith5000Results()
        => _index.FindByPrefix<List<string>>("customer-0").Count;

    [Benchmark]
    public int EmptyPrefixWith50000Results()
        => _index.FindByPrefix<List<string>>(string.Empty).Count;

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int CountEmptyPrefixBatch1000()
    {
        var count = 0;
        for (var iteration = 0; iteration < 1_000; iteration++)
        {
            count += _index.CountByPrefix(string.Empty);
        }

        return count;
    }
}
