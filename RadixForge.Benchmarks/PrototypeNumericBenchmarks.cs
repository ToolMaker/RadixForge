// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge.Benchmarks.Prototypes;
using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class PrototypeNumericReadBenchmarks
{
    private AdaptiveByteRadixIndex _byteRadix = null!;
    private Dictionary<int, int> _dictionary = null!;
    private byte[][] _encodedKeys = null!;
    private byte[][] _exactEncoded = null!;
    private int[] _exactKeys = null!;
    private PatriciaByteIndex _patricia = null!;
    private byte[] _prefixes = null!;
    private KeyValuePair<int, int>[] _sorted = null!;

    [GlobalSetup]
    public void Setup()
    {
        var values = new HashSet<int>();
        var random = new Random(41_771);
        while (values.Count < 50_000)
        {
            values.Add(random.Next(int.MinValue, int.MaxValue));
        }

        var keys = values.ToArray();
        _encodedKeys = keys.Select(PrototypeKeyCodecs.EncodeInt32).ToArray();
        _byteRadix = new AdaptiveByteRadixIndex();
        _patricia = new PatriciaByteIndex();
        _dictionary = new Dictionary<int, int>(keys.Length);
        for (var index = 0; index < keys.Length; index++)
        {
            var value = index + 1;
            _byteRadix.Set(_encodedKeys[index], value);
            _patricia.Set(_encodedKeys[index], value);
            _dictionary.Add(keys[index], value);
        }

        _sorted = _dictionary.OrderBy(static entry => entry.Key).ToArray();
        _exactKeys = Enumerable.Range(0, 1_000)
            .Select(id => keys[(id * 7_919) % keys.Length])
            .ToArray();
        _exactEncoded = _exactKeys.Select(PrototypeKeyCodecs.EncodeInt32).ToArray();
        _prefixes = Enumerable.Range(0, 100)
            .Select(id => _exactEncoded[(id * 37) % _exactEncoded.Length][0])
            .ToArray();
    }

    [Benchmark(OperationsPerInvoke = 1_000, Baseline = true)]
    public int Exact_Dictionary()
    {
        var checksum = 0;
        foreach (var key in _exactKeys)
        {
            checksum += _dictionary.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_ByteRadix()
    {
        var checksum = 0;
        foreach (var key in _exactEncoded)
        {
            checksum += _byteRadix.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 1_000)]
    public int Exact_Patricia()
    {
        var checksum = 0;
        foreach (var key in _exactEncoded)
        {
            checksum += _patricia.TryGetValue(key, out _) ? 1 : 0;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = 100)]
    public long HighByteRange_ByteRadix()
    {
        var sum = 0L;
        foreach (var prefix in _prefixes)
        {
            sum += _byteRadix.SumByPrefix([prefix]);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = 100)]
    public long HighByteRange_Patricia()
    {
        var sum = 0L;
        foreach (var prefix in _prefixes)
        {
            sum += _patricia.SumByPrefix([prefix]);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = 100)]
    public long HighByteRange_SortedArray()
    {
        var sum = 0L;
        foreach (var prefix in _prefixes)
        {
            var normalizedLow = (uint)prefix << 24;
            var low = unchecked((int)(normalizedLow ^ 0x8000_0000U));
            var start = LowerBound(low);
            var end = prefix == byte.MaxValue
                ? _sorted.Length
                : LowerBound(unchecked((int)((((uint)prefix + 1U) << 24) ^ 0x8000_0000U)));
            for (var index = start; index < end; index++)
            {
                sum += _sorted[index].Value;
            }
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = 100)]
    public long HighByteRange_DictionaryScan()
    {
        var sum = 0L;
        foreach (var prefix in _prefixes)
        {
            foreach (var entry in _dictionary)
            {
                var normalized = unchecked((uint)(entry.Key ^ int.MinValue));
                if ((byte)(normalized >> 24) == prefix)
                {
                    sum += entry.Value;
                }
            }
        }

        return sum;
    }

    private int LowerBound(int key)
    {
        var low = 0;
        var high = _sorted.Length;
        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            if (_sorted[middle].Key < key)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}

[MemoryDiagnoser]
public class PrototypeNumericBuildBenchmarks
{
    private byte[][] _encodedKeys = null!;
    private int[] _keys = null!;

    [GlobalSetup]
    public void Setup()
    {
        var values = new HashSet<int>();
        var random = new Random(41_771);
        while (values.Count < 50_000)
        {
            values.Add(random.Next(int.MinValue, int.MaxValue));
        }

        _keys = values.ToArray();
        _encodedKeys = _keys.Select(PrototypeKeyCodecs.EncodeInt32).ToArray();
    }

    [Benchmark(Baseline = true)]
    public int Build_Dictionary()
    {
        var index = new Dictionary<int, int>(_keys.Length);
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Add(_keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_ByteRadix()
    {
        var index = new AdaptiveByteRadixIndex();
        for (var id = 0; id < _encodedKeys.Length; id++)
        {
            index.Set(_encodedKeys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_Patricia()
    {
        var index = new PatriciaByteIndex();
        for (var id = 0; id < _encodedKeys.Length; id++)
        {
            index.Set(_encodedKeys[id], id + 1);
        }

        return index.Count;
    }
}
