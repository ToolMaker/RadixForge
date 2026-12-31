// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class InterfaceDbRangeFinalistReadBenchmarks
{
    private InterfaceDbC5RangeIndex _c5 = null!;
    private InterfaceDbKaosRangeIndex _kaos = null!;
    private InterfaceDbPackedDeltaRangeIndex _packed = null!;
    private InterfaceDbRadixRangeIndex _radix = null!;
    private InterfaceDbRangeQuery[] _broadQueries = null!;
    private InterfaceDbRangeQuery[] _selectiveQueries = null!;
    private InterfaceDbSortedListRangeIndex _sortedList = null!;

    [Params(64, 256, 1_024, 16_384)]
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
        var selectiveDistinctValues = Math.Clamp(DistinctValueCount / 100, 2, 50);
        var broadDistinctValues = Math.Clamp(DistinctValueCount / 2, 2, 5_000);
        _selectiveQueries = InterfaceDbRangeBenchmarkData.CreateTailQueries(
            DistinctValueCount,
            selectiveDistinctValues);
        _broadQueries = InterfaceDbRangeBenchmarkData.CreateTailQueries(
            DistinctValueCount,
            broadDistinctValues);
        _sortedList = new InterfaceDbSortedListRangeIndex(entries);
        _radix = new InterfaceDbRadixRangeIndex(entries, RadixIndexMutationMode.Direct);
        _packed = new InterfaceDbPackedDeltaRangeIndex(entries);
        _c5 = new InterfaceDbC5RangeIndex(entries);
        _kaos = new InterfaceDbKaosRangeIndex(entries);

        foreach (var replacement in replacements)
        {
            Replace(_sortedList, replacement);
            Replace(_radix, replacement);
            Replace(_packed, replacement);
            Replace(_c5, replacement);
            Replace(_kaos, replacement);
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _radix.Dispose();

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int EstimateSelective_SortedList() => Estimate(_sortedList, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int EstimateSelective_Radix() => Estimate(_radix, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int EstimateSelective_Packed() => Estimate(_packed, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int EstimateSelective_C5() => Estimate(_c5, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int EstimateSelective_Kaos() => Estimate(_kaos, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchSelective_SortedList() => Search(_sortedList, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchSelective_Radix() => Search(_radix, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchSelective_Packed() => Search(_packed, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchSelective_C5() => Search(_c5, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchSelective_Kaos() => Search(_kaos, _selectiveQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchBroad_SortedList() => Search(_sortedList, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchBroad_Radix() => Search(_radix, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchBroad_Packed() => Search(_packed, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchBroad_C5() => Search(_c5, _broadQueries);

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchBroad_Kaos() => Search(_kaos, _broadQueries);

    private static int Estimate<TIndex>(TIndex index, InterfaceDbRangeQuery[] queries)
        where TIndex : class
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index switch
            {
                InterfaceDbSortedListRangeIndex sortedList => sortedList.EstimateCount(query),
                InterfaceDbRadixRangeIndex radix => radix.EstimateCount(query),
                InterfaceDbPackedDeltaRangeIndex packed => packed.EstimateCount(query),
                InterfaceDbC5RangeIndex c5 => c5.EstimateCount(query),
                InterfaceDbKaosRangeIndex kaos => kaos.EstimateCount(query),
                _ => throw new InvalidOperationException()
            };
        }

        return checksum;
    }

    private static int Search<TIndex>(TIndex index, InterfaceDbRangeQuery[] queries)
        where TIndex : class
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += index switch
            {
                InterfaceDbSortedListRangeIndex sortedList => sortedList.Search(query).Count,
                InterfaceDbRadixRangeIndex radix => radix.Search(query).Count,
                InterfaceDbPackedDeltaRangeIndex packed => packed.Search(query).Count,
                InterfaceDbC5RangeIndex c5 => c5.Search(query).Count,
                InterfaceDbKaosRangeIndex kaos => kaos.Search(query).Count,
                _ => throw new InvalidOperationException()
            };
        }

        return checksum;
    }

    private static void Replace<TIndex>(TIndex index, InterfaceDbRangeReplacement replacement)
        where TIndex : class
    {
        switch (index)
        {
            case InterfaceDbSortedListRangeIndex sortedList:
                sortedList.Remove(replacement.OldEntry);
                sortedList.Add(replacement.NewEntry);
                break;
            case InterfaceDbRadixRangeIndex radix:
                radix.Remove(replacement.OldEntry);
                radix.Add(replacement.NewEntry);
                break;
            case InterfaceDbPackedDeltaRangeIndex packed:
                packed.Remove(replacement.OldEntry);
                packed.Add(replacement.NewEntry);
                break;
            case InterfaceDbC5RangeIndex c5:
                c5.Remove(replacement.OldEntry);
                c5.Add(replacement.NewEntry);
                break;
            case InterfaceDbKaosRangeIndex kaos:
                kaos.Remove(replacement.OldEntry);
                kaos.Add(replacement.NewEntry);
                break;
            default:
                throw new InvalidOperationException();
        }
    }
}
