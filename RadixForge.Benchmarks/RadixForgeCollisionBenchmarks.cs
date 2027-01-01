// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class RadixForgeCollisionQueryBenchmarks
{
    private RadixIndex<string, string> _index = null!;

    [GlobalSetup]
    public void Setup()
    {
        var entries = BenchmarkData.CreateHighFanInEntries(10_000);
        _index = RadixForgeBenchmarkFactory.Create();
        _index.AddRange(entries);
        _index.Compact();

        for (var id = entries.Length - 1; id >= entries.Length / 2; id--)
        {
            _index.Remove(entries[id].Key, entries[id].Value);
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _index.Dispose();
    }

    [Benchmark]
    public int ExactWith5000ReverseOrderedTombstones()
        => _index.FindExact<List<string>>("active").Count;
}

[MemoryDiagnoser]
[InvocationCount(1)]
public class RadixForgeCollisionMutationBenchmarks
{
    private RadixIndex<string, string> _index = null!;
    private KeyValuePair<string, string>[] _entries = null!;

    [GlobalSetup]
    public void SetupData()
    {
        _entries = BenchmarkData.CreateHighFanInEntries(10_000);
    }

    [IterationSetup]
    public void ResetIndex()
    {
        _index = RadixForgeBenchmarkFactory.Create();
        _index.AddRange(_entries);
        _index.Compact();
    }

    [IterationCleanup]
    public void CleanupIndex()
    {
        _index.Dispose();
    }

    [Benchmark]
    public int Remove5000ReverseAndCompact()
    {
        for (var id = _entries.Length - 1; id >= _entries.Length / 2; id--)
        {
            _index.Remove(_entries[id].Key, _entries[id].Value);
        }

        _index.Compact();
        return _index.Count;
    }
}
