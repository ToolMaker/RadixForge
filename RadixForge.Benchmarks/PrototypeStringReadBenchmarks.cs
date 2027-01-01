// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge.Benchmarks.Prototypes;
using BenchmarkDotNet.Attributes;
using KTrie;
using TrieHard.PrefixLookup;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class PrototypeStringReadBenchmarks
{
    private AdaptiveByteRadixIndex _byteUtf16 = null!;
    private AdaptiveByteRadixIndex _byteUtf8 = null!;
    private RadixIndex<string, int> _radixForge = null!;
    private PathCompressedCharIndex _charRadix = null!;
    private Dictionary<string, int> _dictionary = null!;
    private string[] _exactStrings = null!;
    private byte[][] _exactUtf16 = null!;
    private byte[][] _exactUtf8 = null!;
    private TrieDictionary<int> _kTrie = null!;
    private PatriciaByteIndex _patricia = null!;
    private PrefixLookup<int> _prefixLookup = null!;
    private Action<int> _radixVisitor = null!;
    private long _radixVisitorSum;
    private string[] _selectivePrefixStrings = null!;
    private byte[][] _selectivePrefixUtf16 = null!;
    private byte[][] _selectivePrefixUtf8 = null!;
    private string _broadPrefixString = null!;
    private byte[] _broadPrefixUtf16 = null!;
    private byte[] _broadPrefixUtf8 = null!;
    private Utf16AdaptiveRadixStringIndex _utf16Facade = null!;
    private Utf8AdaptiveRadixStringIndex _utf8Facade = null!;
    private Utf8PatriciaStringIndex _patriciaFacade = null!;

    [GlobalSetup]
    public void Setup()
    {
        var source = BenchmarkData.CreateUniqueEntries(50_000);
        var entries = source
            .Select(static (entry, index) => new KeyValuePair<string, int>(entry.Key, index + 1))
            .ToArray();

        _radixForge = new RadixIndex<string, int>(
            RadixKeyCodecs.Utf16Ordinal,
            new RadixIndexOptions
            {
                MutationMode = RadixIndexMutationMode.Direct
            });
        _radixVisitor = value => _radixVisitorSum += value;
        _charRadix = new PathCompressedCharIndex();
        _byteUtf8 = new AdaptiveByteRadixIndex();
        _byteUtf16 = new AdaptiveByteRadixIndex();
        _patricia = new PatriciaByteIndex();
        _utf8Facade = new Utf8AdaptiveRadixStringIndex(_byteUtf8);
        _utf16Facade = new Utf16AdaptiveRadixStringIndex(_byteUtf16);
        _patriciaFacade = new Utf8PatriciaStringIndex(_patricia);
        _prefixLookup = new PrefixLookup<int>(caseSensitive: true);
        _kTrie = new TrieDictionary<int>();
        _dictionary = new Dictionary<string, int>(entries.Length, StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            var utf8 = PrototypeKeyCodecs.EncodeUtf8(entry.Key);
            var utf16 = PrototypeKeyCodecs.EncodeUtf16BigEndian(entry.Key);
            _radixForge.Add(entry.Key, entry.Value);
            _charRadix.Set(entry.Key, entry.Value);
            _byteUtf8.Set(utf8, entry.Value);
            _byteUtf16.Set(utf16, entry.Value);
            _patricia.Set(utf8, entry.Value);
            _prefixLookup[entry.Key] = entry.Value;
            _kTrie.Add(entry.Key, entry.Value);
            _dictionary.Add(entry.Key, entry.Value);
        }

        _exactStrings = Enumerable.Range(0, 1_000)
            .Select(id => entries[(id * 7_919) % entries.Length].Key)
            .ToArray();
        _exactUtf8 = _exactStrings.Select(PrototypeKeyCodecs.EncodeUtf8).ToArray();
        _exactUtf16 = _exactStrings.Select(PrototypeKeyCodecs.EncodeUtf16BigEndian).ToArray();

        _selectivePrefixStrings = Enumerable.Range(0, 100)
            .Select(static id => $"customer-{id:D3}-")
            .ToArray();
        _selectivePrefixUtf8 = _selectivePrefixStrings.Select(PrototypeKeyCodecs.EncodeUtf8).ToArray();
        _selectivePrefixUtf16 = _selectivePrefixStrings.Select(PrototypeKeyCodecs.EncodeUtf16BigEndian).ToArray();

        _broadPrefixString = "customer-0";
        _broadPrefixUtf8 = PrototypeKeyCodecs.EncodeUtf8(_broadPrefixString);
        _broadPrefixUtf16 = PrototypeKeyCodecs.EncodeUtf16BigEndian(_broadPrefixString);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _radixForge.Dispose();
    }

    // Used by --validate-prototypes only, outside the timed operations.
    // PrefixLookup's structural Count cannot verify its inserted key count.
    internal void ValidateProductionResults()
    {
        foreach (var (key, expected) in _dictionary)
        {
            if (_prefixLookup[key] != expected || !_kTrie.TryGetValue(key, out var value)
                || value != expected || !_radixForge.FindExact<List<int>>(key).SequenceEqual([expected]))
            {
                throw new InvalidOperationException($"Exact lookup differs for {key}.");
            }
        }

        var narrowZeros = 0;
        var broadZeros = 0;
        foreach (var prefix in _selectivePrefixStrings.Append(_broadPrefixString))
        {
            var expected = _dictionary.Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(entry => entry.Value).Order().ToArray();
            var visited = new List<int>();
            _radixForge.VisitByPrefix(prefix, visited.Add);
            if (expected.Length != (prefix == _broadPrefixString ? 5000 : 50))
            {
                throw new InvalidOperationException($"Unexpected cardinality for {prefix}: {expected.Length}.");
            }

            Check("RadixForge visitor", visited);
            Check("RadixForge iterator", _radixForge.EnumerateByPrefix(prefix));
            var prefixIds = new List<int>();
            foreach (var id in _prefixLookup.SearchValues(prefix))
            {
                prefixIds.Add(id);
            }

            var zeros = prefixIds.Count(id => id == 0);
            if (prefix == _broadPrefixString)
            {
                broadZeros = zeros;
            }
            else
            {
                narrowZeros += zeros;
            }

            // Check the diagnostic separately. Extra default values make this
            // integer workload ineligible for a PrefixLookup prefix score.
            Check("PrefixLookup nonzero diagnostics", prefixIds.Where(id => id != 0));
            Check("KTrie", _kTrie.EnumerateByPrefix(prefix).Select(entry => entry.Value));

            void Check(string name, IEnumerable<int> results)
            {
                var actual = results.Order().ToArray();
                if (!actual.SequenceEqual(expected))
                {
                    throw new InvalidOperationException(
                        $"{name} returned {actual.Length} results for {prefix}, expected {expected.Length}. "
                        + $"First missing ID: {expected.Except(actual).FirstOrDefault()}. "
                        + $"First unexpected ID: {actual.Except(expected).FirstOrDefault()}.");
                }
            }
        }

        Console.WriteLine($"PrefixLookup<int> returned {narrowZeros} zero IDs over 100 narrow prefixes "
            + $"and {broadZeros} over the broad prefix. All stored IDs are positive.");
    }

    [Benchmark(OperationsPerInvoke = 1_000, Baseline = true)]
    public int Exact_RadixForge()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _radixForge.CountExact(key);
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_PathCompressedChar()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _charRadix.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_ByteRadixUtf8_Core()
    {
        var checksum = 0;
        foreach (var key in _exactUtf8)
        {
            checksum += _byteUtf8.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_ByteRadixUtf8_EndToEnd()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _utf8Facade.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_ByteRadixUtf16_Core()
    {
        var checksum = 0;
        foreach (var key in _exactUtf16)
        {
            checksum += _byteUtf16.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_ByteRadixUtf16_EndToEnd()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _utf16Facade.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_PatriciaUtf8_Core()
    {
        var checksum = 0;
        foreach (var key in _exactUtf8)
        {
            checksum += _patricia.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_PatriciaUtf8_EndToEnd()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _patriciaFacade.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_PrefixLookup()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _prefixLookup[key] == 0 ? 0 : 1;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_KTrie()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _kTrie.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_Dictionary()
    {
        var checksum = 0;
        foreach (var key in _exactStrings)
        {
            checksum += _dictionary.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_RadixForgeIterator()
        => SumRadixIterator(_selectivePrefixStrings);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_RadixForgeVisitor()
        => SumRadixVisitor(_selectivePrefixStrings);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_PathCompressedChar()
        => SumChar(_selectivePrefixStrings);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_ByteRadixUtf8_Core()
        => SumByte(_byteUtf8, _selectivePrefixUtf8);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_ByteRadixUtf8_EndToEnd()
        => SumUtf8Facade(_selectivePrefixStrings);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_ByteRadixUtf16_Core()
        => SumByte(_byteUtf16, _selectivePrefixUtf16);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_ByteRadixUtf16_EndToEnd()
        => SumUtf16Facade(_selectivePrefixStrings);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_PatriciaUtf8_Core()
        => SumPatricia(_selectivePrefixUtf8);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Prefix50_KTrie()
        => SumKTrie(_selectivePrefixStrings);

    [Benchmark]
    public long Prefix5000_RadixForgeIterator()
        => SumRadixIterator([_broadPrefixString]);

    [Benchmark]
    public long Prefix5000_RadixForgeVisitor()
        => SumRadixVisitor([_broadPrefixString]);

    [Benchmark]
    public long Prefix5000_PathCompressedChar()
        => _charRadix.SumByPrefix(_broadPrefixString);

    [Benchmark]
    public long Prefix5000_ByteRadixUtf8_Core()
        => _byteUtf8.SumByPrefix(_broadPrefixUtf8);

    [Benchmark]
    public long Prefix5000_ByteRadixUtf8_EndToEnd()
        => _utf8Facade.SumByPrefix(_broadPrefixString);

    [Benchmark]
    public long Prefix5000_ByteRadixUtf16_Core()
        => _byteUtf16.SumByPrefix(_broadPrefixUtf16);

    [Benchmark]
    public long Prefix5000_ByteRadixUtf16_EndToEnd()
        => _utf16Facade.SumByPrefix(_broadPrefixString);

    [Benchmark]
    public long Prefix5000_PatriciaUtf8_Core()
        => _patricia.SumByPrefix(_broadPrefixUtf8);

    [Benchmark]
    public long Prefix5000_KTrie()
        => SumKTrie([_broadPrefixString]);

    private long SumByte(AdaptiveByteRadixIndex index, IEnumerable<byte[]> prefixes)
    {
        var sum = 0L;
        foreach (var prefix in prefixes)
        {
            sum += index.SumByPrefix(prefix);
        }

        return sum;
    }

    private long SumChar(IEnumerable<string> prefixes)
    {
        var sum = 0L;
        foreach (var prefix in prefixes)
        {
            sum += _charRadix.SumByPrefix(prefix);
        }

        return sum;
    }

    private long SumRadixIterator(IEnumerable<string> prefixes)
    {
        var sum = 0L;
        foreach (var prefix in prefixes)
        {
            foreach (var value in _radixForge.EnumerateByPrefix(prefix))
            {
                sum += value;
            }
        }

        return sum;
    }

    private long SumKTrie(IEnumerable<string> prefixes)
    {
        var sum = 0L;
        foreach (var prefix in prefixes)
        {
            foreach (var entry in _kTrie.EnumerateByPrefix(prefix))
            {
                sum += entry.Value;
            }
        }

        return sum;
    }

    private long SumPatricia(IEnumerable<byte[]> prefixes)
    {
        var sum = 0L;
        foreach (var prefix in prefixes)
        {
            sum += _patricia.SumByPrefix(prefix);
        }

        return sum;
    }

    private long SumRadixVisitor(IEnumerable<string> prefixes)
    {
        _radixVisitorSum = 0;
        foreach (var prefix in prefixes)
        {
            _radixForge.VisitByPrefix(prefix, _radixVisitor);
        }

        return _radixVisitorSum;
    }

    private long SumUtf8Facade(IEnumerable<string> prefixes)
    {
        var sum = 0L;
        foreach (var prefix in prefixes)
        {
            sum += _utf8Facade.SumByPrefix(prefix);
        }

        return sum;
    }

    private long SumUtf16Facade(IEnumerable<string> prefixes)
    {
        var sum = 0L;
        foreach (var prefix in prefixes)
        {
            sum += _utf16Facade.SumByPrefix(prefix);
        }

        return sum;
    }
}
