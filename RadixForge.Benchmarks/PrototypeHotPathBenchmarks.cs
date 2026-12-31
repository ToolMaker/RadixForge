// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge.Benchmarks.Prototypes;
using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[DisassemblyDiagnoser(
    maxDepth: 4,
    printSource: true,
    exportCombinedDisassemblyReport: true)]
public class PrototypeHotPathBenchmarks
{
    private AdaptiveByteRadixIndex _byteRadix = null!;
    private PathCompressedCharIndex _charRadix = null!;
    private byte[] _encodedQuery = null!;
    private PatriciaByteIndex _patricia = null!;
    private string _query = null!;

    [GlobalSetup]
    public void Setup()
    {
        var keys = BenchmarkData.CreateUniqueEntries(50_000)
            .Select(static entry => entry.Key)
            .ToArray();

        _byteRadix = new AdaptiveByteRadixIndex();
        _charRadix = new PathCompressedCharIndex();
        _patricia = new PatriciaByteIndex();
        for (var id = 0; id < keys.Length; id++)
        {
            var encoded = PrototypeKeyCodecs.EncodeUtf8(keys[id]);
            _byteRadix.Set(encoded, id + 1);
            _charRadix.Set(keys[id], id + 1);
            _patricia.Set(encoded, id + 1);
        }

        _query = keys[31_337];
        _encodedQuery = PrototypeKeyCodecs.EncodeUtf8(_query);
    }

    [Benchmark]
    public bool Exact_ByteRadix()
        => _byteRadix.TryGetValue(_encodedQuery, out _);

    [Benchmark]
    public bool Exact_CharRadix()
        => _charRadix.TryGetValue(_query, out _);

    [Benchmark]
    public bool Exact_Patricia()
        => _patricia.TryGetValue(_encodedQuery, out _);
}
