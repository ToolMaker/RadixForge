// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class CompetitiveBenchmarkValidator
{
    public static void Run()
    {
        foreach (var comparison in new[]
                 {
                     StringComparison.Ordinal,
                     StringComparison.OrdinalIgnoreCase
                 })
        {
            ValidateReads(comparison);
            ValidateBuilds(comparison);
        }

        ValidateMutations();

        Console.WriteLine("Competitive benchmark validation passed.");
    }

    private static void ValidateBuilds(StringComparison comparison)
    {
        var benchmark = new CompetitiveBuildBenchmarks { Comparison = comparison };
        benchmark.Setup();

        AssertEqual(50_000, benchmark.Build_RadixForgeBuffered(), comparison, "build RadixForge buffered");
        try
        {
            AssertEqual(50_000, benchmark.Build_RadixForgeDirect(), comparison, "build RadixForge direct");
        }
        finally
        {
            benchmark.Cleanup();
        }

        AssertEqual(50_000, benchmark.Build_KTrie(), comparison, "build KTrie");
        AssertEqual(50_000, benchmark.Build_PrefixLookup(), comparison, "build PrefixLookup");
        AssertEqual(50_000, benchmark.Build_Dictionary(), comparison, "build dictionary");
        AssertEqual(50_000, benchmark.Build_SortedArray(), comparison, "build sorted array");
    }

    private static void ValidateReads(StringComparison comparison)
    {
        var benchmark = new CompetitiveReadBenchmarks { Comparison = comparison };
        benchmark.Setup();
        try
        {
            benchmark.ValidateResults();
            var expectedExact = benchmark.Exact_RadixForge();
            AssertEqual(expectedExact, benchmark.Exact_KTrie(), comparison, "exact KTrie");
            AssertEqual(expectedExact, benchmark.Exact_PrefixLookup(), comparison, "exact PrefixLookup");
            AssertEqual(expectedExact, benchmark.Exact_Dictionary(), comparison, "exact dictionary");
            AssertEqual(expectedExact, benchmark.Exact_SortedArray(), comparison, "exact sorted array");

            var expectedNarrowPrefix = benchmark.Prefix50_RadixForge();
            AssertEqual(expectedNarrowPrefix, benchmark.Prefix50_KTrie(), comparison, "prefix-50 KTrie");
            AssertEqual(expectedNarrowPrefix, benchmark.Prefix50_PrefixLookup(), comparison, "prefix-50 PrefixLookup");
            AssertEqual(expectedNarrowPrefix, benchmark.Prefix50_SortedArray(), comparison, "prefix-50 sorted array");
            AssertEqual(expectedNarrowPrefix, benchmark.Prefix50_ListScan(), comparison, "prefix-50 list scan");
            AssertEqual(5_000, benchmark.Prefix50CountOnly_RadixForge(), comparison, "prefix-50 count");

            var expectedBroadPrefix = benchmark.Prefix5000_RadixForge();
            AssertEqual(expectedBroadPrefix, benchmark.Prefix5000_KTrie(), comparison, "prefix-5000 KTrie");
            AssertEqual(expectedBroadPrefix, benchmark.Prefix5000_PrefixLookup(), comparison, "prefix-5000 PrefixLookup");
            AssertEqual(expectedBroadPrefix, benchmark.Prefix5000_SortedArray(), comparison, "prefix-5000 sorted array");
            AssertEqual(expectedBroadPrefix, benchmark.Prefix5000_ListScan(), comparison, "prefix-5000 list scan");
        }
        finally
        {
            benchmark.Cleanup();
        }
    }

    private static void ValidateMutations()
    {
        var benchmark = new CompetitiveMutationBenchmarks();
        benchmark.SetupData();

        benchmark.ResetIndexes();
        try
        {
            AssertEqual(50_000, benchmark.Replace5000_RadixForgeBuffered(), StringComparison.Ordinal, "mutation RadixForge buffered");
        }
        finally
        {
            benchmark.CleanupIndexes();
        }

        benchmark.ResetIndexes();
        try
        {
            AssertEqual(50_000, benchmark.Replace5000_RadixForgeAutomatic(), StringComparison.Ordinal, "mutation RadixForge automatic");
        }
        finally
        {
            benchmark.CleanupIndexes();
        }

        benchmark.ResetIndexes();
        try
        {
            AssertEqual(50_000, benchmark.Replace5000_RadixForgeDirect(), StringComparison.Ordinal, "mutation RadixForge direct");
            benchmark.ValidateDirect();
        }
        finally
        {
            benchmark.CleanupIndexes();
        }

        benchmark.ResetIndexes();
        try
        {
            AssertEqual(50_000, benchmark.Replace5000_KTrie(), StringComparison.Ordinal, "mutation KTrie");
            benchmark.ValidateKTrie();
        }
        finally
        {
            benchmark.CleanupIndexes();
        }

        benchmark.ResetIndexes();
        try
        {
            AssertEqual(50_000, benchmark.Replace5000_Dictionary(), StringComparison.Ordinal, "mutation dictionary");
            benchmark.ValidateDictionary();
        }
        finally
        {
            benchmark.CleanupIndexes();
        }
    }

    private static void AssertEqual(
        int expected,
        int actual,
        StringComparison comparison,
        string operation)
    {
        if (expected != actual)
        {
            throw new InvalidOperationException(
                $"{comparison} {operation}: expected {expected}, found {actual}.");
        }
    }
}
