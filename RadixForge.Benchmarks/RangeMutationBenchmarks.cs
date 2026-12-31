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
public class RangeMutationBenchmarks
{
    private RangeEntry[] _additions = null!;
    private SortedDictionaryScanRangeIndex _dictionaryScan = null!;
    private RangeEntry[] _initial = null!;
    private PackedRangeIndex _packed = null!;
    private RadixIndex<int, int> _radixForgeBuffered = null!;
    private RadixIndex<int, int> _radixForgeDirect = null!;
    private RangeEntry[] _removals = null!;
    private SortedListRangeIndex _sortedList = null!;
    private SortedSetRangeIndex _sortedSet = null!;

    [GlobalSetup]
    public void SetupData()
    {
        _initial = RangeBenchmarkData.CreateEntries();
        _removals = RangeBenchmarkData.CreateRemovals(_initial);
        _additions = RangeBenchmarkData.CreateAdditions();
    }

    [IterationSetup]
    public void ResetIndexes()
    {
        _radixForgeDirect = CreateRadixIndex(RadixIndexMutationMode.Direct);
        _radixForgeBuffered = CreateRadixIndex(RadixIndexMutationMode.Buffered);
        foreach (var entry in _initial)
        {
            _radixForgeDirect.Add(entry.Key, entry.Value);
            _radixForgeBuffered.Add(entry.Key, entry.Value);
        }

        _radixForgeBuffered.Compact();
        _dictionaryScan = new SortedDictionaryScanRangeIndex(_initial);
        _sortedList = new SortedListRangeIndex(_initial);
        _sortedSet = new SortedSetRangeIndex(_initial);
        _packed = new PackedRangeIndex(_initial);
    }

    [IterationCleanup]
    public void CleanupIndexes()
    {
        _radixForgeDirect.Dispose();
        _radixForgeBuffered.Dispose();
    }

    [Benchmark]
    public int Replace5000_RadixForgeDirect()
    {
        Replace(_radixForgeDirect);
        return _radixForgeDirect.Count;
    }

    [Benchmark]
    public int Replace5000_RadixForgeBufferedAndCompact()
    {
        Replace(_radixForgeBuffered);
        _radixForgeBuffered.Compact();
        return _radixForgeBuffered.Count;
    }

    [Benchmark]
    public int Replace5000_SortedDictionaryScan()
    {
        for (var index = 0; index < _removals.Length; index++)
        {
            _dictionaryScan.Remove(_removals[index]);
            _dictionaryScan.Add(_additions[index]);
        }

        return _dictionaryScan.Count;
    }

    [Benchmark]
    public int Replace5000_SortedListBinaryBounds()
    {
        for (var index = 0; index < _removals.Length; index++)
        {
            _sortedList.Remove(_removals[index]);
            _sortedList.Add(_additions[index]);
        }

        return _sortedList.Count;
    }

    [Benchmark]
    public int Replace5000_SortedSetView()
    {
        for (var index = 0; index < _removals.Length; index++)
        {
            _sortedSet.Remove(_removals[index]);
            _sortedSet.Add(_additions[index]);
        }

        return _sortedSet.Count;
    }

    [Benchmark]
    public int Replace5000_PackedArrayBatchRebuild()
    {
        _packed.ReplaceBatch(_removals, _additions);
        return _packed.Count;
    }

    private static RadixIndex<int, int> CreateRadixIndex(RadixIndexMutationMode mode)
        => new(
            RadixKeyCodecs.Int32,
            new RadixIndexOptions
            {
                MutationMode = mode,
                AutomaticCompactionThreshold = 0
            });

    private void Replace(RadixIndex<int, int> index)
    {
        for (var entryIndex = 0; entryIndex < _removals.Length; entryIndex++)
        {
            index.Remove(_removals[entryIndex].Key, _removals[entryIndex].Value);
            index.Add(_additions[entryIndex].Key, _additions[entryIndex].Value);
        }
    }
}
