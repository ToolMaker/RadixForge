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
public class CompetitiveReadBenchmarks
{
    private RadixIndex<string, string> _radixForge = null!;
    private string[] _broadPrefix = null!;
    private Dictionary<string, string> _dictionary = null!;
    private string[] _exactHits = null!;
    private TrieDictionary<string> _kTrie = null!;
    private KeyValuePair<string, string>[] _list = null!;
    private PrefixLookup<string> _prefixLookup = null!;
    private string[] _selectivePrefixes = null!;
    private KeyValuePair<string, string>[] _sorted = null!;
    private StringComparer _stringComparer = null!;

    [Params(StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase)]
    public StringComparison Comparison { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var source = BenchmarkData.CreateUniqueEntries(50_000);
        _list = CompetitiveIndexHelpers.PrepareEntries(source, Comparison);
        _stringComparer = Comparison == StringComparison.Ordinal
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;

        _radixForge = RadixForgeBenchmarkFactory.Create(Comparison);
        _radixForge.AddRange(_list);
        _radixForge.Compact();

        _kTrie = CompetitiveIndexHelpers.CreateKTrie(Comparison);
        _prefixLookup = CompetitiveIndexHelpers.CreatePrefixLookup(Comparison);
        _dictionary = new Dictionary<string, string>(_list.Length, _stringComparer);
        foreach (var entry in _list)
        {
            _kTrie.Add(entry.Key, entry.Value);
            _prefixLookup[entry.Key] = entry.Value;
            _dictionary.Add(entry.Key, entry.Value);
        }

        _sorted = _list
            .OrderBy(static entry => entry.Key, _stringComparer)
            .ToArray();

        _exactHits = Enumerable.Range(0, 1_000)
            .Select(id => CompetitiveIndexHelpers.PrepareQuery(
                _list[(id * 7_919) % _list.Length].Key,
                Comparison))
            .ToArray();
        _selectivePrefixes = Enumerable.Range(0, 100)
            .Select(id => CompetitiveIndexHelpers.PrepareQuery(
                $"customer-{id:D3}-",
                Comparison))
            .ToArray();
        _broadPrefix = [CompetitiveIndexHelpers.PrepareQuery("customer-0", Comparison)];
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _radixForge.Dispose();
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_RadixForge()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            checksum += _radixForge.CountExact(key);
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_KTrie()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            checksum += _kTrie.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_PrefixLookup()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            checksum += _prefixLookup[key] is null ? 0 : 1;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_Dictionary()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            checksum += _dictionary.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_SortedArray()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            var index = CompetitiveIndexHelpers.LowerBound(_sorted, key, _stringComparer);
            checksum += index < _sorted.Length
                && _stringComparer.Equals(_sorted[index].Key, key)
                    ? 1
                    : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 100)]
    public int Prefix50_RadixForge()
        => EnumerateRadixForgePrefixes(_selectivePrefixes);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Prefix50_KTrie()
        => EnumerateKTriePrefixes(_selectivePrefixes);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Prefix50_PrefixLookup()
        => EnumeratePrefixLookupPrefixes(_selectivePrefixes);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Prefix50_SortedArray()
        => EnumerateSortedPrefixes(_selectivePrefixes);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Prefix50_ListScan()
        => ScanPrefixes(_selectivePrefixes);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Prefix50CountOnly_RadixForge()
    {
        var checksum = 0;
        foreach (var prefix in _selectivePrefixes)
        {
            checksum += _radixForge.CountByPrefix(prefix);
        }

        return checksum;
    }

    [Benchmark]
    public int Prefix5000_RadixForge()
        => EnumerateRadixForgePrefixes(_broadPrefix);

    [Benchmark]
    public int Prefix5000_KTrie()
        => EnumerateKTriePrefixes(_broadPrefix);

    [Benchmark]
    public int Prefix5000_PrefixLookup()
        => EnumeratePrefixLookupPrefixes(_broadPrefix);

    [Benchmark]
    public int Prefix5000_SortedArray()
        => EnumerateSortedPrefixes(_broadPrefix);

    [Benchmark]
    public int Prefix5000_ListScan()
        => ScanPrefixes(_broadPrefix);

    private int EnumerateRadixForgePrefixes(IEnumerable<string> prefixes)
    {
        var checksum = 0;
        foreach (var prefix in prefixes)
        {
            foreach (var value in _radixForge.EnumerateByPrefix(prefix))
            {
                checksum += value.Length;
            }
        }

        return checksum;
    }

    private int EnumerateKTriePrefixes(IEnumerable<string> prefixes)
    {
        var checksum = 0;
        foreach (var prefix in prefixes)
        {
            foreach (var entry in _kTrie.EnumerateByPrefix(prefix))
            {
                checksum += entry.Value.Length;
            }
        }

        return checksum;
    }

    private int EnumeratePrefixLookupPrefixes(IEnumerable<string> prefixes)
    {
        var checksum = 0;
        foreach (var prefix in prefixes)
        {
            foreach (var value in _prefixLookup.SearchValues(prefix))
            {
                checksum += value.Length;
            }
        }

        return checksum;
    }

    private int EnumerateSortedPrefixes(IEnumerable<string> prefixes)
    {
        var checksum = 0;
        foreach (var prefix in prefixes)
        {
            var index = CompetitiveIndexHelpers.LowerBound(_sorted, prefix, _stringComparer);
            while (index < _sorted.Length
                   && _sorted[index].Key.StartsWith(prefix, Comparison))
            {
                checksum += _sorted[index].Value.Length;
                index++;
            }
        }

        return checksum;
    }

    private int ScanPrefixes(IEnumerable<string> prefixes)
    {
        var checksum = 0;
        foreach (var prefix in prefixes)
        {
            foreach (var entry in _list)
            {
                if (entry.Key.StartsWith(prefix, Comparison))
                {
                    checksum += entry.Value.Length;
                }
            }
        }

        return checksum;
    }

}
