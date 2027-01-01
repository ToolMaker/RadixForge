// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Tests;

[TestClass]
public sealed class CompactionPolicyTests
{
    [TestMethod]
    public void OneMoreReplacement_AtFormerBoundaryDoesNotForceARebuild()
    {
        var work = new CompactionWork(
            TargetRows: 100_000, EditedSlots: 50_000, SourceWindows: 4_810_000,
            TargetWindows: 4_810_000, EditedWindows: 2_405_000, DistinctPostings: 4_862, ReuseKeys: true);
        Assert.IsTrue(work.PreferPatch(long.MaxValue));
        Assert.IsTrue((work with { EditedSlots = 50_002, EditedWindows = 2_405_100 }).PreferPatch(long.MaxValue));
        Assert.IsFalse((work with { EditedSlots = 200_000, EditedWindows = 9_620_000 }).PreferPatch(long.MaxValue));
    }

    [TestMethod]
    public void SameEditCount_CanChooseEitherPathBasedOnTextAndDistribution()
    {
        var common = new CompactionWork(8192, 8192, 580000, 580000, 580000, 250, true);
        var diverse = common with { DistinctPostings = 64_000 };
        Assert.IsTrue(common.PreferPatch(long.MaxValue));
        Assert.IsFalse(diverse.PreferPatch(long.MaxValue));
        Assert.IsTrue((diverse with { EditedWindows = 200_000 }).PreferPatch(long.MaxValue));
        Assert.IsFalse((common with { EditedWindows = 980_000 }).PreferPatch(long.MaxValue));
    }

    [TestMethod]
    public void MemoryPressure_FavorsSharingOnlyWhenTheChangeMapIsCheap()
    {
        var shared = new CompactionWork(100_000, 120_000, 4_810_000, 4_810_000, 5_772_000, 4862, true);
        Assert.IsFalse(shared.PreferPatch(long.MaxValue));
        Assert.IsTrue(shared.PreferPatch(1024));
        var sparse = new CompactionWork(8192, 5800, 580000, 580000, 406000, 64500, true);
        Assert.IsTrue(sparse.PreferPatch(long.MaxValue));
        Assert.IsFalse(sparse.PreferPatch(1024));
        Assert.IsFalse(default(CompactionWork).PreferPatch(0));
    }

