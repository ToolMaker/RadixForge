using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class InterfaceDbRangeBuildBenchmarks
{
    private InterfaceDbRangeEntry[] _entries = null!;

    [Params(
        InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
        InterfaceDbRangeBenchmarkData.EntryCount)]
    public int DistinctValueCount { get; set; }

    [GlobalSetup]
    public void Setup()
        => _entries = InterfaceDbRangeBenchmarkData.CreateEntries(DistinctValueCount);

    [Benchmark]
    public object Build_Current()
        => new InterfaceDbCurrentRangeIndex(_entries);

    [Benchmark]
    public object Build_SortedList()
        => new InterfaceDbSortedListRangeIndex(_entries);

    [Benchmark]
    public object Build_RadixDirect()
        => new InterfaceDbRadixRangeIndex(_entries, RadixIndexMutationMode.Direct);

    [Benchmark]
    public object Build_RadixBufferedAndCompact()
        => new InterfaceDbRadixRangeIndex(_entries, RadixIndexMutationMode.Buffered);

    [Benchmark]
    public object Build_PackedSnapshot()
        => new InterfaceDbPackedDeltaRangeIndex(_entries);
}
