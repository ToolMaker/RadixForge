// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[CategoriesColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class AdaptiveGramIndexBenchmarks
{
    private AdaptiveGramIndex<int> _index = null!;
    private string[] _values = null!;

    [GlobalSetup]
    public void Setup()
    {
        _values = AdaptiveGramBenchmarkData.CreateValues(100_000);
        _index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });
        _index.UpsertRange(_values.Select(static (text, id) =>
            new KeyValuePair<int, string>(id, text)));
        _index.Compact();
    }

    [GlobalCleanup]
    public void Cleanup() => _index.Dispose();

    [Benchmark]
    [BenchmarkCategory("Rare")]
    public int AdaptiveRare() => _index.CountContaining(AdaptiveGramBenchmarkData.RareNeedle);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Rare")]
    public int ScanRare() => Scan(AdaptiveGramBenchmarkData.RareNeedle);

    [Benchmark]
    [BenchmarkCategory("OnePercent")]
    public int AdaptiveOnePercent() =>
        _index.CountContaining(AdaptiveGramBenchmarkData.OnePercentNeedle);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("OnePercent")]
    public int ScanOnePercent() => Scan(AdaptiveGramBenchmarkData.OnePercentNeedle);

    [Benchmark]
    [BenchmarkCategory("NinePercent")]
    public int AdaptiveNinePercent() =>
        _index.CountContaining(AdaptiveGramBenchmarkData.NinePercentNeedle);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("NinePercent")]
    public int ScanNinePercent() => Scan(AdaptiveGramBenchmarkData.NinePercentNeedle);

    [Benchmark]
    [BenchmarkCategory("Broad")]
    public int AdaptiveBroadFallback() =>
        _index.CountContaining(AdaptiveGramBenchmarkData.BroadNeedle);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Broad")]
    public int ScanBroad() => Scan(AdaptiveGramBenchmarkData.BroadNeedle);

    [Benchmark]
    [BenchmarkCategory("TwoCharacter")]
    public int AdaptiveTwoCharacterFallback() =>
        _index.CountContaining(AdaptiveGramBenchmarkData.TwoCharacterNeedle);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("TwoCharacter")]
    public int ScanTwoCharacter() => Scan(AdaptiveGramBenchmarkData.TwoCharacterNeedle);

    private int Scan(string substring)
    {
        var count = 0;
        foreach (var value in _values)
        {
            if (value.Contains(substring, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }
}
