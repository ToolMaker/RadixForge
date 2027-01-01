// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

/// <summary>Release-only differential workload. No production code or shared test data.</summary>
internal sealed class SubstringReferenceValidator
{
    private static readonly string[] Alphabet =
        ["a", "b", "c", "-", "\0", "\ud800", "\udfff", "\ud801\udc28", "\ud83d\udc2f", "\u0301", "\u03c2", "j", "\u0153", "\u0001", "co", "10", "Z", "n"];

    private readonly Random random = new(4170520);
    private int queries;
    private int checks;

    public async Task RunAsync()
    {
        foreach (var ratio in new[] { .02, .5, .65, 1d })
        {
            foreach (var size in new[] { 63, 64, 65, 513, 3071 })
            {
                await VerifyMutationsAsync(ratio, size);
            }
        }

        Console.WriteLine($"Substring reference passed for {queries} queries and {checks} API checks.");
    }

    private async Task VerifyMutationsAsync(double ratio, int size)
    {
        using var index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0, ScanFallbackRatio = ratio });
        var rows = Enumerable.Range(0, size).ToDictionary(id => id, id => Value(id, 0));
        index.UpsertRange(rows);
        Verify(index, rows);
        index.Compact();
        Verify(index, rows);
        for (var round = 2; round < 6; round++)
        {
            for (var change = 0; change < Math.Max(size / 22, 3); change++)
            {
                var id = random.Next(size + 4);
                var value = Value(id, round);
                if (change % 7 == 1)
                {
                    if (index.Remove(id) != rows.Remove(id))
                    {
                        throw new InvalidOperationException($"Removal mismatch for {id} in round {round}.");
                    }
                }
                else
                {
                    if (index.Upsert(id, value) == rows.ContainsKey(id))
                    {
                        throw new InvalidOperationException($"Upsert mismatch for {id} in round {round}.");
                    }

                    rows[id] = value;
                }
            }

            if (round == 3)
            {
                var longer = new string('a', 1800) + "\ud800\0\udfff";
                index.Upsert(size + 12, longer);
                rows[size + 12] = longer;
                CheckQuery(index, rows, longer);
            }

            Verify(index, rows);
            if (round % 2 == 0)
            {
                await index.CompactAsync().WaitAsync(TimeSpan.FromSeconds(30));
            }
            else
            {
                index.Compact();
            }

            Verify(index, rows);
        }
    }

    private void Verify(AdaptiveGramIndex<int> index, Dictionary<int, string> rows)
    {
        if (index.Count != rows.Count)
        {
            throw new InvalidOperationException($"Expected {rows.Count} visible rows, got {index.Count}.");
        }

        string[] fixedQueries = ["", "\0", "\udfff", "co", "a", "a-b", "a-b-a-b", "bbb", "-common-\0-",
            "\ud801\udc28", "\ud800\ud800\ud800", "a\0c", "prefix", "123", "another", "not in this collection"];
        foreach (var query in fixedQueries)
        {
            CheckQuery(index, rows, query);
        }

        // Include the cutoffs for sparse intersections, bitmaps and sampled query planning.
        int[] lengths = [3, 4, 5, 7, 8, 9, 11, 47, 48, 49, 63, 64, 65, 66, 67, 68, 69, 99, 101, 127, 128, 129, 149, 152];
        foreach (var length in lengths)
        {
            var eligible = rows.Values.Where(t => t.Length >= Math.Max(60, length)).ToArray();
            if (eligible.Length == 0)
            {
                continue;
            }

            var text = eligible[random.Next(eligible.Length)];
            var query = text.Substring(random.Next(text.Length - length + 1), length);
            CheckQuery(index, rows, query);
            CheckQuery(index, rows, query[..(length / 2)] + "?" + query[(length / 2 + 1)..]);
            CheckQuery(index, rows, new string('a', length));
        }
    }

    private void CheckQuery(AdaptiveGramIndex<int> index, Dictionary<int, string> rows, string query)
    {
        queries++;
        var expected = rows.Where(p => p.Value.Contains(query, StringComparison.Ordinal)).Select(p => p.Key).ToHashSet();
        if (index.AnyContaining(query) != (expected.Count > 0) || index.CountContaining(query) != expected.Count)
        {
            throw new InvalidOperationException($"Wrong existence or count for reference query {queries}.");
        }

        checks += 2;
        foreach (var limit in new[] { int.MaxValue, 1, 7, 0 })
        {
            var count = Math.Min(limit, expected.Count);
            var found = index.FindContaining<List<int>>(query, limit);
            var visited = new List<int>();
            var total = index.VisitContaining(query, visited.Add, limit);
            if (found.Count != count || total != count || visited.Count != count ||
                !expected.IsSupersetOf(found) || !expected.IsSupersetOf(visited) ||
                found.Distinct().Count() != count || visited.Distinct().Count() != count)
            {
                throw new InvalidOperationException($"Result mismatch for reference query {queries} with limit {limit}.");
            }

            checks += 2;
        }
    }

    private string RandomText(int length) =>
        string.Concat(Enumerable.Range(0, length).Select(_ => Alphabet[random.Next(Alphabet.Length)]))[..length];

    private string Value(int id, int round) => ((id + round) % 13) switch
    {
        0 => new string('a', 101 + round) + "b",
        1 => RandomText(150 + round),
        2 => "shared prefix" + id % 31 + " " + RandomText(81),
        3 => "-common-\0-\udfff middle" + new string('\ud800', 66),
        4 => new string('c', id % 31),
        5 => RandomText(id % 5),
        6 => "\ud801\udc28\ud83d\udc2f test" + new string('a', 70),
        7 => string.Concat(Enumerable.Repeat("a-b-", 32)),
        _ => "another-" + id % 47 + "-common-\0-\udfff " + RandomText(id % 66)
    };
}
