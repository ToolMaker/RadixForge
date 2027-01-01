// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class RadixForgeCaseInsensitiveQueryBenchmarks
{
    private RadixIndex<string, string> _index = null!;
    private string[] _exactHits = null!;
    private string[] _selectivePrefixes = null!;

    [GlobalSetup]
    public void Setup()
    {
        var entries = BenchmarkData.CreateUniqueEntries(50_000)
            .Select(static (entry, index) => new KeyValuePair<string, string>(
                ApplyMixedCase(entry.Key, index),
                entry.Value))
            .ToArray();

        _index = RadixForgeBenchmarkFactory.Create(StringComparison.OrdinalIgnoreCase);
        _index.AddRange(entries);
        _index.Compact();

        _exactHits = Enumerable.Range(0, 1_000)
            .Select(id => entries[(id * 7_919) % entries.Length].Key.ToUpperInvariant())
            .ToArray();
        _selectivePrefixes = Enumerable.Range(0, 100)
            .Select(static id => $"CUSTOMER-{id:D3}-")
            .ToArray();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _index.Dispose();
    }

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

    private static string ApplyMixedCase(string value, int seed)
    {
        var characters = value.ToCharArray();
        for (var index = 0; index < characters.Length; index++)
        {
            if (!char.IsLetter(characters[index]))
            {
                continue;
            }

            characters[index] = ((index + seed) & 1) == 0
                ? char.ToUpperInvariant(characters[index])
                : char.ToLowerInvariant(characters[index]);
        }

        return new string(characters);
    }
}
