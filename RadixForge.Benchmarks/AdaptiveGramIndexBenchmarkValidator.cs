// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal static class AdaptiveGramIndexBenchmarkValidator
{
    public static void Run()
    {
        ValidateTimedWorkloads();
        var values = AdaptiveGramBenchmarkData.CreateValues(10_000);
        using var index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });
        index.UpsertRange(values.Select(static (text, id) =>
            new KeyValuePair<int, string>(id, text)));
        index.Compact();

        ValidateQueries(index, values);

        index.Upsert(42, "replacement-with-unique-marker");
        values[42] = "replacement-with-unique-marker";
        index.Remove(43);
        values[43] = string.Empty;
        ValidateQueries(index, values, removedId: 43);

        index.Compact();
        ValidateQueries(index, values, removedId: 43);
        Console.WriteLine("Adaptive gram benchmark validation passed.");
    }

    private static void ValidateTimedWorkloads()
    {
        var benchmarks = new AdaptiveGramIndexBenchmarks();
        benchmarks.Setup();
        try
        {
            Check(benchmarks.ScanRare(), benchmarks.AdaptiveRare(), 1);
            Check(benchmarks.ScanOnePercent(), benchmarks.AdaptiveOnePercent(), 1_000);
            Check(benchmarks.ScanNinePercent(), benchmarks.AdaptiveNinePercent(), 9_000);
            Check(benchmarks.ScanBroad(), benchmarks.AdaptiveBroadFallback(), 100_000);
            Check(benchmarks.ScanTwoCharacter(), benchmarks.AdaptiveTwoCharacterFallback(), 100_000);
        }
        finally
        {
            benchmarks.Cleanup();
        }

        static void Check(int scanned, int indexed, int expected)
        {
            if (scanned != expected || indexed != expected)
            {
                throw new InvalidOperationException(
                    $"Expected {expected} substring hits, observed {scanned} scanned and {indexed} indexed.");
            }
        }
    }

    private static void ValidateQueries(
        AdaptiveGramIndex<int> index,
        IReadOnlyList<string> values,
        int removedId = -1)
    {
        string[] queries =
        [
            string.Empty,
            "o",
            AdaptiveGramBenchmarkData.TwoCharacterNeedle,
            "record",
            AdaptiveGramBenchmarkData.OnePercentNeedle,
            AdaptiveGramBenchmarkData.NinePercentNeedle,
            "unique-marker",
            "definitely-absent"
        ];

        foreach (var query in queries)
        {
            var expected = values
                .Select(static (value, id) => new KeyValuePair<int, string>(id, value))
                .Where(pair => pair.Key != removedId
                    && pair.Value.Contains(query, StringComparison.Ordinal))
                .Select(static pair => pair.Key)
                .Order()
                .ToArray();
            var actual = index.FindContaining<List<int>>(query).Order().ToArray();
            if (!actual.SequenceEqual(expected))
            {
                throw new InvalidOperationException(
                    $"Adaptive gram validation failed for '{query}': "
                    + $"expected {expected.Length}, actual {actual.Length}.");
            }
        }
    }
}
