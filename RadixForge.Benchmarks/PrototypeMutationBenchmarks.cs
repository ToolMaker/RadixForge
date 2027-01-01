// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge.Benchmarks.Prototypes;
using BenchmarkDotNet.Attributes;
using KTrie;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class PrototypeMutationBenchmarks
{
    private AdaptiveByteRadixIndex _byteUtf16 = null!;
    private AdaptiveByteRadixIndex _byteUtf8 = null!;
    private RadixIndex<string, int>? _radixForge;
    private PathCompressedCharIndex _charRadix = null!;
    private Dictionary<string, int> _dictionary = null!;
    private string[] _initialKeys = null!;
    private byte[][] _initialUtf16 = null!;
    private byte[][] _initialUtf8 = null!;
    private TrieDictionary<int> _kTrie = null!;
    private PatriciaByteIndex _patricia = null!;
    private string[] _replacementKeys = null!;
    private byte[][] _replacementUtf16 = null!;
    private byte[][] _replacementUtf8 = null!;
    private Utf16AdaptiveRadixStringIndex _utf16Facade = null!;
    private Utf8AdaptiveRadixStringIndex _utf8Facade = null!;

    [GlobalSetup]
    public void SetupData()
    {
        _initialKeys = BenchmarkData.CreateUniqueEntries(50_000)
            .Select(static entry => entry.Key)
            .ToArray();
        _replacementKeys = BenchmarkData.CreateReplacementEntries(
                _initialKeys.Select(static (key, id) => new KeyValuePair<string, string>(key, id.ToString())).ToArray())
            .Select(static entry => entry.Key)
            .ToArray();
        _initialUtf8 = _initialKeys.Select(PrototypeKeyCodecs.EncodeUtf8).ToArray();
        _initialUtf16 = _initialKeys.Select(PrototypeKeyCodecs.EncodeUtf16BigEndian).ToArray();
        _replacementUtf8 = _replacementKeys.Select(PrototypeKeyCodecs.EncodeUtf8).ToArray();
        _replacementUtf16 = _replacementKeys.Select(PrototypeKeyCodecs.EncodeUtf16BigEndian).ToArray();
    }

    [IterationSetup]
    public void SetupIteration()
    {
        _radixForge?.Dispose();
        _radixForge = new RadixIndex<string, int>(
            RadixKeyCodecs.Utf16Ordinal,
            new RadixIndexOptions
            {
                MutationMode = RadixIndexMutationMode.Direct
            });
        _charRadix = new PathCompressedCharIndex();
        _byteUtf8 = new AdaptiveByteRadixIndex();
        _byteUtf16 = new AdaptiveByteRadixIndex();
        _patricia = new PatriciaByteIndex();
        _utf8Facade = new Utf8AdaptiveRadixStringIndex(_byteUtf8);
        _utf16Facade = new Utf16AdaptiveRadixStringIndex(_byteUtf16);
        _kTrie = new TrieDictionary<int>();
        _dictionary = new Dictionary<string, int>(_initialKeys.Length, StringComparer.Ordinal);

        for (var id = 0; id < _initialKeys.Length; id++)
        {
            var value = id + 1;
            _radixForge.Add(_initialKeys[id], value);
            _charRadix.Set(_initialKeys[id], value);
            _byteUtf8.Set(_initialUtf8[id], value);
            _byteUtf16.Set(_initialUtf16[id], value);
            _patricia.Set(_initialUtf8[id], value);
            _kTrie.Add(_initialKeys[id], value);
            _dictionary.Add(_initialKeys[id], value);
        }
    }

    [GlobalCleanup]
    public void Cleanup()
        => _radixForge?.Dispose();

    internal void ValidateRadixReplacement()
        => ValidateReplacement(key => _radixForge!.FindExact<List<int>>(key).SingleOrDefault());

    internal void ValidateKTrieReplacement()
        => ValidateReplacement(key => _kTrie.TryGetValue(key, out var value) ? value : 0);

    internal void ValidateDictionaryReplacement()
        => ValidateReplacement(key => _dictionary.GetValueOrDefault(key));

    private void ValidateReplacement(Func<string, int> getValue)
    {
        for (var id = 0; id < _initialKeys.Length; id++)
        {
            var replaced = id < 5000;
            if ((replaced && getValue(_initialKeys[id]) != 0)
                || getValue(replaced ? _replacementKeys[id] : _initialKeys[id]) != id + 1)
            {
                throw new InvalidOperationException($"Replacement results differ at ID {id}.");
            }
        }
    }

    [Benchmark(Baseline = true)]
    public int Replace5000_RadixForge()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _radixForge!.Remove(_initialKeys[id], id + 1);
            _radixForge.Add(_replacementKeys[id], id + 1);
        }

        return _radixForge!.Count;
    }

    [Benchmark]
    public int Replace5000_PathCompressedChar()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _charRadix.Remove(_initialKeys[id]);
            _charRadix.Set(_replacementKeys[id], id + 1);
        }

        return _charRadix.Count;
    }

    [Benchmark]
    public int Replace5000_ByteRadixUtf8_Core()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _byteUtf8.Remove(_initialUtf8[id]);
            _byteUtf8.Set(_replacementUtf8[id], id + 1);
        }

        return _byteUtf8.Count;
    }

    [Benchmark]
    public int Replace5000_ByteRadixUtf8_EndToEnd()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _utf8Facade.Remove(_initialKeys[id]);
            _utf8Facade.Set(_replacementKeys[id], id + 1);
        }

        return _utf8Facade.Count;
    }

    [Benchmark]
    public int Replace5000_ByteRadixUtf16_Core()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _byteUtf16.Remove(_initialUtf16[id]);
            _byteUtf16.Set(_replacementUtf16[id], id + 1);
        }

        return _byteUtf16.Count;
    }

    [Benchmark]
    public int Replace5000_ByteRadixUtf16_EndToEnd()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _utf16Facade.Remove(_initialKeys[id]);
            _utf16Facade.Set(_replacementKeys[id], id + 1);
        }

        return _utf16Facade.Count;
    }

    [Benchmark]
    public int Replace5000_PatriciaUtf8_Core()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _patricia.Remove(_initialUtf8[id]);
            _patricia.Set(_replacementUtf8[id], id + 1);
        }

        return _patricia.Count;
    }

    [Benchmark]
    public int Replace5000_KTrie()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _kTrie.Remove(_initialKeys[id]);
            _kTrie.Add(_replacementKeys[id], id + 1);
        }

        return _kTrie.Count;
    }

    [Benchmark]
    public int Replace5000_Dictionary()
    {
        for (var id = 0; id < 5_000; id++)
        {
            _dictionary.Remove(_initialKeys[id]);
            _dictionary.Add(_replacementKeys[id], id + 1);
        }

        return _dictionary.Count;
    }
}
