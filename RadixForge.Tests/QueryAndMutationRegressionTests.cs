// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Reflection;

namespace RadixForge.Tests;

[TestClass]
public sealed class QueryAndMutationRegressionTests
{
    private static readonly AdaptiveGramIndexOptions Manual = new() { AutomaticCompactionThreshold = 0 };

    [TestMethod]
    public async Task PostingComparer_SurvivesEmptyBuildPatchAndBackgroundReplacement()
    {
        using var index = new AdaptiveGramIndex<int>(Manual);
        var comparer = PostingComparer(index);
        var key = new AdaptiveGramIndex<int>.Trigram(0x123400456789abUL);
        Assert.AreEqual(HashCode.Combine(0x123400u, 0x456789abu), comparer.GetHashCode(key));
        index.UpsertRange(Enumerable.Range(0, 1024).Select(i => (i, $"row-{i:D4}-\u0000\ud800A")));
        index.Compact();
        Assert.AreSame(comparer, PostingComparer(index));
        index.Upsert(7, "changed \ud800B\0");
        index.Compact();
        Assert.AreSame(comparer, PostingComparer(index));
        Assert.AreEqual(1023, index.CountContaining("\u0000\ud800A"));
        Assert.AreEqual(7, index.FindContaining("\ud800B\0").Single());

        index.Upsert(42, "new text");
        await index.CompactAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreSame(comparer, PostingComparer(index));
        Assert.AreEqual(42, index.FindContaining("new text").Single());
        index.Clear();
        Assert.AreSame(comparer, PostingComparer(index));
    }

    [TestMethod]
    public void FailedReplacement_PreservesCommittedSlotAndCountUntilSuccessfulRetry()
    {
        var comparer = new ThrowOnWrite();
        using var index = new AdaptiveGramIndex<int>(Manual, comparer);
        index.Upsert(1, "initial value");
        index.Upsert(2, "other text");
        index.Compact();
        index.Upsert(2, "prior pending edit");
        var pending = index.PendingMutationCount;
        comparer.FailSecondHash(1);
        Assert.ThrowsExactly<InvalidOperationException>(() => index.Upsert(1, "replacement"));
        Assert.AreEqual(pending, index.PendingMutationCount);
        Assert.AreEqual(2, index.Count);
        Assert.HasCount(2, index.FindContaining(""));
        Assert.IsTrue(index.TryGetText(1, out var text));
        Assert.AreEqual("initial value", text);
        Assert.IsTrue(index.AnyContaining("initial"));
        Assert.IsTrue(index.AnyContaining("prior"));
        Assert.IsFalse(index.AnyContaining("replacement"));
        index.Compact();
        Assert.AreEqual(1, index.CountContaining("initial"));
        Assert.IsFalse(index.Upsert(1, "replacement"));
        index.Compact();
        Assert.AreEqual(1, index.CountContaining("replacement"));
    }

