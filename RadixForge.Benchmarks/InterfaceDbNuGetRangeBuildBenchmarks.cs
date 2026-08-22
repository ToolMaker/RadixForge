using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class InterfaceDbNuGetRangeBuildBenchmarks
{
    private InterfaceDbRangeEntry[] _entries = null!;

    [Params(
        InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
        4_096,
        InterfaceDbRangeBenchmarkData.EntryCount)]
    public int DistinctValueCount { get; set; }

    [GlobalSetup]
    public void Setup()
        => _entries = InterfaceDbRangeBenchmarkData.CreateEntries(DistinctValueCount);

    [Benchmark]
    public object Build_SortedList() => new InterfaceDbSortedListRangeIndex(_entries);

    [Benchmark]
    public object Build_Radix() => new InterfaceDbRadixRangeIndex(
        _entries,
        RadixIndexMutationMode.Direct);

    [Benchmark]
    public object Build_Packed() => new InterfaceDbPackedDeltaRangeIndex(_entries);

    [Benchmark]
    public object Build_C5() => new InterfaceDbC5RangeIndex(_entries);

    [Benchmark]
    public object Build_Kaos() => new InterfaceDbKaosRangeIndex(_entries);

    [Benchmark]
    public object Build_DevAm() => new InterfaceDbDevAmRangeIndex(_entries);

    [Benchmark]
    public object Build_Akade() => new InterfaceDbAkadeRangeIndex(_entries);
}
