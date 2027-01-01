// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class PostingAndRangeRegressionTests
{
    [TestMethod]
    public void Trigrams_StayDistinctWithAllUtf16BitsAndRepeatedOccurrences()
    {
        // Include zeros, both surrogate halves, different high bytes, and alternating
        // first and third bytes that collide when a packed key simply folds in half.
        string[] grams = ["a0b", "b0a", "\0\0\0", "\0a\0", "a\0b", "\u0161\u0230\u0362",
            "\u0161\u0030\u0062", "\u0061\u0130\u0062", "\u0061\u0030\u0162", "\uD800x\uDC00", "😃a"];
        using var index = NewIndex();
        for (var i = 0; i < grams.Length; i++)
        {
            index.Upsert(i, grams[i] + "|" + grams[i]);
        }

        index.Compact();
        for (var i = 0; i < grams.Length; i++)
        {
            Check(index, grams[i], [i]);
        }
    }

    [TestMethod]
    public void SparseAndDensePostings_HandleWordEndsAndRepeatedReplacement()
    {
        foreach (var size in new[] { 1, 2, 63, 64, 65, 127, 128, 129, 256, 257 })
        {
            var cutoff = 2 * ((size + 63) / 64);
            foreach (var hits in new[] { 1, cutoff - 1, cutoff, cutoff + 1, size })
            {
                using var index = NewIndex();
                var visible = new Dictionary<int, string>();
                for (var i = 0; i < size; i++)
                {
                    index.Upsert(i, visible[i] = i >= size - hits ? "banana" : "orange");
                }

                index.Compact();
                foreach (var id in new[] { 0, 1, 62, 63, 64, 65, 126, 127, 128, size - 1 }.Distinct().Where(i => i < size))
                {
                    Assert.IsTrue(index.Remove(id));
                    Assert.IsFalse(index.Remove(id));
                    Assert.IsFalse(index.TryGetText(id, out _));
                    visible.Remove(id);
                    if ((id & 1) == 0)
                    {
                        Assert.IsTrue(index.TryAdd(id, "banana"));
                        Assert.IsFalse(index.Upsert(id, visible[id] = "kiwi"));
                    }
                }

                for (var pass = 0; pass < 2; pass++)
                {
                    Assert.AreEqual(visible.Count, index.Count);
                    foreach (var term in new[] { "", "a", "an", "ana", "ang", "iwi", "anan", "anana" })
                    {
                        var expected = visible.Where(p => p.Value.Contains(term, StringComparison.Ordinal))
                            .Select(p => p.Key).ToArray();
                        Check(index, term, expected);
                    }

                    var changes = index.Compact();
                    Assert.AreEqual(visible.Count, changes.IndexedCount);
                    Assert.AreEqual(0, index.PendingMutationCount);
                }
            }
        }
    }

    [TestMethod]
    public void Overlay_UsesTheConfiguredComparerAndCountsEachReplacedSlotOnce()
    {
        using var index = new AdaptiveGramIndex<string>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 }, StringComparer.OrdinalIgnoreCase);
        index.Upsert("Alpha", "before-abc");
        index.Upsert("Beta", "before-abc");
        index.Compact();
        Assert.IsFalse(index.Upsert("alpha", "during-abc"));
        Assert.IsFalse(index.Upsert("ALPHA", "after-xyz"));
        Assert.IsTrue(index.Remove("beta"));
        Assert.IsTrue(index.TryAdd("BETA", "new-xyz"));
        Assert.IsTrue(index.Remove("Beta"));
        Assert.IsTrue(index.Upsert("gamma", "added-abc"));
        Assert.AreEqual(2, index.PendingRemovalCount);
        Assert.AreEqual(2, index.PendingAdditionCount);
        Assert.AreEqual(1, index.CountContaining("abc"));
        Assert.AreEqual(1, index.CountContaining("xyz"));
        Assert.IsTrue(index.TryGetText("Alpha", out var text));
        Assert.AreEqual("after-xyz", text);
        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(1, 1, 1, 2), index.Compact());
        Assert.AreEqual(2, index.CountContaining(""));
        Assert.AreEqual(1, index.CountContaining("xyz"));
        index.Clear();
        Assert.AreEqual(0, index.CountContaining("xyz"));
    }

    [TestMethod]
    public void LongerQueries_VerifyCandidatesWhenFragmentsExistOutOfOrder()
    {
        using var index = NewIndex();
        for (var i = 0; i < 4096; i++)
        {
            index.Upsert(i, i switch
            {
                3 => "abcd-abc-bcd",
                9 => "bcd-abc",
                12 => "abc-bcd",
                14 => "aaa",
                _ => "unrelated",
            });
        }

        index.Compact();
        Check(index, "abcd", [3]);
        Check(index, "aaaa", []);
        index.Remove(3);
        index.Upsert(9, "abcd");
        Check(index, "abcd", [9]);
    }

    [TestMethod]
    public void ExactAndEmptyCountPaths_RespectCancellationAndReleaseReadLock()
    {
        using var index = NewIndex();
        for (var id = 0; id < 5000; id++) index.Upsert(id, "aaaa");
        index.Compact();
        var stop = new CancellationToken(true);
        foreach (var text in new[] { "", "aaa", "abs", "aaaa" })
        {
            Assert.ThrowsExactly<OperationCanceledException>(() => index.CountContaining(text, stop));
            Assert.ThrowsExactly<OperationCanceledException>(() => index.AnyContaining(text, stop));
        }

        Assert.ThrowsExactly<InvalidOperationException>(() =>
            index.VisitContaining("aaa", _ => throw new InvalidOperationException()));
        Assert.IsTrue(index.Remove(17));
        Assert.AreEqual(4999, index.CountContaining("aaa"));
        Assert.AreEqual(4999, index.CountContaining(""));
    }

    [TestMethod]
    public void RangeRanks_MatchOrdinalKeysAcrossCompressedBranchesAndMissingChildren()
    {
        string[] values = ["", "a", "a", "abc", "abc-long-stem-one", "abc-long-stem-two", "abz",
            "b", "b\0", "b\uFFFF", "\uD800x", "\uD800x", "\uD800y", "東京", "東京都"];
        string[] probes = [.. values, "aa", "ab", "abc-long", "abc-long-stem-", "abc-long-stem-one!",
            "abc-long-stem-three", "abd", "az", "c", "cc", "d", "da", "\uD800", "\uD800z"];
        var bounds = probes.Distinct().Order(StringComparer.Ordinal).ToArray();
        foreach (var mode in new[] { RadixIndexMutationMode.Direct, RadixIndexMutationMode.Buffered })
        {
            using var index = new RadixIndex<string, int>(RadixKeyCodecs.Utf16Ordinal,
                new RadixIndexOptions { MutationMode = mode, AutomaticCompactionThreshold = 0 });
            for (var i = 0; i < values.Length; i++) index.Add(values[i], i);
            index.Compact();
            Assert.IsTrue(index.Remove("a", 1));
            index.Add("abc-long-stem-one", 99);
            var active = Enumerable.Range(0, values.Length).Where(i => i != 1)
                .ToDictionary(i => i, i => values[i]);
            active.Add(99, "abc-long-stem-one");

            for (var lo = 0; lo < bounds.Length; lo++)
                for (var hi = lo; hi < bounds.Length; hi++)
                    for (var flags = 0; flags < 4; flags++)
                    {
                        var lower = bounds[lo];
                        var upper = bounds[hi];
                        var includeLower = (flags & 1) != 0;
                        var includeUpper = (flags & 2) != 0;
                        var range = RadixKeyRange.Between(lower, upper, includeLower, includeUpper);
                        var expected = active.Where(pair =>
                            (string.CompareOrdinal(pair.Value, lower) > 0 || (includeLower && pair.Value == lower)) &&
                            (string.CompareOrdinal(pair.Value, upper) < 0 || (includeUpper && pair.Value == upper)))
                            .Select(p => p.Key).ToArray();
                        Assert.AreEqual(expected.Length, index.CountInRange(range));
                        var visited = new List<int>();
                        Assert.AreEqual(expected.Length, index.VisitInRange(range, visited.Add));
                        CollectionAssert.AreEquivalent(expected, visited);
                    }
        }
    }

    [TestMethod]
    public void OrdinalEncoding_PreservesRawUtf16AtAllBlockSizes()
    {
        var codec = RadixKeyCodecs.Utf16Ordinal;
        var random = new Random(104);
        foreach (var length in Enumerable.Range(0, 70).Concat(new[] { 127, 128, 129, 1025 }))
        {
            var input = string.Create(length, random, static (span, rng) =>
            {
                for (var i = 0; i < span.Length; i++)
                {
                    span[i] = (char)rng.Next(65536);
                }
            });
            var required = checked(length * 2);
            var buffer = Enumerable.Repeat((byte)0xCC, required + 4).ToArray();
            Assert.AreEqual(required, codec.Encode(input, buffer.AsSpan(1)));
            Assert.AreEqual((byte)0xCC, buffer[0]);
            for (var i = 0; i < input.Length; i++)
            {
                Assert.AreEqual((byte)(input[i] >> 8), buffer[1 + (i * 2)]);
                Assert.AreEqual((byte)input[i], buffer[2 + (i * 2)]);
            }

            CollectionAssert.AreEqual(new byte[] { 0xCC, 0xCC, 0xCC }, buffer[(required + 1)..]);
            if (required > 0)
            {
                Assert.ThrowsExactly<ArgumentException>(() => codec.Encode(input, new byte[required - 1]));
            }
        }
    }

    [TestMethod]
    public void BulkCompaction_DoesNotChangeTheNextMutationBatch()
    {
        using var index = NewIndex();
        index.UpsertRange(Enumerable.Range(0, 12000).Select(i =>
            new KeyValuePair<int, string>(i, $"source-{i:D5}")));
        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(12000, 0, 0, 12000), index.Compact());
        for (int i = 0; i < 3000; i++)
        {
            Assert.IsFalse(index.Upsert(i, $"edited-{i:D5}"));
            Assert.IsTrue(index.Remove(i + 3000));
            Assert.IsTrue(index.TryAdd(i + 12000, $"new-{i:D5}"));
        }

        Assert.AreEqual(6000, index.CountContaining("sou"));
        Assert.AreEqual(3000, index.CountContaining("edi"));
        Assert.AreEqual(3000, index.CountContaining("new"));
        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(3000, 3000, 3000, 12000), index.Compact());
        Assert.AreEqual(6000, index.CountContaining("source-"));
        Assert.AreEqual(3000, index.CountContaining("edited-"));
        Assert.AreEqual(3000, index.CountContaining("new-"));
    }

    [TestMethod]
    public void WideBranches_CountFromEitherSideWithGapsAndRepeatedValues()
    {
        foreach (var mode in new[] { RadixIndexMutationMode.Direct, RadixIndexMutationMode.Buffered })
        {
            foreach (var size in new[] { 3, 12, 32, 100, 256 })
            {
                using var index = new RadixIndex<byte[], int>(RadixKeyCodecs.ByteArray,
                    new RadixIndexOptions { MutationMode = mode, AutomaticCompactionThreshold = 0 });
                // The parent is a terminal too. Its values must stay out of child totals.
                index.Add([31], -1);
                var keys = new List<int>();
                for (var i = 0; i < size; i++)
                {
                    var key = (byte)((i * 47 + 123) & 255);
                    for (var j = 0; j <= i % 3; j++)
                    {
                        index.Add([31, key], i);
                        keys.Add(key);
                    }

                    if (i % 7 == 0)
                    {
                        index.Add([31, key, 9], i);
                        keys.Add(key);
                    }
                }

                index.Compact();
                index.Add([31, 254], 1000);
                keys.Add(254);
                Assert.IsTrue(index.Remove([31, 123], 0));
                keys.Remove(123);
                for (var edge = 0; edge < 256; edge++)
                {
                    byte[] bound = [31, (byte)edge];
                    Assert.AreEqual(1 + keys.Count(k => k < edge),
                        index.CountInRange(RadixKeyRange.LessThan(bound)));
                    Assert.AreEqual(keys.Count(k => k >= edge),
                        index.CountInRange(RadixKeyRange.GreaterThanOrEqual(bound)));
                    var high = Math.Min(255, edge + 17);
                    Assert.AreEqual(keys.Count(k => k >= edge && k < high),
                        index.CountInRange(RadixKeyRange.Between(bound, new byte[] { 31, (byte)high },
                            includeUpperBound: false)));
                }
            }
        }
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(4)]
    [DataRow(63)]
    [DataRow(64)]
    [DataRow(192)]
    [DataRow(255)]
    [DataRow(256)]
    [DataRow(512)]
    public void LongerQueries_OneResultVerifiesTextAndHiddenSlotsBeforeReturning(int match)
    {
        using var index = NewIndex();
        for (var i = 0; i < 513; i++)
        {
            // The decoys have every gram, in the wrong order.
            index.Upsert(i, i == match ? "abcd" : i < 5 || i >= 256 ? "bcd-abc" : "unrelated");
        }

        index.Compact();
        Assert.IsTrue(index.AnyContaining("abcd"));
        CollectionAssert.AreEqual(new[] { match }, index.FindContaining<List<int>>("abcd", 1).ToArray());
        var visited = new List<int>();
        Assert.AreEqual(1, index.VisitContaining("abcd", visited.Add, 1));
        CollectionAssert.AreEqual(new[] { match }, visited);

        Assert.IsFalse(index.Upsert(match, "replaced"));
        Assert.IsFalse(index.AnyContaining("abcd"));
        Assert.AreEqual(0, index.VisitContaining("abcd", _ => Assert.Fail(), 1));
        Assert.IsTrue(index.TryAdd(600, "abcd"));
        CollectionAssert.AreEqual(new[] { 600 }, index.FindContaining<List<int>>("abcd", 1).ToArray());
        Assert.IsTrue(index.Remove(600));
        index.Compact();
        Assert.IsFalse(index.AnyContaining("abcd"));
        Assert.ThrowsExactly<OperationCanceledException>(() => index.AnyContaining("abcd", new CancellationToken(true)));
    }

    [TestMethod]
    public void LongerQueries_DenseProbeSkipsHiddenWordsAndHonorsLimits()
    {
        using var index = NewIndex();
        index.UpsertRange(Enumerable.Range(0, 1025).Select(i => (i, "aaaa")));
        index.Compact();
        for (var i = 0; i < 192; i++)
        {
            Assert.IsTrue(index.Remove(i));
        }

        var first = index.FindContaining<List<int>>("aaaa", 1).Single();
        Assert.IsGreaterThanOrEqualTo(192, first);
        var observed = new List<int>();
        Assert.AreEqual(1, index.VisitContaining("aaaa", observed.Add, 1));
        CollectionAssert.AreEqual(new[] { first }, observed);
        Assert.AreEqual(833, index.CountContaining("aaaa"));
        Assert.HasCount(5, index.FindContaining<List<int>>("aaaa", 5));
        Assert.IsFalse(index.AnyContaining("aaaaa"));
    }

    [TestMethod]
    [DataRow(255)]
    [DataRow(256)]
    [DataRow(4095)]
    public async Task Overlay_DrainAndRefillKeepHiddenCommittedRowsAndLiveEdits(int count)
    {
        using var index = NewIndex();
        index.Upsert(0, "original");
        index.Upsert(-1, "retained");
        index.Compact();
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < count; i++)
            {
                index.Upsert(i, "pending");
            }

            for (var i = 0; i < count; i++)
            {
                Assert.IsTrue(index.Remove(i));
                Assert.IsFalse(index.Remove(i));
            }

            Assert.AreEqual(0, index.PendingAdditionCount);
            Assert.IsFalse(index.AnyContaining("original"));
            Assert.IsFalse(index.AnyContaining("pending"));
            Check(index, "retained", [-1]);
            Assert.ThrowsExactly<OperationCanceledException>(() => index.CountContaining("absent", new CancellationToken(true)));
            Assert.IsTrue(index.TryAdd(42, "restored"));
            Check(index, "restored", [42]);
            await index.CompactAsync();
            Check(index, "restored", [42]);
            index.Clear();
            index.Upsert(-1, "retained");
            index.Compact();
        }
    }

    private static AdaptiveGramIndex<int> NewIndex() =>
        new(new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });

    private static void Check(AdaptiveGramIndex<int> index, string text, int[] expected)
    {
        Assert.AreEqual(expected.Length, index.CountContaining(text));
        Assert.AreEqual(expected.Length != 0, index.AnyContaining(text));
        CollectionAssert.AreEquivalent(expected, index.FindContaining<List<int>>(text).ToArray());
        var found = new List<int>();
        var visited = index.VisitContaining(text, found.Add, maxResults: 2);
        Assert.AreEqual(Math.Min(2, expected.Length), visited);
        Assert.AreEqual(visited, found.Distinct().Count());
        Assert.IsTrue(found.All(expected.Contains));
        Assert.HasCount(Math.Min(2, expected.Length), index.FindContaining<List<int>>(text, 2));
    }
}
