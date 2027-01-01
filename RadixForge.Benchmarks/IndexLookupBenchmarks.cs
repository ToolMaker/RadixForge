// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class SubstringLookupBenchmarks
{
    private const int Size = 262_145;
    private AdaptiveGramIndex<int> _index = null!;

    [GlobalSetup]
    public void Setup()
    {
        _index = new AdaptiveGramIndex<int>();
        _index.UpsertRange(Enumerable.Range(0, Size).Select(i =>
        {
            var early = i % 4 == 0 ? "amber" : "green";
            var late = i == Size - 1 ? "cdef" : i % 2 == 0 ? "cde!" : "!def";
            return (i, $"{early} {late} xxx- xxy");
        }));

        for (var i = 0; i < 4095; i++)
        {
            _index.Upsert(Size + i, "temporary");
        }

        for (var i = 0; i < 4095; i++)
        {
            _index.Remove(Size + i);
        }

        if (_index.PendingMutationCount != 0 || !_index.FindContaining<List<int>>("amber", 1).SequenceEqual([0])
            || !_index.FindContaining<List<int>>("cdef").SequenceEqual([Size - 1]) || _index.AnyContaining("xxxy")
            || _index.CountContaining("zzq") != 0)
        {
            throw new InvalidOperationException("The substring benchmark data did not match the required cases.");
        }
    }

    [Benchmark]
    public bool FirstMatch() => _index.AnyContaining("amber");

    [Benchmark]
    public bool LastMatch() => _index.AnyContaining("cdef");

    [Benchmark]
    public bool NoVerifiedMatch() => _index.AnyContaining("xxxy");

    [Benchmark]
    public int AbsentAfterDrain() => _index.CountContaining("zzq");

    [GlobalCleanup]
    public void Cleanup() => _index.Dispose();
}

[MemoryDiagnoser]
public class OrdinalIgnoreCaseLookupBenchmarks
{
    private const int Size = 16_384;
    private RadixIndex<string, int> _index = null!;
    private string[] _keys = null!;

    [Params(false, true)]
    public bool Multilingual { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _index = new RadixIndex<string, int>(RadixKeyCodecs.Utf16OrdinalIgnoreCase);
        _keys = new string[Size];
        string[] prefixes = Multilingual ? ["東京", "Häuser", "σιγμα"] : ["ab", "Houses", "sigma"];
        for (var i = 0; i < Size; i++)
        {
            _keys[i] = $"{prefixes[i % prefixes.Length]}/{i:D8}";
            _index.Add(_keys[i], i);
        }

        new Random(7051).Shuffle(_keys);
        if (CountRotatingKeys() != Size)
        {
            throw new InvalidOperationException("An expected key was absent.");
        }
    }

    [Benchmark(OperationsPerInvoke = Size)]
    public int CountRotatingKeys()
    {
        var count = 0;
        foreach (var key in _keys)
        {
            count += _index.CountExact(key);
        }

        return count;
    }

    [GlobalCleanup]
    public void Cleanup() => _index.Dispose();
}
