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

        _radixForge = CompetitiveIndexHelpers.BuildDirect(_list, Comparison);
        _kTrie = CompetitiveIndexHelpers.BuildKTrie(_list, Comparison);
        _prefixLookup = CompetitiveIndexHelpers.BuildPrefixLookup(_list, Comparison);
        _dictionary = CompetitiveIndexHelpers.BuildDictionary(_list, Comparison);

        _sorted = _list
            .OrderBy(static entry => entry.Key, _stringComparer)
            .ToArray();

        _exactHits = Enumerable.Range(0, 1_000)
            .Select(id => CompetitiveIndexHelpers.PrepareQuery(
                new string(_list[(id * 7_919) % _list.Length].Key.AsSpan()),
                Comparison))
            .ToArray();
        _selectivePrefixes = Enumerable.Range(0, 100)
            .Select(id => CompetitiveIndexHelpers.PrepareQuery(
                $"customer-{id:D3}-",
                Comparison))
            .ToArray();
        _broadPrefix = [CompetitiveIndexHelpers.PrepareQuery("customer-0", Comparison)];
    }

    // The timed methods consume every path. Independently check the complete
    // contents, including duplicate multiplicity, before publishing scores.
    internal void ValidateResults()
    {
        foreach (var entry in _list)
        {
            var key = CompetitiveIndexHelpers.PrepareQuery(new string(entry.Key.AsSpan()), Comparison);
            if (!_radixForge.EnumerateExact(key).SequenceEqual([entry.Value], StringComparer.Ordinal)
                || _kTrie[key] != entry.Value || _prefixLookup[key] != entry.Value
                || _dictionary[key] != entry.Value)
            {
                throw new InvalidOperationException($"Exact retrieval failed at {entry.Key} ({Comparison}).");
            }
        }

        foreach (var prefix in _selectivePrefixes.Concat(_broadPrefix))
        {
            var expected = _list.Where(entry => entry.Key.StartsWith(prefix, Comparison))
                .Select(entry => entry.Value).Order(StringComparer.Ordinal).ToArray();
            if (expected.Length != (prefix == _broadPrefix[0] ? 5_000 : 50))
            {
                throw new InvalidOperationException($"Wrong fixture cardinality at {prefix}.");
            }

            var paths = new List<string>();
            foreach (var path in _prefixLookup.SearchValues(prefix))
            {
                paths.Add(path);
            }

            Check("PrefixLookup", paths);
            Check("KTrie", _kTrie.EnumerateByPrefix(prefix).Select(entry => entry.Value));
            Check("RadixForge", _radixForge.EnumerateByPrefix(prefix));

            void Check(string name, IEnumerable<string> actual)
            {
                if (!expected.SequenceEqual(actual.Order(StringComparer.Ordinal), StringComparer.Ordinal))
                {
                    throw new InvalidOperationException($"{name} returned different paths for {prefix} ({Comparison}).");
                }
            }
        }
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
            foreach (var value in _radixForge.EnumerateExact(key))
            {
                checksum += Consume(value);
            }
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_KTrie()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            checksum += Consume(_kTrie[key]);
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_PrefixLookup()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            checksum += Consume(_prefixLookup[key]!);
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_Dictionary()
    {
        var checksum = 0;
        foreach (var key in _exactHits)
        {
            checksum += Consume(_dictionary[key]);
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
                    ? Consume(_sorted[index].Value)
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

    // Consume two varying digits from the common "storage/NNNNNNNN.idb"
    // payload. The full, untimed comparison catches equal-length substitutions.
    private static int Consume(string path) => (path[^6] << 8) + path[^5];

    private int EnumerateRadixForgePrefixes(IEnumerable<string> prefixes)
    {
        var checksum = 0;
        foreach (var prefix in prefixes)
        {
            foreach (var value in _radixForge.EnumerateByPrefix(prefix))
            {
                checksum += Consume(value);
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
                checksum += Consume(entry.Value);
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
                checksum += Consume(value);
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
                checksum += Consume(_sorted[index].Value);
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
                    checksum += Consume(entry.Value);
                }
            }
        }

        return checksum;
    }

}
