using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class RangeBuildBenchmarks
{
    private RangeEntry[] _entries = null!;

    [GlobalSetup]
    public void Setup() => _entries = RangeBenchmarkData.CreateEntries();

    [Benchmark]
    public int Build_RadixForgeDirect()
    {
        using var index = new RadixIndex<int, int>(
            RadixKeyCodecs.Int32,
            new RadixIndexOptions { MutationMode = RadixIndexMutationMode.Direct });
        foreach (var entry in _entries)
        {
            index.Add(entry.Key, entry.Value);
        }

        return index.Count;
    }

    [Benchmark]
    public int Build_RadixForgeBufferedAndCompact()
    {
        using var index = new RadixIndex<int, int>(
            RadixKeyCodecs.Int32,
            new RadixIndexOptions
            {
                MutationMode = RadixIndexMutationMode.Buffered,
                AutomaticCompactionThreshold = 0
            });
        foreach (var entry in _entries)
        {
            index.Add(entry.Key, entry.Value);
        }

        index.Compact();
        return index.Count;
    }

    [Benchmark]
    public int Build_SortedDictionaryScan()
        => new SortedDictionaryScanRangeIndex(_entries).Count;

    [Benchmark]
    public int Build_SortedListBinaryBounds()
        => new SortedListRangeIndex(_entries).Count;

    [Benchmark]
    public int Build_SortedSetView()
        => new SortedSetRangeIndex(_entries).Count;

    [Benchmark]
    public int Build_PackedArrayBinaryBounds()
        => new PackedRangeIndex(_entries).Count;
}
