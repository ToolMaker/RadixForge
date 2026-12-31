// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class RangeBenchmarkValidator
{
    public static void Run()
    {
        ValidateReadBenchmarks();
        ValidateBuildBenchmarks();
        ValidateMutationBenchmarks();
        ValidateRandomizedRanges();
        Console.WriteLine("Range benchmark validation passed.");
    }

    private static void ValidateReadBenchmarks()
    {
        var benchmark = new RangeReadBenchmarks();
        benchmark.Setup();
        try
        {
            var count50 = benchmark.Count50_RadixForge();
            AssertEqual(5_000, count50, "RadixForge count-50 checksum");
            AssertEqual(count50, benchmark.Count50_SortedDictionaryScan(), "dictionary count-50");
            AssertEqual(count50, benchmark.Count50_SortedListBinaryBounds(), "sorted-list count-50");
            AssertEqual(count50, benchmark.Count50_SortedSetView(), "sorted-set count-50");
            AssertEqual(count50, benchmark.Count50_PackedArrayBinaryBounds(), "packed count-50");

            var count5000 = benchmark.Count5000_RadixForge();
            AssertEqual(50_000, count5000, "RadixForge count-5000 checksum");
            AssertEqual(count5000, benchmark.Count5000_SortedDictionaryScan(), "dictionary count-5000");
            AssertEqual(count5000, benchmark.Count5000_SortedListBinaryBounds(), "sorted-list count-5000");
            AssertEqual(count5000, benchmark.Count5000_SortedSetView(), "sorted-set count-5000");
            AssertEqual(count5000, benchmark.Count5000_PackedArrayBinaryBounds(), "packed count-5000");

            var visit50 = benchmark.Visit50_RadixForge();
            AssertEqual(visit50, benchmark.Visit50_SortedDictionaryScan(), "dictionary visit-50");
            AssertEqual(visit50, benchmark.Visit50_SortedListBinaryBounds(), "sorted-list visit-50");
            AssertEqual(visit50, benchmark.Visit50_SortedSetView(), "sorted-set visit-50");
            AssertEqual(visit50, benchmark.Visit50_PackedArrayBinaryBounds(), "packed visit-50");

            var visit5000 = benchmark.Visit5000_RadixForge();
            AssertEqual(visit5000, benchmark.Visit5000_SortedDictionaryScan(), "dictionary visit-5000");
            AssertEqual(visit5000, benchmark.Visit5000_SortedListBinaryBounds(), "sorted-list visit-5000");
            AssertEqual(visit5000, benchmark.Visit5000_SortedSetView(), "sorted-set visit-5000");
            AssertEqual(visit5000, benchmark.Visit5000_PackedArrayBinaryBounds(), "packed visit-5000");
        }
        finally
        {
            benchmark.Cleanup();
        }
    }

    private static void ValidateBuildBenchmarks()
    {
        var benchmark = new RangeBuildBenchmarks();
        benchmark.Setup();

        AssertEqual(50_000, benchmark.Build_RadixForgeDirect(), "build RadixForge direct");
        AssertEqual(50_000, benchmark.Build_RadixForgeBufferedAndCompact(), "build RadixForge buffered");
        AssertEqual(50_000, benchmark.Build_SortedDictionaryScan(), "build dictionary");
        AssertEqual(50_000, benchmark.Build_SortedListBinaryBounds(), "build sorted list");
        AssertEqual(50_000, benchmark.Build_SortedSetView(), "build sorted set");
        AssertEqual(50_000, benchmark.Build_PackedArrayBinaryBounds(), "build packed array");
    }

    private static void ValidateMutationBenchmarks()
    {
        var benchmark = new RangeMutationBenchmarks();
        benchmark.SetupData();

        ValidateMutation(benchmark, benchmark.Replace5000_RadixForgeDirect, "mutate RadixForge direct");
        ValidateMutation(
            benchmark,
            benchmark.Replace5000_RadixForgeBufferedAndCompact,
            "mutate RadixForge buffered");
        ValidateMutation(
            benchmark,
            benchmark.Replace5000_SortedDictionaryScan,
            "mutate dictionary");
        ValidateMutation(
            benchmark,
            benchmark.Replace5000_SortedListBinaryBounds,
            "mutate sorted list");
        ValidateMutation(benchmark, benchmark.Replace5000_SortedSetView, "mutate sorted set");
        ValidateMutation(
            benchmark,
            benchmark.Replace5000_PackedArrayBatchRebuild,
            "mutate packed array");
    }

    private static void ValidateMutation(
        RangeMutationBenchmarks benchmark,
        Func<int> operation,
        string context)
    {
        benchmark.ResetIndexes();
        try
        {
            AssertEqual(50_000, operation(), context);
        }
        finally
        {
            benchmark.CleanupIndexes();
        }
    }

    private static void ValidateRandomizedRanges()
    {
        var random = new Random(581_927);
        var entries = Enumerable.Range(0, 10_000)
            .Select(value => new RangeEntry(random.Next(-2_000, 2_001), value))
            .ToArray();
        using var radix = new RadixIndex<int, int>(
            RadixKeyCodecs.Int32,
            new RadixIndexOptions { MutationMode = RadixIndexMutationMode.Direct });
        foreach (var entry in entries)
        {
            radix.Add(entry.Key, entry.Value);
        }

        var dictionary = new SortedDictionaryScanRangeIndex(entries);
        var sortedList = new SortedListRangeIndex(entries);
        var sortedSet = new SortedSetRangeIndex(entries);
        var packed = new PackedRangeIndex(entries);
        long radixChecksum = 0;

        for (var iteration = 0; iteration < 1_000; iteration++)
        {
            var lower = random.Next(-2_200, 2_201);
            var upper = random.Next(lower, 2_202);
            var query = new IntRangeQuery(
                lower,
                upper,
                IncludeLowerBound: random.Next(2) == 0,
                IncludeUpperBound: random.Next(2) == 0);
            var range = RadixKeyRange.Between(
                query.LowerBound,
                query.UpperBound,
                query.IncludeLowerBound,
                query.IncludeUpperBound);
            var expectedCount = entries.Count(entry => query.Contains(entry.Key));
            var expectedChecksum = entries
                .Where(entry => query.Contains(entry.Key))
                .Sum(static entry => (long)entry.Value);

            AssertEqual(expectedCount, radix.CountInRange(range), $"random RadixForge count {iteration}");
            AssertEqual(expectedCount, dictionary.CountInRange(query), $"random dictionary count {iteration}");
            AssertEqual(expectedCount, sortedList.CountInRange(query), $"random sorted-list count {iteration}");
            AssertEqual(expectedCount, sortedSet.CountInRange(query), $"random sorted-set count {iteration}");
            AssertEqual(expectedCount, packed.CountInRange(query), $"random packed count {iteration}");

            radixChecksum = 0;
            radix.VisitInRange(range, value => radixChecksum += value);
            AssertEqual(expectedChecksum, radixChecksum, $"random RadixForge visit {iteration}");
            AssertEqual(expectedChecksum, dictionary.VisitInRange(query), $"random dictionary visit {iteration}");
            AssertEqual(expectedChecksum, sortedList.VisitInRange(query), $"random sorted-list visit {iteration}");
            AssertEqual(expectedChecksum, sortedSet.VisitInRange(query), $"random sorted-set visit {iteration}");
            AssertEqual(expectedChecksum, packed.VisitInRange(query), $"random packed visit {iteration}");
        }
    }

    private static void AssertEqual(long expected, long actual, string context)
    {
        if (expected != actual)
        {
            throw new InvalidOperationException(
                $"{context}: expected {expected}, found {actual}.");
        }
    }
}
