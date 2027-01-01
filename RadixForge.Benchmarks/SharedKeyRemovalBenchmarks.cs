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
public class SharedKeyRemovalBenchmarks
{
    private KeyValuePair<string, string>[] _entries = null!;
    private string[] _removals = null!;
    private RadixIndex<string, string> _index = null!;

    [Params(RadixIndexMutationMode.Direct, RadixIndexMutationMode.Buffered)]
    public RadixIndexMutationMode Mode { get; set; }

    [Params("Newest", "Oldest", "Random")]
    public string Order { get; set; } = null!;

    [GlobalSetup]
    public void Setup()
    {
        _entries = BenchmarkData.CreateHighFanInEntries(16_384);
        // Equal contents in distinct instances, as when IDs come from a caller.
        _removals = _entries.Select(pair => new string(pair.Value.AsSpan())).ToArray();
        if (Order == "Newest")
        {
            Array.Reverse(_removals);
        }
        else if (Order == "Random")
        {
            new Random(483921).Shuffle(_removals);
        }
    }

    [IterationSetup]
    public void Reset()
    {
        _index = RadixForgeBenchmarkFactory.Create(mutationMode: Mode, automaticCompactionThreshold: 4096);
        _index.AddRange(_entries);
        _index.Compact();
    }

    [Benchmark]
    public int RemoveAll()
    {
        foreach (var item in _removals)
        {
            if (!_index.Remove("active", item))
            {
                throw new InvalidOperationException("A requested removal failed.");
            }
        }

        // 16,384 is a multiple of the automatic replay threshold. Include all
        // replay work in the timing and reject a run with outstanding writes.
        if (_index.Count != 0 || _index.PendingRemovalCount != 0)
        {
            throw new InvalidOperationException("The drain left pending or visible items.");
        }

        return _removals.Length;
    }

    [IterationCleanup]
    public void Cleanup() => _index.Dispose();
}

[MemoryDiagnoser]
public class SharedKeyReplacementBenchmarks
{
    private string[] _values = null!;
    private string[] _requests = null!;
    private RadixIndex<string, string> _index = null!;
    private readonly int[] _positions = new int[65_536];
    private int _next;

    [GlobalSetup]
    public void Setup()
    {
        var entries = BenchmarkData.CreateHighFanInEntries(16_384);
        _index = RadixForgeBenchmarkFactory.Create(mutationMode: RadixIndexMutationMode.Direct);
        _index.AddRange(entries);
        _values = entries.Select(pair => pair.Value).ToArray();
        _requests = _values.Select(value => new string(value.AsSpan())).ToArray();
        var random = new Random(7131);
        for (var i = 0; i < _positions.Length; i++)
        {
            _positions[i] = random.Next(_values.Length);
        }
    }

    [Benchmark(OperationsPerInvoke = 1024)]
    public int ReplaceRandom()
    {
        for (var i = 0; i < 1024; i++)
        {
            var id = _positions[_next++ & 65_535];
            if (!_index.Remove("active", _requests[id]))
            {
                throw new InvalidOperationException("A requested replacement failed.");
            }

            _index.Add("active", _values[id]);
        }

        return _index.Count;
    }

    [GlobalCleanup]
    public void Cleanup() => _index.Dispose();
}