    [TestMethod]
    public void AlternatingShapes_PreserveEverySlotAndHandleLargeChanges()
    {
        using var index = new AdaptiveGramIndex<int>(new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });
        var data = Enumerable.Range(0, 4096).ToDictionary(i => i, i => $"entry-{i:D6}-common");
        index.UpsertRange(data);
        index.Compact();
        for (var round = 0; round < 12; round++)
        {
            var changeCount = (round % 4) switch { 0 => 1024, 1 => 1025, 2 => 2400, _ => 96 };
            for (var i = 0; i < changeCount; i++)
            {
                var key = (i * 919 + 7) % 4096;
                data[key] = (round % 4) switch
                {
                    0 => "a",
                    1 => new string('z', 180) + $"mixed-{key}",
                    2 => $"New item {key:X8}\0shared",
                    _ => string.Empty
                };
                index.Upsert(key, data[key]);
            }

            for (var i = 0; i < 65; i++)
            {
                var key = (i * 71 + round) % 4096;
                if (round % 2 == 0)
                {
                    Assert.AreEqual(data.Remove(key), index.Remove(key));
                }
                else
                {
                    index.Upsert(key, data[key] = "boundary-text");
                }
            }

            Assert.AreEqual(data.Count, index.Compact().IndexedCount);
            foreach (var needle in new[] { "common", "entry-", "zzz", "mixed", "\0sh", "shared", "text", "a", "" })
            {
                var matches = data.Where(x => x.Value.Contains(needle, StringComparison.Ordinal)).Select(x => x.Key);
                CollectionAssert.AreEquivalent(matches.ToArray(), index.FindContaining<List<int>>(needle).ToArray());
            }
        }
    }

    [TestMethod]
    public async Task SharedSuffix_GrowsAndShrinksWithHiddenRunsAtWordBoundaries()
    {
        using var index = new AdaptiveGramIndex<int>(new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });
        var rows = new Dictionary<int, string>();
        const int original = 8192;
        Append(original);
        index.Compact();
        Verify();

        foreach (var count in new[] { 1, 63, 64, 65, 511 })
        {
            Append(original + count);
            await index.CompactAsync();
            Verify();
            for (var i = original; i < original + count; i++)
            {
                Assert.IsTrue(index.Remove(i));
                Assert.IsTrue(rows.Remove(i));
            }

            Verify();
            index.Compact();
            Verify();
        }

        // An edit crossing the old end grows the entire rewritten suffix.
        for (var i = original - 128; i < original; i++)
            index.Upsert(i, rows[i] = i % 16 == 0 ? "xyz abc" : "abc");
        Append(original + 257);
        index.Compact();
        Verify();
        for (var i = original - 65; i < original + 257; i++)
            index.Upsert(i, rows[i] = "changed");
        Verify();
        await index.CompactAsync();
        Verify();

        void Append(int end)
        {
            for (var i = rows.Count; i < end; i++)
                index.Upsert(i, rows[i] = (i & 63) == 0 ? "xyz abc" : "abc");
        }

        void Verify()
        {
            Assert.AreEqual(rows.Count, index.Count);
            foreach (var needle in new[] { "xyz", "abc", "xyz a", "cha", "ged" })
            {
                var expected = rows.Where(row => row.Value.Contains(needle, StringComparison.Ordinal))
                    .Select(row => row.Key).ToArray();
                Assert.AreEqual(expected.Length, index.CountContaining(needle));
                Assert.AreEqual(expected.Length != 0, index.AnyContaining(needle));
                CollectionAssert.AreEquivalent(expected, index.FindContaining<List<int>>(needle).ToArray());
            }
        }
    }

    [TestMethod]
    public void SelectiveQueries_VerifyRareAndOutOfOrderCandidatesEvenWhenSkippingLongPostings()
    {
        using var index = new AdaptiveGramIndex<int>(new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });
        // Of the 32 rows with both rare grams only one has the full needle.
        // The third gram appears in more than eight times as many rows.
        for (var i = 0; i < 16384; i++)
        {
            var text = i switch
            {
                0 => "abcde",
                < 32 => "bcd-abc",
                < 360 => "cde",
                _ => "other text"
            };
            index.Upsert(i, text);
        }

        index.Compact();
        Assert.AreEqual(1, index.CountContaining("abcde"));
        Assert.AreEqual(0, index.FindContaining<List<int>>("abcde", 1).Single());
        index.Upsert(0, "abc-bcd-cde");
        Assert.IsFalse(index.AnyContaining("abcde"));
        index.Upsert(31, "abcde");
        Assert.AreEqual(31, index.FindContaining<List<int>>("abcde").Single());
        index.Compact();
        Assert.AreEqual(31, index.FindContaining<List<int>>("abcde").Single());
    }

    [TestMethod]
    public async Task ConsecutiveEdits_PreserveSparseIntersectionsAcrossMovesAndBitmapConversion()
    {
        using var index = new AdaptiveGramIndex<int>(new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });
        const int size = 8192;
        var rows = Enumerable.Range(0, size).ToDictionary(i => i, i => Value(i, 0));
        index.UpsertRange(rows);
        index.Compact();

        // Each rare trigram initially occurs 128 to 192 times, below the 256-slot
        // bitmap crossover. Edit the same interval, expand it, move it and then
        // replace every match in just one of the intervals.
        foreach (var (start, length, shift) in new[]
        {
            (2048, 256, 1), (2048, 256, 2), (1920, 512, 3), (2048, 64, 4),
            (0, 256, 5), (size - 128, 128, 6), (size - 128, 128, -1)
        })
        {
            for (var i = start; i < start + length; i++)
                index.Upsert(i, rows[i] = shift < 0 ? "plain text" : Value(i, shift));
            Verify();
            await index.CompactAsync();
            Verify();
        }

        for (var i = 0; i < 512; i++)
            index.Upsert(i, rows[i] = "xyzabc|xyzabc");
        index.Compact();
        Verify();
        for (var i = 0; i < 512; i++)
            index.Upsert(i, rows[i] = Value(i, 1));
        index.Compact();
        Verify();

        for (var i = 1024; i < 1280; i++)
            index.Upsert(i, rows[i] = Value(i, 2));
        await index.CompactAsync();
        for (var i = 0; i < size; i += 37)
            Assert.AreEqual(rows.Remove(i), index.Remove(i));
        Verify();
        index.Compact();
        Verify();

        static string Value(int i, int shift) => ((i + shift) % 128) switch
        {
            0 or 64 => "xyzabc|xyzabc",
            32 => "xyz-x",
            96 => "lyzabc",
            _ => "plain text"
        };

        void Verify()
        {
            Assert.AreEqual(rows.Count, index.Count);
            foreach (var query in new[] { "xyz", "yza", "abc", "xyza", "yzabc", "xyzabc", "xyzabc|xyz", "plain" })
            {
                var expected = rows.Where(row => row.Value.Contains(query, StringComparison.Ordinal))
                    .Select(row => row.Key).ToHashSet();
                Assert.AreEqual(expected.Count, index.CountContaining(query), query);
                Assert.AreEqual(expected.Count != 0, index.AnyContaining(query), query);
                var found = index.FindContaining<List<int>>(query);
                Assert.HasCount(expected.Count, found, query);
                Assert.IsTrue(expected.SetEquals(found), query);
                var visited = new HashSet<int>();
                Assert.AreEqual(17, index.VisitContaining(query, key => Assert.IsTrue(visited.Add(key)), 17));
                Assert.IsTrue(visited.IsSubsetOf(expected), query);
                Assert.IsTrue(index.FindContaining<List<int>>(query, 11).All(expected.Contains), query);
            }
        }
    }
}
