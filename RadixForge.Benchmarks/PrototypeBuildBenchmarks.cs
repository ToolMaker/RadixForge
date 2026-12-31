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
public class PrototypeBuildBenchmarks
{
    private byte[][] _utf16Keys = null!;
    private byte[][] _utf8Keys = null!;
    private string[] _keys = null!;

    [GlobalSetup]
    public void Setup()
    {
        _keys = BenchmarkData.CreateUniqueEntries(50_000)
            .Select(static entry => entry.Key)
            .ToArray();
        _utf8Keys = _keys.Select(PrototypeKeyCodecs.EncodeUtf8).ToArray();
        _utf16Keys = _keys.Select(PrototypeKeyCodecs.EncodeUtf16BigEndian).ToArray();
    }

    [Benchmark(Baseline = true)]
    public int Build_RadixForge()
    {
        using var index = new RadixIndex<string, int>(
            RadixKeyCodecs.Utf16Ordinal,
            new RadixIndexOptions
            {
                MutationMode = RadixIndexMutationMode.Direct
            });
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Add(_keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_PathCompressedChar()
    {
        var index = new PathCompressedCharIndex();
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Set(_keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_ByteRadixUtf8_Core()
    {
        var index = new AdaptiveByteRadixIndex();
        for (var id = 0; id < _utf8Keys.Length; id++)
        {
            index.Set(_utf8Keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_ByteRadixUtf8_EndToEnd()
    {
        var index = new Utf8AdaptiveRadixStringIndex();
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Set(_keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_ByteRadixUtf16_Core()
    {
        var index = new AdaptiveByteRadixIndex();
        for (var id = 0; id < _utf16Keys.Length; id++)
        {
            index.Set(_utf16Keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_ByteRadixUtf16_EndToEnd()
    {
        var index = new Utf16AdaptiveRadixStringIndex();
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Set(_keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_PatriciaUtf8_Core()
    {
        var index = new PatriciaByteIndex();
        for (var id = 0; id < _utf8Keys.Length; id++)
        {
            index.Set(_utf8Keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_PatriciaUtf8_EndToEnd()
    {
        var index = new Utf8PatriciaStringIndex();
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Set(_keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_PrefixLookup()
    {
        var index = new PrefixLookup<int>(caseSensitive: true);
        for (var id = 0; id < _keys.Length; id++)
        {
            index[_keys[id]] = id + 1;
        }

        return _keys.Length;
    }

    [Benchmark]
    public int Build_KTrie()
    {
        var index = new TrieDictionary<int>();
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Add(_keys[id], id + 1);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_Dictionary()
    {
        var index = new Dictionary<string, int>(_keys.Length, StringComparer.Ordinal);
        for (var id = 0; id < _keys.Length; id++)
        {
            index.Add(_keys[id], id + 1);
        }

        return index.Count;
    }
}
