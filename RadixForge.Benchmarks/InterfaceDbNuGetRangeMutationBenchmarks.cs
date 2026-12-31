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
public class InterfaceDbNuGetRangeMutationBenchmarks
{
    private InterfaceDbAkadeRangeIndex _akade = null!;
    private InterfaceDbC5RangeIndex _c5 = null!;
    private InterfaceDbDevAmRangeIndex _devAm = null!;
    private InterfaceDbRangeEntry[] _entries = null!;
    private InterfaceDbKaosRangeIndex _kaos = null!;
    private InterfaceDbPackedDeltaRangeIndex _packed = null!;
    private InterfaceDbRadixRangeIndex _radix = null!;
    private InterfaceDbRangeReplacement[] _replacements = null!;
    private InterfaceDbSortedListRangeIndex _sortedList = null!;

    [Params(
        InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
        4_096,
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
        _sortedList = new InterfaceDbSortedListRangeIndex(_entries);
        _radix = new InterfaceDbRadixRangeIndex(_entries, RadixIndexMutationMode.Direct);
        _packed = new InterfaceDbPackedDeltaRangeIndex(_entries);
        _c5 = new InterfaceDbC5RangeIndex(_entries);
        _kaos = new InterfaceDbKaosRangeIndex(_entries);
        _devAm = new InterfaceDbDevAmRangeIndex(_entries);
        _akade = new InterfaceDbAkadeRangeIndex(_entries);
    }

    [IterationCleanup]
    public void CleanupIndexes() => _radix.Dispose();

    [Benchmark]
    public int Replace1000_SortedList() => Replace(_sortedList);

    [Benchmark]
    public int Replace1000_Radix() => Replace(_radix);

    [Benchmark]
    public int Replace1000_Packed() => Replace(_packed);

    [Benchmark]
    public int Replace1000_C5() => Replace(_c5);

    [Benchmark]
    public int Replace1000_Kaos() => Replace(_kaos);

    [Benchmark]
    public int Replace1000_DevAm() => Replace(_devAm);

    [Benchmark]
    public int Replace1000_Akade() => Replace(_akade);

    private int Replace<TIndex>(TIndex index)
        where TIndex : class
    {
        foreach (var replacement in _replacements)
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
                case InterfaceDbDevAmRangeIndex devAm:
                    devAm.Remove(replacement.OldEntry);
                    devAm.Add(replacement.NewEntry);
                    break;
                case InterfaceDbAkadeRangeIndex akade:
                    akade.Remove(replacement.OldEntry);
                    akade.Add(replacement.NewEntry);
                    break;
                default:
                    throw new InvalidOperationException();
            }
        }

        return index switch
        {
            InterfaceDbSortedListRangeIndex sortedList => sortedList.Count,
            InterfaceDbRadixRangeIndex radix => radix.Count,
            InterfaceDbPackedDeltaRangeIndex packed => packed.Count,
            InterfaceDbC5RangeIndex c5 => c5.Count,
            InterfaceDbKaosRangeIndex kaos => kaos.Count,
            InterfaceDbDevAmRangeIndex devAm => devAm.Count,
            InterfaceDbAkadeRangeIndex akade => akade.Count,
            _ => throw new InvalidOperationException()
        };
    }
}