    [TestMethod]
    public void Capacity_UsesNetNewIdentitiesBeforeStartingTheBatch()
    {
        using var index = new AdaptiveGramIndex<string>(Manual, StringComparer.OrdinalIgnoreCase);
        index.Upsert("old", "before");
        index.Compact();
        // Simulate the count boundary without constructing billions of rows.
        var count = index.GetType().GetField("_count", BindingFlags.NonPublic | BindingFlags.Instance)!;
        count.SetValue(index, int.MaxValue - 1);
        Assert.ThrowsExactly<InvalidOperationException>(() => index.UpsertRange(
            new[] { ("old", "would change"), ("new", "one"), ("other", "two") }));
        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.IsTrue(index.AnyContaining("before"));
        Assert.AreEqual(3, index.UpsertRange(new[] { ("old", "after"), ("new", "one"), ("NEW", "two") }));
        Assert.AreEqual(int.MaxValue, index.Count);
        Assert.IsFalse(index.Upsert("OLD", "replacement"));
        Assert.IsFalse(index.TryAdd("NEW", "duplicate"));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.TryAdd("another", "three"));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.Upsert("another", "three"));
        Assert.IsTrue(index.AnyContaining("replacement"));
        Assert.IsTrue(index.AnyContaining("two"));
        Assert.IsFalse(index.AnyContaining("three"));
    }

    [TestMethod]
    public void BufferedCapacity_NeverAddsTwoUnfilteredTotalsInAnInt()
    {
        Assert.AreEqual(int.MaxValue, RadixIndex<int, int>.VisibleCount(int.MaxValue, 1, 1));
        Assert.AreEqual(1, RadixIndex<int, int>.VisibleCount(int.MaxValue, 1, int.MaxValue));
        Assert.AreEqual(int.MaxValue, RadixIndex<int, int>.SnapshotCapacity(int.MaxValue, 1, int.MaxValue));
        Assert.AreEqual(200, RadixIndex<int, int>.SnapshotCapacity(100, 125, 25));
        Assert.ThrowsExactly<OverflowException>(() => RadixIndex<int, int>.VisibleCount(int.MaxValue, 1, 0));
    }

    [TestMethod]
    public void RepeatedBuilds_KeepDistinctWindowsAndClearCachedPostings()
    {
        // Exercise the boundaries of the build cache and reuse its pooled
        // storage with a different number and distribution of slots.
        string[] texts = ["\0\0\0", "\0\0\u1000", "\0\0\u2000", "\0\0\u3000"];
        using var index = new AdaptiveGramIndex<int>(Manual);
        foreach (var size in new[] { 1, 255, 256, 257, 4095, 4096, 4097, 200, 17 })
        {
            index.Clear();
            index.UpsertRange(Enumerable.Range(0, size).Select(i => (i, texts[(i + size) % texts.Length])));
            index.Compact();
            for (var key = 0; key < texts.Length; key++)
            {
                var expected = Enumerable.Range(0, size).Where(i => (i + size) % texts.Length == key);
                AssertMatches(index, texts[key], expected.ToArray());
            }
        }
    }

    [TestMethod]
    [DataRow(4)]
    [DataRow(2048)]
    public void SharedSingletons_DetachIndependentlyInBuildAndPatch(int rows)
    {
        using var index = new AdaptiveGramIndex<int>(Manual);
        index.UpsertRange(Enumerable.Range(0, rows).Select(i => (i, "common filler")));
        index.Upsert(0, "\0\0\0\0abcabcxyz");
        index.Upsert(1, "abcabc");
        index.Upsert(2, "xyz");
        index.Compact();
        AssertMatches(index, "\0\0\0", [0]);
        AssertMatches(index, "abc", [0, 1]);
        AssertMatches(index, "xyz", [0, 2]);
        AssertMatches(index, "cab", [0, 1]);
        AssertMatches(index, "cxy", [0]);
        AssertMatches(index, "abs", []);

        index.Upsert(0, "defdefghi");
        index.Upsert(1, "ghi");
        index.Upsert(2, "def");
        index.Compact();
        AssertMatches(index, "abc", []);
        AssertMatches(index, "def", [0, 2]);
        AssertMatches(index, "ghi", [0, 1]);
        AssertMatches(index, "fde", [0]);
        AssertMatches(index, "efg", [0]);
    }

    [TestMethod]
    public void IdentityReuse_RequiresUnchangedMembershipAndInterchangeableValues()
    {
        using var index = new AdaptiveGramIndex<int>(Manual);
        index.UpsertRange(Enumerable.Range(0, 2048).Select(i => (i, "ordinary document")));
        index.Compact();
        index.Upsert(42, "replacement");
        index.Compact();
        AssertMatches(index, "replacement", [42]);
        Assert.IsTrue(index.Remove(42));
        index.Upsert(3000, "new identity");
        index.Compact();
        AssertMatches(index, "new identity", [3000]);
        Assert.IsFalse(index.TryGetText(42, out _));
        Assert.AreEqual(2048, index.Count);

        var absolute = EqualityComparer<int>.Create(
            (x, y) => Math.Abs(x) == Math.Abs(y), x => Math.Abs(x));
        using var custom = new AdaptiveGramIndex<int>(Manual, absolute);
        custom.UpsertRange(Enumerable.Range(0, 2048).Select(i => (i, "ordinary document")));
        custom.Compact();
        Assert.IsFalse(custom.Upsert(-42, "negative"));
        custom.Compact();
        AssertMatches(custom, "negative", [-42]);

        // Decimal equality ignores scale, but callers can observe it on the result.
        using var decimals = new AdaptiveGramIndex<decimal>(Manual);
        decimals.UpsertRange(Enumerable.Range(0, 2048).Select(i => ((decimal)i, "ordinary document")));
        decimals.Compact();
        Assert.IsFalse(decimals.Upsert(42.00m, "scaled"));
        decimals.Compact();
        var actual = decimals.FindContaining("scaled").Single();
        CollectionAssert.AreEqual(decimal.GetBits(42.00m), decimal.GetBits(actual));
    }

    [TestMethod]
    public async Task LongerPendingText_RemainsVisibleAcrossPatchesAndClear()
    {
        using var index = new AdaptiveGramIndex<int>(Manual);
        index.UpsertRange(Enumerable.Range(0, 2048).Select(i => (i, "original text in each document")));
        index.Compact();
        var longer = new string('x', 1024) + "\0\udfff";
        index.Upsert(7, longer);
        AssertMatches(index, longer, [7]);
        index.Compact();
        AssertMatches(index, longer, [7]);
        index.Upsert(9, longer + "suffix");
        await index.CompactAsync().WaitAsync(TimeSpan.FromSeconds(10));
        AssertMatches(index, longer + "suffix", [9]);
        index.Remove(9);
        index.Compact();
        AssertMatches(index, longer, [7]);
        index.Clear();
        index.Upsert(0, longer + "new");
        AssertMatches(index, longer + "new", [0]);
    }

    [TestMethod]
    public void SampledQueries_RequireFullVerificationAcrossStorageAndResultShapes()
    {
        foreach (var length in new[] { 4, 5, 65, 66, 67, 68, 145, 1025 })
        {
            var needle = new string(Enumerable.Range(0, length).Select(i => (char)(256 + i)).ToArray());
            var fragments = string.Join("|", Enumerable.Range(0, length - 2).Select(i => needle.Substring(i, 3)));
            using var index = new AdaptiveGramIndex<int>(Manual);
            index.UpsertRange(Enumerable.Range(0, 2048).Select(i => (i, "ordinary text")));
            index.Upsert(0, fragments);
            index.Upsert(1, needle);
            index.Upsert(2, "start" + needle + "end");
            index.Compact();
            index.Upsert(1, "masked");
            index.Upsert(3, needle);
            AssertMatches(index, needle, [2, 3]);
            Assert.HasCount(1, index.FindContaining(needle, 1));
            index.UpsertRange(Enumerable.Range(4, 128).Select(i => (i, fragments)));
            index.Compact();
            AssertMatches(index, needle, [2, 3]);
            index.Remove(2);
            index.Remove(3);
            AssertMatches(index, needle, []);
        }
    }

    [TestMethod]
    public void RepeatedWindowsAndDisjointBitmaps_StillVerifyAndCheckPendingRows()
    {
        using var index = new AdaptiveGramIndex<int>(Manual);
        var repeated = new string('r', 4096);
        index.UpsertRange(Enumerable.Range(0, 131).Select(i => (i, i % 2 == 0 ? "abc" : "bcd")));
        index.Upsert(200, "rrr" + new string('x', repeated.Length));
        index.Compact();
        index.Upsert(201, "abcd");
        index.Upsert(202, repeated);
        AssertMatches(index, "abcd", [201]);
        AssertMatches(index, repeated, [202]);
        index.Compact();
        AssertMatches(index, repeated, [202]);
    }

    [TestMethod]
    public void UnevenSparseLists_KeepMatchesAcrossAllRunsOfAPatchedPosting()
    {
        // At this size a posting with fewer than 2,048 slots is sparse.
        // The second window is much more common than the first.
        var texts = Enumerable.Range(0, 65_536)
            .Select(i => i % 2048 == 0 ? "abcd" : i % 1024 == 0 ? "abc" : i % 40 == 0 ? "bcd" : "")
            .ToArray();
        using var index = new AdaptiveGramIndex<int>(Manual);
        index.UpsertRange(texts.Select((text, i) => (i, text)));
        index.Compact();
        Verify();
        const int start = 48 * 1024;
        for (var i = start; i < start + 200; i++)
        {
            texts[i] = i % 43 == 0 ? "abcd" : i % 10 == 0 ? "bcd" : "";
            index.Upsert(i, texts[i]);
        }

        Verify();
        index.Compact();
        Verify();
        index.Upsert(0, texts[0] = "abc");
        index.Upsert(65_535, texts[^1] = "abcd");
        index.Compact();
        Verify();

        void Verify()
        {
            var expected = Enumerable.Range(0, texts.Length).Where(i => texts[i] == "abcd").ToArray();
            AssertMatches(index, "abcd", expected);
            using var source = new CancellationTokenSource();
            Assert.AreEqual(expected.Length, index.CountContaining("abcd", source.Token));
        }
    }

    [TestMethod]
    public void ThreeOverlappingWindows_DeduplicateEveryPosition()
    {
        string[] texts = ["aaaaa", "aaaab", "baaaa", "ababa", "abcde", "ababc", "aaab", "aaa", "abab"];
        using var index = new AdaptiveGramIndex<int>(Manual);
        index.UpsertRange(texts.Select((text, i) => (i, text)));
        index.Compact();
        for (var i = 0; i < 6; i++)
        {
            AssertMatches(index, texts[i], [i]);
        }
    }

    [TestMethod]
    [DataRow(2)]
    [DataRow(32)]
    public void LongSparseAndDenseQueries_CancelBetweenCandidateChecks(int matching)
    {
        // 512 rows promote a posting at 16 slots. Both cases stay below
        // the scan crossover and must verify the entire repeated needle.
        var needle = new string('x', 8192);
        using var index = new AdaptiveGramIndex<int>(Manual);
        index.UpsertRange(Enumerable.Range(0, 512).Select(i => (i, i < matching ? needle : "other")));
        index.Compact();
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        Assert.ThrowsExactly<OperationCanceledException>(() => index.VisitContaining(needle, _ =>
        {
            calls++;
            cancellation.Cancel();
        }, cancellationToken: cancellation.Token));
        Assert.AreEqual(1, calls);
        Assert.IsTrue(index.Remove(0));
        Assert.AreEqual(matching - 1, index.CountContaining(needle));
    }

    [TestMethod]
    public void LongDocumentScan_StopsAfterCancellationAndReleasesTheReadLock()
    {
        foreach (var committed in new[] { false, true })
        {
            using var index = new AdaptiveGramIndex<int>(Manual);
            var value = new string('x', 8192);
            index.Upsert(1, value);
            index.Upsert(2, value);
            if (committed) index.Compact();
            using var cancel = new CancellationTokenSource();
            var calls = 0;
            Assert.ThrowsExactly<OperationCanceledException>(() => index.VisitContaining("x", _ =>
            {
                calls++;
                cancel.Cancel();
            }, cancellationToken: cancel.Token));
            Assert.AreEqual(1, calls);
            Assert.IsTrue(index.TryAdd(3, "can write"));
        }
    }

    private static void AssertMatches(AdaptiveGramIndex<int> index, string query, int[] expected)
    {
        CollectionAssert.AreEquivalent(expected, index.FindContaining(query).ToArray());
        Assert.AreEqual(expected.Length, index.CountContaining(query));
        Assert.AreEqual(expected.Length != 0, index.AnyContaining(query));
        var hits = new List<int>();
        Assert.AreEqual(expected.Length, index.VisitContaining(query, hits.Add));
        CollectionAssert.AreEquivalent(expected, hits);
    }

    // Exercise the actual map without widening the library API to expose its layout.
    private static IEqualityComparer<AdaptiveGramIndex<int>.Trigram> PostingComparer(AdaptiveGramIndex<int> index)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var segment = index.GetType().GetField("_main", flags)!.GetValue(index)!;
        var map = segment.GetType().GetField("_postings", flags)!.GetValue(segment)!;
        return (IEqualityComparer<AdaptiveGramIndex<int>.Trigram>)map.GetType().GetProperty("Comparer")!.GetValue(map)!;
    }

    private sealed class ThrowOnWrite : IEqualityComparer<int>
    {
        private int _target;
        private int _remaining;

        public void FailSecondHash(int target) => (_target, _remaining) = (target, 2);

        public bool Equals(int x, int y) => x == y;

        public int GetHashCode(int value)
        {
            if (value == _target && _remaining > 0 && --_remaining == 0)
            {
                throw new InvalidOperationException("Simulated failure while writing the overlay.");
            }

            return value;
        }
    }
}
