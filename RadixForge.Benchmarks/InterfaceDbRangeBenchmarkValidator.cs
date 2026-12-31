// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class InterfaceDbRangeBenchmarkValidator
{
    public static void Run()
    {
        ValidateProductionScenario(InterfaceDbRangeBenchmarkData.AgeDistinctValueCount);
        ValidateProductionScenario(InterfaceDbRangeBenchmarkData.EntryCount);
        ValidatePackedDuplicateInput();
        ValidateRandomizedUpdatesAndRanges();
        ValidateReadBenchmarkAdapters();
        ValidateBuildBenchmarkAdapters();
        Console.WriteLine("InterfaceDB range-manager benchmark validation passed.");
    }

    private static void ValidatePackedDuplicateInput()
    {
        var entry = new InterfaceDbRangeEntry(42, "duplicate");
        var packed = new InterfaceDbPackedDeltaRangeIndex([entry, entry, entry]);
        AssertEqual(1, packed.Count, "packed duplicate constructor count");
        AssertSet(
            new HashSet<string>([entry.PhysicalKey], StringComparer.Ordinal),
            packed.Search(InterfaceDbRangeQuery.All),
            "packed duplicate constructor search");
    }

    private static void ValidateProductionScenario(int distinctValueCount)
    {
        var entries = InterfaceDbRangeBenchmarkData.CreateEntries(distinctValueCount);
        var replacements = InterfaceDbRangeBenchmarkData.CreateReplacements(
            entries,
            distinctValueCount);
        var state = entries.ToDictionary(
            static entry => entry.PhysicalKey,
            static entry => entry.Value,
            StringComparer.Ordinal);
        var current = new InterfaceDbCurrentRangeIndex(entries);
        var sortedList = new InterfaceDbSortedListRangeIndex(entries);
        using var radixDirect = new InterfaceDbRadixRangeIndex(
            entries,
            RadixIndexMutationMode.Direct);
        using var radixBuffered = new InterfaceDbRadixRangeIndex(
            entries,
            RadixIndexMutationMode.Buffered);
        var packed = new InterfaceDbPackedDeltaRangeIndex(entries);

        ValidateQueries(
            $"{distinctValueCount} distinct, compacted",
            state,
            current,
            sortedList,
            radixDirect,
            radixBuffered,
            packed,
            CreateValidationQueries(distinctValueCount));

        foreach (var replacement in replacements)
        {
            AssertTrue(current.Remove(replacement.OldEntry), "current production removal");
            AssertTrue(current.Add(replacement.NewEntry), "current production addition");
            AssertTrue(sortedList.Remove(replacement.OldEntry), "sorted-list production removal");
            AssertTrue(sortedList.Add(replacement.NewEntry), "sorted-list production addition");
            AssertTrue(radixDirect.Remove(replacement.OldEntry), "radix-direct production removal");
            radixDirect.Add(replacement.NewEntry);
            AssertTrue(radixBuffered.Remove(replacement.OldEntry), "radix-buffered production removal");
            radixBuffered.Add(replacement.NewEntry);
            AssertTrue(packed.Remove(replacement.OldEntry), "packed production removal");
            AssertTrue(packed.Add(replacement.NewEntry), "packed production addition");
            state[replacement.NewEntry.PhysicalKey] = replacement.NewEntry.Value;
        }

        AssertEqual(
            InterfaceDbRangeBenchmarkData.PendingReplacementCount,
            radixBuffered.PendingAdditionCount,
            "radix buffered pending additions");
        AssertEqual(
            InterfaceDbRangeBenchmarkData.PendingReplacementCount,
            radixBuffered.PendingRemovalCount,
            "radix buffered pending removals");
        AssertEqual(
            InterfaceDbRangeBenchmarkData.PendingReplacementCount,
            packed.PendingAdditionCount,
            "packed pending additions");
        AssertEqual(
            InterfaceDbRangeBenchmarkData.PendingReplacementCount,
            packed.PendingRemovalCount,
            "packed pending removals");

        ValidateQueries(
            $"{distinctValueCount} distinct, pending",
            state,
            current,
            sortedList,
            radixDirect,
            radixBuffered,
            packed,
            CreateValidationQueries(distinctValueCount));

        radixBuffered.Compact();
        packed.Compact();
        AssertEqual(0, radixBuffered.PendingAdditionCount, "radix compacted additions");
        AssertEqual(0, radixBuffered.PendingRemovalCount, "radix compacted removals");
        AssertEqual(0, packed.PendingAdditionCount, "packed compacted additions");
        AssertEqual(0, packed.PendingRemovalCount, "packed compacted removals");
        ValidateQueries(
            $"{distinctValueCount} distinct, re-compacted",
            state,
            current,
            sortedList,
            radixDirect,
            radixBuffered,
            packed,
            CreateValidationQueries(distinctValueCount));

        var first = replacements[0].NewEntry;
        AssertTrue(packed.Remove(first), "packed cancellation removal");
        AssertTrue(packed.Add(first), "packed cancellation restore");
        AssertEqual(0, packed.PendingAdditionCount, "packed cancellation additions");
        AssertEqual(0, packed.PendingRemovalCount, "packed cancellation removals");
        AssertFalse(packed.Add(first), "packed duplicate add");
    }

    private static void ValidateRandomizedUpdatesAndRanges()
    {
        const int entryCount = 2_000;
        const int distinctValueCount = 257;
        var random = new Random(947_231);
        var entries = Enumerable.Range(0, entryCount)
            .Select(index => new InterfaceDbRangeEntry(
                (index * 101) % distinctValueCount,
                $"random-{index:D6}"))
            .ToArray();
        var state = entries.ToDictionary(
            static entry => entry.PhysicalKey,
            static entry => entry.Value,
            StringComparer.Ordinal);
        var current = new InterfaceDbCurrentRangeIndex(entries);
        var sortedList = new InterfaceDbSortedListRangeIndex(entries);
        using var radixDirect = new InterfaceDbRadixRangeIndex(
            entries,
            RadixIndexMutationMode.Direct);
        using var radixBuffered = new InterfaceDbRadixRangeIndex(
            entries,
            RadixIndexMutationMode.Buffered);
        var packed = new InterfaceDbPackedDeltaRangeIndex(entries);

        for (var iteration = 0; iteration < 3_000; iteration++)
        {
            var physicalIndex = random.Next(entryCount);
            var physicalKey = $"random-{physicalIndex:D6}";
            var oldValue = state[physicalKey];
            var newValue = random.Next(distinctValueCount);
            if (newValue == oldValue)
            {
                newValue = (newValue + 1) % distinctValueCount;
            }

            var oldEntry = new InterfaceDbRangeEntry(oldValue, physicalKey);
            var newEntry = new InterfaceDbRangeEntry(newValue, physicalKey);
            AssertTrue(current.Remove(oldEntry), $"random current removal {iteration}");
            AssertTrue(current.Add(newEntry), $"random current addition {iteration}");
            AssertTrue(sortedList.Remove(oldEntry), $"random sorted-list removal {iteration}");
            AssertTrue(sortedList.Add(newEntry), $"random sorted-list addition {iteration}");
            AssertTrue(radixDirect.Remove(oldEntry), $"random radix-direct removal {iteration}");
            radixDirect.Add(newEntry);
            AssertTrue(radixBuffered.Remove(oldEntry), $"random radix-buffered removal {iteration}");
            radixBuffered.Add(newEntry);
            AssertTrue(packed.Remove(oldEntry), $"random packed removal {iteration}");
            AssertTrue(packed.Add(newEntry), $"random packed addition {iteration}");
            state[physicalKey] = newValue;

            if (iteration % 50 == 0)
            {
                var query = CreateRandomQuery(random, distinctValueCount);
                ValidateQueries(
                    $"random pending iteration {iteration}",
                    state,
                    current,
                    sortedList,
                    radixDirect,
                    radixBuffered,
                    packed,
                    [query]);
            }

            if (iteration > 0 && iteration % 700 == 0)
            {
                radixBuffered.Compact();
                packed.Compact();
            }
        }

        radixBuffered.Compact();
        packed.Compact();
        ValidateQueries(
            "random final compacted",
            state,
            current,
            sortedList,
            radixDirect,
            radixBuffered,
            packed,
            Enumerable.Range(0, 100)
                .Select(_ => CreateRandomQuery(random, distinctValueCount))
                .ToArray());
    }

    private static void ValidateReadBenchmarkAdapters()
    {
        foreach (var distinctValueCount in new[]
                 {
                     InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
                     InterfaceDbRangeBenchmarkData.EntryCount
                 })
        {
            foreach (var pendingReplacementCount in new[]
                     {
                         0,
                         InterfaceDbRangeBenchmarkData.PendingReplacementCount
                     })
            {
                var benchmark = new InterfaceDbRangeReadBenchmarks
                {
                    DistinctValueCount = distinctValueCount,
                    PendingReplacements = pendingReplacementCount
                };
                benchmark.Setup();
                try
                {
                    AssertEquivalent(
                        benchmark.EstimateSelective_Current(),
                        benchmark.EstimateSelective_SortedList(),
                        benchmark.EstimateSelective_RadixDirect(),
                        benchmark.EstimateSelective_RadixBuffered(),
                        benchmark.EstimateSelective_PackedDelta(),
                        $"read adapter selective estimate {distinctValueCount}/{pendingReplacementCount}");
                    AssertEquivalent(
                        benchmark.EstimateBroad_Current(),
                        benchmark.EstimateBroad_SortedList(),
                        benchmark.EstimateBroad_RadixDirect(),
                        benchmark.EstimateBroad_RadixBuffered(),
                        benchmark.EstimateBroad_PackedDelta(),
                        $"read adapter broad estimate {distinctValueCount}/{pendingReplacementCount}");
                    AssertEquivalent(
                        benchmark.SearchSelective_Current(),
                        benchmark.SearchSelective_SortedList(),
                        benchmark.SearchSelective_RadixDirect(),
                        benchmark.SearchSelective_RadixBuffered(),
                        benchmark.SearchSelective_PackedDelta(),
                        $"read adapter selective search {distinctValueCount}/{pendingReplacementCount}");
                    AssertEquivalent(
                        benchmark.SearchBroad_Current(),
                        benchmark.SearchBroad_SortedList(),
                        benchmark.SearchBroad_RadixDirect(),
                        benchmark.SearchBroad_RadixBuffered(),
                        benchmark.SearchBroad_PackedDelta(),
                        $"read adapter broad search {distinctValueCount}/{pendingReplacementCount}");
                }
                finally
                {
                    benchmark.Cleanup();
                }
            }
        }
    }

    private static void ValidateBuildBenchmarkAdapters()
    {
        foreach (var distinctValueCount in new[]
                 {
                     InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
                     InterfaceDbRangeBenchmarkData.EntryCount
                 })
        {
            var benchmark = new InterfaceDbRangeBuildBenchmarks
            {
                DistinctValueCount = distinctValueCount
            };
            benchmark.Setup();
            var indexes = new[]
            {
                benchmark.Build_Current(),
                benchmark.Build_SortedList(),
                benchmark.Build_RadixDirect(),
                benchmark.Build_RadixBufferedAndCompact(),
                benchmark.Build_PackedSnapshot()
            };
            try
            {
                foreach (var index in indexes)
                {
                    AssertEqual(
                        InterfaceDbRangeBenchmarkData.EntryCount,
                        GetCount(index),
                        $"build adapter {index.GetType().Name}/{distinctValueCount}");
                }
            }
            finally
            {
                foreach (var disposable in indexes.OfType<IDisposable>())
                {
                    disposable.Dispose();
                }
            }
        }
    }

    private static void ValidateQueries(
        string context,
        IReadOnlyDictionary<string, int> state,
        InterfaceDbCurrentRangeIndex current,
        InterfaceDbSortedListRangeIndex sortedList,
        InterfaceDbRadixRangeIndex radixDirect,
        InterfaceDbRadixRangeIndex radixBuffered,
        InterfaceDbPackedDeltaRangeIndex packed,
        IEnumerable<InterfaceDbRangeQuery> queries)
    {
        AssertEqual(state.Count, current.Count, $"{context}: current total");
        AssertEqual(state.Count, sortedList.Count, $"{context}: sorted-list total");
        AssertEqual(state.Count, radixDirect.Count, $"{context}: radix-direct total");
        AssertEqual(state.Count, radixBuffered.Count, $"{context}: radix-buffered total");
        AssertEqual(state.Count, packed.Count, $"{context}: packed total");

        var queryIndex = 0;
        foreach (var query in queries)
        {
            var expected = state
                .Where(pair => query.Contains(pair.Value))
                .Select(static pair => pair.Key)
                .ToHashSet(StringComparer.Ordinal);
            AssertEqual(expected.Count, current.EstimateCount(query), $"{context}: current estimate {queryIndex}");
            AssertEqual(expected.Count, sortedList.EstimateCount(query), $"{context}: sorted-list estimate {queryIndex}");
            AssertEqual(expected.Count, radixDirect.EstimateCount(query), $"{context}: radix-direct estimate {queryIndex}");
            AssertEqual(expected.Count, radixBuffered.EstimateCount(query), $"{context}: radix-buffered estimate {queryIndex}");
            AssertEqual(expected.Count, packed.EstimateCount(query), $"{context}: packed estimate {queryIndex}");
            AssertSet(expected, current.Search(query), $"{context}: current search {queryIndex}");
            AssertSet(expected, sortedList.Search(query), $"{context}: sorted-list search {queryIndex}");
            AssertSet(expected, radixDirect.Search(query), $"{context}: radix-direct search {queryIndex}");
            AssertSet(expected, radixBuffered.Search(query), $"{context}: radix-buffered search {queryIndex}");
            AssertSet(expected, packed.Search(query), $"{context}: packed search {queryIndex}");
            queryIndex++;
        }
    }

    private static InterfaceDbRangeQuery[] CreateValidationQueries(int distinctValueCount)
    {
        var minimum = distinctValueCount == InterfaceDbRangeBenchmarkData.AgeDistinctValueCount
            ? 18
            : 0;
        var maximum = minimum + distinctValueCount - 1;
        var middle = minimum + (distinctValueCount / 2);
        return
        [
            InterfaceDbRangeQuery.All,
            InterfaceDbRangeQuery.GreaterThan(minimum),
            InterfaceDbRangeQuery.GreaterThanOrEqual(middle),
            InterfaceDbRangeQuery.LessThan(middle),
            InterfaceDbRangeQuery.LessThanOrEqual(maximum),
            InterfaceDbRangeQuery.Between(minimum, maximum),
            InterfaceDbRangeQuery.Between(middle - 2, middle + 2, false, false),
            InterfaceDbRangeQuery.Between(minimum - 10, minimum - 1),
            InterfaceDbRangeQuery.Between(maximum + 1, maximum + 10)
        ];
    }

    private static InterfaceDbRangeQuery CreateRandomQuery(Random random, int distinctValueCount)
    {
        var first = random.Next(-20, distinctValueCount + 20);
        var second = random.Next(-20, distinctValueCount + 20);
        var lower = Math.Min(first, second);
        var upper = Math.Max(first, second);
        return random.Next(6) switch
        {
            0 => InterfaceDbRangeQuery.All,
            1 => InterfaceDbRangeQuery.GreaterThan(lower),
            2 => InterfaceDbRangeQuery.GreaterThanOrEqual(lower),
            3 => InterfaceDbRangeQuery.LessThan(upper),
            4 => InterfaceDbRangeQuery.LessThanOrEqual(upper),
            _ => InterfaceDbRangeQuery.Between(
                lower,
                upper,
                includeLowerBound: random.Next(2) == 0,
                includeUpperBound: random.Next(2) == 0)
        };
    }

    private static int GetCount(object index)
        => index switch
        {
            InterfaceDbCurrentRangeIndex current => current.Count,
            InterfaceDbSortedListRangeIndex sortedList => sortedList.Count,
            InterfaceDbRadixRangeIndex radix => radix.Count,
            InterfaceDbPackedDeltaRangeIndex packed => packed.Count,
            _ => throw new InvalidOperationException($"Unexpected index type {index.GetType().Name}.")
        };

    private static void AssertEquivalent(
        int first,
        int second,
        int third,
        int fourth,
        int fifth,
        string context)
    {
        AssertEqual(first, second, context);
        AssertEqual(first, third, context);
        AssertEqual(first, fourth, context);
        AssertEqual(first, fifth, context);
    }

    private static void AssertSet(
        HashSet<string> expected,
        HashSet<string> actual,
        string context)
    {
        if (!expected.SetEquals(actual))
        {
            throw new InvalidOperationException(
                $"{context}: expected {expected.Count} keys, found {actual.Count}.");
        }
    }

    private static void AssertEqual(int expected, int actual, string context)
    {
        if (expected != actual)
        {
            throw new InvalidOperationException(
                $"{context}: expected {expected}, found {actual}.");
        }
    }

    private static void AssertTrue(bool condition, string context)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"{context}: expected true.");
        }
    }

    private static void AssertFalse(bool condition, string context)
    {
        if (condition)
        {
            throw new InvalidOperationException($"{context}: expected false.");
        }
    }
}
