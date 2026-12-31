// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class RangeReadBenchmarks
{
    private IntRangeQuery[] _broadQueries = null!;
    private SortedDictionaryScanRangeIndex _dictionaryScan = null!;
    private IntRangeQuery[] _narrowQueries = null!;
    private PackedRangeIndex _packed = null!;
    private RadixIndex<int, int> _radixForge = null!;
    private Action<int> _radixVisitor = null!;
    private long _radixVisitorChecksum;
    private SortedListRangeIndex _sortedList = null!;
    private SortedSetRangeIndex _sortedSet = null!;

    [GlobalSetup]
    public void Setup()
    {
        var entries = RangeBenchmarkData.CreateEntries();
        _narrowQueries = RangeBenchmarkData.CreateQueries(resultCount: 50, queryCount: 100);
        _broadQueries = RangeBenchmarkData.CreateQueries(resultCount: 5_000, queryCount: 10);

        _radixForge = new RadixIndex<int, int>(
            RadixKeyCodecs.Int32,
            new RadixIndexOptions { MutationMode = RadixIndexMutationMode.Direct });
        foreach (var entry in entries)
        {
            _radixForge.Add(entry.Key, entry.Value);
        }

        _dictionaryScan = new SortedDictionaryScanRangeIndex(entries);
        _sortedList = new SortedListRangeIndex(entries);
        _sortedSet = new SortedSetRangeIndex(entries);
        _packed = new PackedRangeIndex(entries);
        _radixVisitor = AddRadixChecksum;
    }

    [GlobalCleanup]
    public void Cleanup() => _radixForge.Dispose();

    [Benchmark(OperationsPerInvoke = 100)]
    public int Count50_RadixForge() => CountRadixForge(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Count50_SortedDictionaryScan() => CountDictionaryScan(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Count50_SortedListBinaryBounds() => CountSortedList(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Count50_SortedSetView() => CountSortedSet(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public int Count50_PackedArrayBinaryBounds() => CountPacked(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public int Count5000_RadixForge() => CountRadixForge(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public int Count5000_SortedDictionaryScan() => CountDictionaryScan(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public int Count5000_SortedListBinaryBounds() => CountSortedList(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public int Count5000_SortedSetView() => CountSortedSet(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public int Count5000_PackedArrayBinaryBounds() => CountPacked(_broadQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Visit50_RadixForge() => VisitRadixForge(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Visit50_SortedDictionaryScan() => VisitDictionaryScan(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Visit50_SortedListBinaryBounds() => VisitSortedList(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Visit50_SortedSetView() => VisitSortedSet(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 100)]
    public long Visit50_PackedArrayBinaryBounds() => VisitPacked(_narrowQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public long Visit5000_RadixForge() => VisitRadixForge(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public long Visit5000_SortedDictionaryScan() => VisitDictionaryScan(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public long Visit5000_SortedListBinaryBounds() => VisitSortedList(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public long Visit5000_SortedSetView() => VisitSortedSet(_broadQueries);

    [Benchmark(OperationsPerInvoke = 10)]
    public long Visit5000_PackedArrayBinaryBounds() => VisitPacked(_broadQueries);

    private void AddRadixChecksum(int value) => _radixVisitorChecksum += value;

    private int CountDictionaryScan(IntRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += _dictionaryScan.CountInRange(query);
        }

        return checksum;
    }

    private int CountPacked(IntRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += _packed.CountInRange(query);
        }

        return checksum;
    }

    private int CountRadixForge(IntRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += _radixForge.CountInRange(ToRadixRange(query));
        }

        return checksum;
    }

    private int CountSortedList(IntRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += _sortedList.CountInRange(query);
        }

        return checksum;
    }

    private int CountSortedSet(IntRangeQuery[] queries)
    {
        var checksum = 0;
        foreach (var query in queries)
        {
            checksum += _sortedSet.CountInRange(query);
        }

        return checksum;
    }

    private long VisitDictionaryScan(IntRangeQuery[] queries)
    {
        long checksum = 0;
        foreach (var query in queries)
        {
            checksum += _dictionaryScan.VisitInRange(query);
        }

        return checksum;
    }

    private long VisitPacked(IntRangeQuery[] queries)
    {
        long checksum = 0;
        foreach (var query in queries)
        {
            checksum += _packed.VisitInRange(query);
        }

        return checksum;
    }

    private long VisitRadixForge(IntRangeQuery[] queries)
    {
        _radixVisitorChecksum = 0;
        foreach (var query in queries)
        {
            _radixForge.VisitInRange(ToRadixRange(query), _radixVisitor);
        }

        return _radixVisitorChecksum;
    }

    private long VisitSortedList(IntRangeQuery[] queries)
    {
        long checksum = 0;
        foreach (var query in queries)
        {
            checksum += _sortedList.VisitInRange(query);
        }

        return checksum;
    }

    private long VisitSortedSet(IntRangeQuery[] queries)
    {
        long checksum = 0;
        foreach (var query in queries)
        {
            checksum += _sortedSet.VisitInRange(query);
        }

        return checksum;
    }

    private static RadixKeyRange<int> ToRadixRange(IntRangeQuery query)
        => RadixKeyRange.Between(
            query.LowerBound,
            query.UpperBound,
            query.IncludeLowerBound,
            query.IncludeUpperBound);
}
