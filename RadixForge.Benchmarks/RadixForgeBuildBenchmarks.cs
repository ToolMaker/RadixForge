using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class RadixForgeBuildBenchmarks
{
    private KeyValuePair<string, string>[] _entries = null!;

    [Params(10_000, 50_000)]
    public int EntryCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _entries = BenchmarkData.CreateUniqueEntries(EntryCount);
    }

    [Benchmark]
    public int AddRangeAndCompact()
    {
        using var index = RadixForgeBenchmarkFactory.Create();

        var added = index.AddRange(_entries);
        var compacted = index.Compact();
        return added + compacted.AddedCount + index.Count;
    }
}
