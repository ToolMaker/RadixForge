// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;
using KTrie;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class CompetitiveMutationBenchmarks
{
    private KeyValuePair<string, string>[] _additions = null!;
    private RadixIndex<string, string> _automaticRadixForge = null!;
    private RadixIndex<string, string> _bufferedRadixForge = null!;
    private RadixIndex<string, string> _directRadixForge = null!;
    private Dictionary<string, string> _dictionary = null!;
    private KeyValuePair<string, string>[] _initial = null!;
    private TrieDictionary<string> _kTrie = null!;
    private KeyValuePair<string, string>[] _removals = null!;

    [GlobalSetup]
    public void SetupData()
    {
        _initial = BenchmarkData.CreateUniqueEntries(50_000);
        _removals = Enumerable.Range(0, 5_000)
            .Select(id => _initial[id * 7])
            .ToArray();
        _additions = _removals
            .Select(static (entry, id) => new KeyValuePair<string, string>(
                $"replacement-{id:D8}",
                entry.Value))
            .ToArray();
    }

    [IterationSetup]
    public void ResetIndexes()
    {
        _bufferedRadixForge = RadixForgeBenchmarkFactory.Create();
        _bufferedRadixForge.AddRange(_initial);
        _bufferedRadixForge.Compact();

        _automaticRadixForge = RadixForgeBenchmarkFactory.Create(
            automaticCompactionThreshold: RadixIndexOptions.DefaultAutomaticCompactionThreshold);
        _automaticRadixForge.AddRange(_initial);
        _automaticRadixForge.Compact();

        _directRadixForge = CompetitiveIndexHelpers.BuildDirect(_initial, StringComparison.Ordinal);
        _kTrie = CompetitiveIndexHelpers.BuildKTrie(_initial, StringComparison.Ordinal);
        _dictionary = CompetitiveIndexHelpers.BuildDictionary(_initial, StringComparison.Ordinal);
    }

    [IterationCleanup]
    public void CleanupIndexes()
    {
        _bufferedRadixForge.Dispose();
        _automaticRadixForge.Dispose();
        _directRadixForge.Dispose();
    }

    [Benchmark]
    public int Replace5000_RadixForgeBuffered()
    {
        Replace(_bufferedRadixForge);
        _bufferedRadixForge.Compact();
        return _bufferedRadixForge.Count;
    }

    [Benchmark]
    public int Replace5000_RadixForgeAutomatic()
    {
        Replace(_automaticRadixForge);
        _automaticRadixForge.Compact();
        return _automaticRadixForge.Count;
    }

    [Benchmark]
    public int Replace5000_RadixForgeDirect()
    {
        Replace(_directRadixForge);
        return _directRadixForge.Count;
    }

    [Benchmark]
    public int Replace5000_KTrie()
    {
        for (var index = 0; index < _removals.Length; index++)
        {
            _kTrie.Remove(_removals[index].Key);
            _kTrie.Add(_additions[index].Key, _additions[index].Value);
        }

        return _kTrie.Count;
    }

    [Benchmark]
    public int Replace5000_Dictionary()
    {
        for (var index = 0; index < _removals.Length; index++)
        {
            _dictionary.Remove(_removals[index].Key);
            _dictionary.Add(_additions[index].Key, _additions[index].Value);
        }

        return _dictionary.Count;
    }

    internal void ValidateDirect()
        => ValidateReplacement(key => _directRadixForge.EnumerateExact(key).SingleOrDefault());

    internal void ValidateKTrie()
        => ValidateReplacement(key => _kTrie.TryGetValue(key, out var value) ? value : null);

    internal void ValidateDictionary()
        => ValidateReplacement(_dictionary.GetValueOrDefault);

    private void ValidateReplacement(Func<string, string?> lookup)
    {
        var removed = _removals.Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in _initial)
        {
            var expected = removed.Contains(entry.Key) ? null : entry.Value;
            if (!string.Equals(lookup(entry.Key), expected, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Unexpected value after replacing {entry.Key}.");
            }
        }

        foreach (var entry in _additions)
        {
            if (!string.Equals(lookup(entry.Key), entry.Value, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Missing replacement {entry.Key}.");
            }
        }
    }

    private void Replace(RadixIndex<string, string> index)
    {
        for (var entryIndex = 0; entryIndex < _removals.Length; entryIndex++)
        {
            index.Remove(_removals[entryIndex].Key, _removals[entryIndex].Value);
            index.Add(_additions[entryIndex].Key, _additions[entryIndex].Value);
        }
    }
}
