// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
public class InterfaceDbLargeCollectionsRangeReadBenchmarks
{
    private InterfaceDbRangeQuery[] _broadQueries = null!;
    private InterfaceDbLargeCollectionsRangeIndex _index = null!;
    private InterfaceDbRangeQuery[] _selectiveQueries = null!;

    [Params(0, InterfaceDbRangeBenchmarkData.PendingReplacementCount)]
    public int PendingReplacements { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        const int distinctValueCount = InterfaceDbRangeBenchmarkData.EntryCount;
        var entries = InterfaceDbRangeBenchmarkData.CreateEntries(distinctValueCount);
        var replacements = InterfaceDbRangeBenchmarkData.CreateReplacements(
            entries,
            distinctValueCount,
            PendingReplacements);
        _index = new InterfaceDbLargeCollectionsRangeIndex(entries);
        foreach (var replacement in replacements)
        {
            _index.Remove(replacement.OldEntry);
            _index.Add(replacement.NewEntry);
        }

        _selectiveQueries = InterfaceDbRangeBenchmarkData.CreateSelectiveQueries(
            distinctValueCount);
        _broadQueries = InterfaceDbRangeBenchmarkData.CreateBroadQueries(
            distinctValueCount);
    }

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int EstimateSelective()
    {
        var checksum = 0;
        foreach (var query in _selectiveQueries)
        {
            checksum += _index.EstimateCount(query);
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int EstimateBroad()
    {
        var checksum = 0;
        foreach (var query in _broadQueries)
        {
            checksum += _index.EstimateCount(query);
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchSelective()
    {
        var checksum = 0;
        foreach (var query in _selectiveQueries)
        {
            checksum += _index.Search(query).Count;
        }

        return checksum;
    }

    [Benchmark(OperationsPerInvoke = InterfaceDbRangeBenchmarkData.QueryCount)]
    public int SearchBroad()
    {
        var checksum = 0;
        foreach (var query in _broadQueries)
        {
            checksum += _index.Search(query).Count;
        }

        return checksum;
    }
}

[MemoryDiagnoser]
[InvocationCount(1)]
public class InterfaceDbLargeCollectionsRangeMutationBenchmarks
{
    private InterfaceDbRangeEntry[] _entries = null!;
    private InterfaceDbLargeCollectionsRangeIndex _index = null!;
    private InterfaceDbRangeReplacement[] _replacements = null!;

    [GlobalSetup]
    public void SetupData()
    {
        const int distinctValueCount = InterfaceDbRangeBenchmarkData.EntryCount;
        _entries = InterfaceDbRangeBenchmarkData.CreateEntries(distinctValueCount);
        _replacements = InterfaceDbRangeBenchmarkData.CreateReplacements(
            _entries,
            distinctValueCount);
    }

    [IterationSetup]
    public void ResetIndex()
        => _index = new InterfaceDbLargeCollectionsRangeIndex(_entries);

    [Benchmark]
    public int Replace1000()
    {
        foreach (var replacement in _replacements)
        {
            _index.Remove(replacement.OldEntry);
            _index.Add(replacement.NewEntry);
        }

        return _index.Count;
    }
}

[MemoryDiagnoser]
[InvocationCount(1)]
public class InterfaceDbLargeCollectionsRangeBuildBenchmarks
{
    private InterfaceDbRangeEntry[] _entries = null!;

    [GlobalSetup]
    public void Setup()
        => _entries = InterfaceDbRangeBenchmarkData.CreateEntries(
            InterfaceDbRangeBenchmarkData.EntryCount);

    [Benchmark]
    public object Build()
        => new InterfaceDbLargeCollectionsRangeIndex(_entries);
}
