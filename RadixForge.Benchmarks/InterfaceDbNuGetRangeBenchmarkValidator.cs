// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Diagnostics;

namespace RadixForge.Benchmarks;

internal static class InterfaceDbNuGetRangeBenchmarkValidator
{
    public static void Run()
    {
        foreach (var distinctValueCount in new[]
                 {
                     InterfaceDbRangeBenchmarkData.AgeDistinctValueCount,
                     257,
                     InterfaceDbRangeBenchmarkData.EntryCount
                 })
        {
            ValidateDeterministic(distinctValueCount);
        }

        ValidateRandomized();
        Console.WriteLine("NuGet range benchmark adapters passed correctness validation.");
    }

    private static void ValidateDeterministic(int distinctValueCount)
    {
        var entries = InterfaceDbRangeBenchmarkData.CreateEntries(distinctValueCount);
        var replacements = InterfaceDbRangeBenchmarkData.CreateReplacements(
            entries,
            distinctValueCount);
        var state = entries.ToDictionary(
            static entry => entry.PhysicalKey,
            static entry => entry.Value,
            StringComparer.Ordinal);
        var indexes = BuildIndexes(entries);
        var queries = CreateValidationQueries(distinctValueCount);

        ValidateIndexes($"{distinctValueCount} distinct, initial", state, indexes, queries);
        foreach (var replacement in replacements)
        {
            foreach (var index in indexes)
            {
                AssertTrue(Remove(index, replacement.OldEntry), "replacement removal");
                AssertTrue(Add(index, replacement.NewEntry), "replacement addition");
            }

            state[replacement.NewEntry.PhysicalKey] = replacement.NewEntry.Value;
        }

        ValidateIndexes($"{distinctValueCount} distinct, updated", state, indexes, queries);
        foreach (var index in indexes)
        {
            var first = replacements[0].NewEntry;
            AssertFalse(Add(index, first), "duplicate addition");
            AssertTrue(Remove(index, first), "existing removal");
            AssertFalse(Remove(index, first), "duplicate removal");
            AssertTrue(Add(index, first), "removed entry restore");
        }
    }

    private static void ValidateRandomized()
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
        var indexes = BuildIndexes(entries);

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
            foreach (var index in indexes)
            {
                AssertTrue(Remove(index, oldEntry), $"random removal {iteration}");
                AssertTrue(Add(index, newEntry), $"random addition {iteration}");
            }

            state[physicalKey] = newValue;
            if (iteration % 50 == 0)
            {
                ValidateIndexes(
                    $"random iteration {iteration}",
                    state,
                    indexes,
                    [CreateRandomQuery(random, distinctValueCount)]);
            }
        }
    }

    private static object[] BuildIndexes(InterfaceDbRangeEntry[] entries)
        =>
        [
            new InterfaceDbC5RangeIndex(entries),
            new InterfaceDbKaosRangeIndex(entries),
            new InterfaceDbDevAmRangeIndex(entries),
            new InterfaceDbLargeCollectionsRangeIndex(entries),
            new InterfaceDbAkadeRangeIndex(entries)
        ];

    private static void ValidateIndexes(
        string context,
        IReadOnlyDictionary<string, int> state,
        IEnumerable<object> indexes,
        IEnumerable<InterfaceDbRangeQuery> queries)
    {
        foreach (var index in indexes)
        {
            AssertEqual(state.Count, GetCount(index), $"{context}: {index.GetType().Name} total");
        }

        var queryIndex = 0;
        foreach (var query in queries)
        {
            var expected = state
                .Where(pair => query.Contains(pair.Value))
                .Select(static pair => pair.Key)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var index in indexes)
            {
                AssertEqual(
                    expected.Count,
                    Estimate(index, query),
                    $"{context}: {index.GetType().Name} estimate {queryIndex}");
                var actual = Search(index, query);
                if (!expected.SetEquals(actual))
                {
                    throw new InvalidOperationException(
                        $"{context}: {index.GetType().Name} search {queryIndex} " +
                        $"expected {expected.Count}, found {actual.Count}.");
                }
            }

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
            InterfaceDbRangeQuery.Between(maximum + 1, maximum + 10),
            InterfaceDbRangeQuery.Between(int.MinValue, int.MaxValue),
            InterfaceDbRangeQuery.Between(minimum, minimum),
            InterfaceDbRangeQuery.Between(maximum, maximum)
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
            InterfaceDbC5RangeIndex c5 => c5.Count,
            InterfaceDbKaosRangeIndex kaos => kaos.Count,
            InterfaceDbDevAmRangeIndex devAm => devAm.Count,
            InterfaceDbLargeCollectionsRangeIndex largeCollections => largeCollections.Count,
            InterfaceDbAkadeRangeIndex akade => akade.Count,
            _ => throw new UnreachableException()
        };

    private static bool Add(object index, InterfaceDbRangeEntry entry)
        => index switch
        {
            InterfaceDbC5RangeIndex c5 => c5.Add(entry),
            InterfaceDbKaosRangeIndex kaos => kaos.Add(entry),
            InterfaceDbDevAmRangeIndex devAm => devAm.Add(entry),
            InterfaceDbLargeCollectionsRangeIndex largeCollections => largeCollections.Add(entry),
            InterfaceDbAkadeRangeIndex akade => akade.Add(entry),
            _ => throw new UnreachableException()
        };

    private static bool Remove(object index, InterfaceDbRangeEntry entry)
        => index switch
        {
            InterfaceDbC5RangeIndex c5 => c5.Remove(entry),
            InterfaceDbKaosRangeIndex kaos => kaos.Remove(entry),
            InterfaceDbDevAmRangeIndex devAm => devAm.Remove(entry),
            InterfaceDbLargeCollectionsRangeIndex largeCollections => largeCollections.Remove(entry),
            InterfaceDbAkadeRangeIndex akade => akade.Remove(entry),
            _ => throw new UnreachableException()
        };

    private static int Estimate(object index, InterfaceDbRangeQuery query)
        => index switch
        {
            InterfaceDbC5RangeIndex c5 => c5.EstimateCount(query),
            InterfaceDbKaosRangeIndex kaos => kaos.EstimateCount(query),
            InterfaceDbDevAmRangeIndex devAm => devAm.EstimateCount(query),
            InterfaceDbLargeCollectionsRangeIndex largeCollections => largeCollections.EstimateCount(query),
            InterfaceDbAkadeRangeIndex akade => akade.EstimateCount(query),
            _ => throw new UnreachableException()
        };

    private static HashSet<string> Search(object index, InterfaceDbRangeQuery query)
        => index switch
        {
            InterfaceDbC5RangeIndex c5 => c5.Search(query),
            InterfaceDbKaosRangeIndex kaos => kaos.Search(query),
            InterfaceDbDevAmRangeIndex devAm => devAm.Search(query),
            InterfaceDbLargeCollectionsRangeIndex largeCollections => largeCollections.Search(query),
            InterfaceDbAkadeRangeIndex akade => akade.Search(query),
            _ => throw new UnreachableException()
        };

    private static void AssertEqual(int expected, int actual, string context)
    {
        if (expected != actual)
        {
            throw new InvalidOperationException($"{context}: expected {expected}, found {actual}.");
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
