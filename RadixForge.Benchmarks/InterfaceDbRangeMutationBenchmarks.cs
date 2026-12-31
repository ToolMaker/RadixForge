// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class InterfaceDbRangeMutationBenchmarks
{
    private InterfaceDbCurrentRangeIndex _current = null!;
    private InterfaceDbRangeEntry[] _entries = null!;
    private InterfaceDbPackedDeltaRangeIndex _packedCompact = null!;
    private InterfaceDbPackedDeltaRangeIndex _packedPending = null!;
    private InterfaceDbRadixRangeIndex _radixBufferedCompact = null!;
    private InterfaceDbRadixRangeIndex _radixBufferedPending = null!;
    private InterfaceDbRadixRangeIndex _radixDirect = null!;
    private InterfaceDbRangeReplacement[] _replacements = null!;
    private InterfaceDbSortedListRangeIndex _sortedList = null!;

    [Params(
        InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
        InterfaceDbRangeBenchmarkData.EntryCount)]
    public int DistinctValueCount { get; set; }

    [GlobalSetup]
    public void SetupData()
    {
        _entries = InterfaceDbRangeBenchmarkData.CreateEntries(DistinctValueCount);
        _replacements = InterfaceDbRangeBenchmarkData.CreateReplacements(
            _entries,
            DistinctValueCount);
    }

    [IterationSetup]
    public void ResetIndexes()
    {
        _current = new InterfaceDbCurrentRangeIndex(_entries);
        _sortedList = new InterfaceDbSortedListRangeIndex(_entries);
        _radixDirect = new InterfaceDbRadixRangeIndex(_entries, RadixIndexMutationMode.Direct);
        _radixBufferedPending = new InterfaceDbRadixRangeIndex(
            _entries,
            RadixIndexMutationMode.Buffered);
        _radixBufferedCompact = new InterfaceDbRadixRangeIndex(
            _entries,
            RadixIndexMutationMode.Buffered);
        _packedPending = new InterfaceDbPackedDeltaRangeIndex(_entries);
        _packedCompact = new InterfaceDbPackedDeltaRangeIndex(_entries);
    }

    [IterationCleanup]
    public void CleanupIndexes()
    {
        _radixDirect.Dispose();
        _radixBufferedPending.Dispose();
        _radixBufferedCompact.Dispose();
    }

    [Benchmark]
    [BenchmarkCategory("Mutation", "Pending")]
    public int Replace1000_Current() => Replace(_current);

    [Benchmark]
    [BenchmarkCategory("Mutation", "Pending")]
    public int Replace1000_SortedList() => Replace(_sortedList);

    [Benchmark]
    [BenchmarkCategory("Mutation", "Direct")]
    public int Replace1000_RadixDirect() => Replace(_radixDirect);

    [Benchmark]
    [BenchmarkCategory("Mutation", "Pending")]
    public int Replace1000_RadixBuffered() => Replace(_radixBufferedPending);

    [Benchmark]
    [BenchmarkCategory("Mutation", "Pending")]
    public int Replace1000_PackedDelta() => Replace(_packedPending);

    [Benchmark]
    [BenchmarkCategory("Mutation", "Compact")]
    public int Replace1000_RadixBufferedAndCompact()
    {
        Replace(_radixBufferedCompact);
        _radixBufferedCompact.Compact();
        return _radixBufferedCompact.Count;
    }

    [Benchmark]
    [BenchmarkCategory("Mutation", "Compact")]
    public int Replace1000_PackedDeltaAndCompact()
    {
        Replace(_packedCompact);
        _packedCompact.Compact();
        return _packedCompact.Count;
    }

    private int Replace(InterfaceDbCurrentRangeIndex index)
    {
        foreach (var replacement in _replacements)
        {
            index.Remove(replacement.OldEntry);
            index.Add(replacement.NewEntry);
        }

        return index.Count;
    }

    private int Replace(InterfaceDbSortedListRangeIndex index)
    {
        foreach (var replacement in _replacements)
        {
            index.Remove(replacement.OldEntry);
            index.Add(replacement.NewEntry);
        }

        return index.Count;
    }

    private int Replace(InterfaceDbRadixRangeIndex index)
    {
        foreach (var replacement in _replacements)
        {
            index.Remove(replacement.OldEntry);
            index.Add(replacement.NewEntry);
        }

        return index.Count;
    }

    private int Replace(InterfaceDbPackedDeltaRangeIndex index)
    {
        foreach (var replacement in _replacements)
        {
            index.Remove(replacement.OldEntry);
            index.Add(replacement.NewEntry);
        }

        return index.Count;
    }
}
