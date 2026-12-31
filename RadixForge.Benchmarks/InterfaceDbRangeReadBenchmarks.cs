// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class InterfaceDbRangeReadBenchmarks
{
    private InterfaceDbRangeQuery[] _broadQueries = null!;
    private InterfaceDbCurrentRangeIndex _current = null!;
    private InterfaceDbPackedDeltaRangeIndex _packedDelta = null!;
    private InterfaceDbRadixRangeIndex _radixBuffered = null!;
    private InterfaceDbRadixRangeIndex _radixDirect = null!;
    private InterfaceDbRangeQuery[] _selectiveQueries = null!;
    private InterfaceDbSortedListRangeIndex _sortedList = null!;

    [Params(
        InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
        InterfaceDbRangeBenchmarkData.EntryCount)]
    public int DistinctValueCount { get; set; }

    [Params(0, InterfaceDbRangeBenchmarkData.PendingReplacementCount)]
    public int PendingReplacements { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var entries = InterfaceDbRangeBenchmarkData.CreateEntries(DistinctValueCount);
        var replacements = InterfaceDbRangeBenchmarkData.CreateReplacements(
            entries,
            DistinctValueCount,
            PendingReplacements);
        _selectiveQueries = InterfaceDbRangeBenchmarkData.CreateSelectiveQueries(DistinctValueCount);
        _broadQueries = InterfaceDbRangeBenchmarkData.CreateBroadQueries(DistinctValueCount);
        _current = new InterfaceDbCurrentRangeIndex(entries);
        _sortedList = new InterfaceDbSortedListRangeIndex(entries);
        _radixDirect = new InterfaceDbRadixRangeIndex(entries, RadixIndexMutationMode.Direct);
        _radixBuffered = new InterfaceDbRadixRangeIndex(entries, RadixIndexMutationMode.Buffered);
        _packedDelta = new InterfaceDbPackedDeltaRangeIndex(entries);

        foreach (var replacement in replacements)
        {
            Replace(_current, replacement);
            Replace(_sortedList, replacement);
            Replace(_radixDirect, replacement);
            Replace(_radixBuffered, replacement);
            Replace(_packedDelta, replacement);
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _radixDirect.Dispose();
        _radixBuffered.Dispose();
    }

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Selective")]
    public int EstimateSelective_Current() => Estimate(_current, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Selective")]
    public int EstimateSelective_SortedList() => Estimate(_sortedList, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Selective")]
    public int EstimateSelective_RadixDirect() => Estimate(_radixDirect, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Selective")]
    public int EstimateSelective_RadixBuffered() => Estimate(_radixBuffered, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Selective")]
    public int EstimateSelective_PackedDelta() => Estimate(_packedDelta, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Broad")]
    public int EstimateBroad_Current() => Estimate(_current, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Broad")]
    public int EstimateBroad_SortedList() => Estimate(_sortedList, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Broad")]
    public int EstimateBroad_RadixDirect() => Estimate(_radixDirect, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Broad")]
    public int EstimateBroad_RadixBuffered() => Estimate(_radixBuffered, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Estimate", "Broad")]
    public int EstimateBroad_PackedDelta() => Estimate(_packedDelta, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Selective")]
    public int SearchSelective_Current() => Search(_current, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Selective")]
    public int SearchSelective_SortedList() => Search(_sortedList, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Selective")]
    public int SearchSelective_RadixDirect() => Search(_radixDirect, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Selective")]
    public int SearchSelective_RadixBuffered() => Search(_radixBuffered, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Selective")]
    public int SearchSelective_PackedDelta() => Search(_packedDelta, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Broad")]
    public int SearchBroad_Current() => Search(_current, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Broad")]
    public int SearchBroad_SortedList() => Search(_sortedList, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Broad")]
    public int SearchBroad_RadixDirect() => Search(_radixDirect, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Broad")]
    public int SearchBroad_RadixBuffered() => Search(_radixBuffered, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    [BenchmarkCategory("Search", "Broad")]
    public int SearchBroad_PackedDelta() => Search(_packedDelta, _broadQueries);

    private static int Estimate(
        InterfaceDbCurrentRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.EstimateCount(query);
        }

        return checksum;
    }

    private static int Estimate(
        InterfaceDbSortedListRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.EstimateCount(query);
        }

        return checksum;
    }

    private static int Estimate(
        InterfaceDbRadixRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.EstimateCount(query);
        }

        return checksum;
    }

    private static int Estimate(
        InterfaceDbPackedDeltaRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.EstimateCount(query);
        }

        return checksum;
    }

    private static int Search(
        InterfaceDbCurrentRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.Search(query).Count;
        }

        return checksum;
    }

    private static int Search(
        InterfaceDbSortedListRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.Search(query).Count;
        }

        return checksum;
    }

    private static int Search(
        InterfaceDbRadixRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.Search(query).Count;
        }

        return checksum;
    }

    private static int Search(
        InterfaceDbPackedDeltaRangeIndex index,
        InterfaceDbRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index.Search(query).Count;
        }

        return checksum;
    }

    private static void Replace(
        InterfaceDbCurrentRangeIndex index,
        InterfaceDbRangeReplacement replacement)
    {
        index.Remove(replacement.OldEntry);
        index.Add(replacement.NewEntry);
    }

    private static void Replace(
        InterfaceDbSortedListRangeIndex index,
        InterfaceDbRangeReplacement replacement)
    {
        index.Remove(replacement.OldEntry);
        index.Add(replacement.NewEntry);
    }

    private static void Replace(
        InterfaceDbRadixRangeIndex index,
        InterfaceDbRangeReplacement replacement)
    {
        index.Remove(replacement.OldEntry);
        index.Add(replacement.NewEntry);
    }

    private static void Replace(
        InterfaceDbPackedDeltaRangeIndex index,
        InterfaceDbRangeReplacement replacement)
    {
        index.Remove(replacement.OldEntry);
        index.Add(replacement.NewEntry);
    }
}
