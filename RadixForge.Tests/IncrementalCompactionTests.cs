// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class IncrementalCompactionTests
{
    [TestMethod]
    public void Shrink_MoveLiveTailAndDiscardRemovedRowsAcrossWordEdges()
    {
        using var index = CreateIndex();
        var expected = Enumerable.Range(0, 2_113).ToDictionary(i => i, i => $"doc-{i:D4}-{i % 17:D2}");
        index.UpsertRange(expected);
        index.Compact();

        foreach (var id in new[] { 0, 1, 63, 64, 65, 129, 2_110, 2_112 })
        {
            Assert.IsTrue(index.Remove(id));
            expected.Remove(id);
        }

        index.Upsert(2_111, expected[2_111] = "changed-tail");
        index.Upsert(9_999, expected[9_999] = "new-entry");
        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(1, 1, 8, expected.Count), index.Compact());
        CheckItems(index, expected);
        foreach (var term in new[] { "doc", "doc-00", "-00", "211", "doc-2111", "tail", "new" })
        {
            CheckQuery(index, expected, term);
        }

        // Delete only, including rows near the end and several populated words.
        var keys = expected.Keys.Order().Take(128).Append(2_105).ToArray();
        foreach (var key in keys)
        {
            Assert.IsTrue(index.Remove(key));
            expected.Remove(key);
        }

        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(0, 0, keys.Length, expected.Count), index.Compact());
        CheckItems(index, expected);
        CheckQuery(index, expected, "doc");
        CheckQuery(index, expected, "doc-21");
    }

    [TestMethod]
    public void Resize_CrossesSparseBitmapCutoffForUntouchedAndEditedPostings()
    {
        using var index = CreateIndex();
        var expected = Enumerable.Range(0, 2_048).ToDictionary(i => i, i =>
            i < 64 ? "banana-aaaaaa" : i < 128 ? "orange-aaaaaa" : "other");
        index.UpsertRange(expected);
        index.Compact();
        for (var round = 0; round < 4; round++)
        {
            index.Upsert(2_048, expected[2_048] = "other");
            index.Upsert(127, expected[127] = "other");
            index.Compact();
            CheckQuery(index, expected, "ana");
            CheckQuery(index, expected, "orange");
            CheckQuery(index, expected, "aaa");
            CheckQuery(index, expected, "her");
            Assert.IsTrue(index.Remove(2_048));
            expected.Remove(2_048);
            index.Upsert(127, expected[127] = "orange-aaaaaa");
            index.Compact();
            CheckQuery(index, expected, "ana");
            CheckQuery(index, expected, "ora");
            CheckQuery(index, expected, "aaa");
            CheckQuery(index, expected, "other");
        }
    }

    [TestMethod]
    public void Replacement_PreservesComparerAndPublishesThePendingKey()
    {
        using var index = new AdaptiveGramIndex<string>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 }, StringComparer.OrdinalIgnoreCase);
        index.UpsertRange(Enumerable.Range(0, 2_048).Select(i => ($"key-{i}", "old")));
        index.Compact();
        Assert.IsTrue(index.Remove("KEY-50"));
        Assert.IsTrue(index.TryAdd("Key-50", "replacement"));
        Assert.IsFalse(index.Upsert("KEY-88", "another"));
        Assert.IsFalse(index.TryAdd("key-88", "duplicate"));
        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(0, 2, 0, 2_048), index.Compact());
        Assert.AreEqual("Key-50", index.FindContaining<List<string>>("replacement").Single());
        Assert.AreEqual("KEY-88", index.FindContaining<List<string>>("another").Single());
        Assert.IsTrue(index.TryGetText("kEy-88", out var value));
        Assert.AreEqual("another", value);
        Assert.AreEqual(2_046, index.CountContaining("old"));
    }

    [TestMethod]
    public void RepeatedMixedChanges_MatchOrdinalOracleAfterEveryCompaction()
    {
        using var index = CreateIndex();
        var random = new Random(7_196);
        string[] tokens = ["", "a", "xy", "aaa", "aaaaa", "orange", "banana", "xyz", "😀x", "\0a\0", "\uD800x\uDC00"];
        string Pick() => tokens[random.Next(tokens.Length)];
        var expected = Enumerable.Range(0, 2_048).ToDictionary(i => i, _ => Pick() + Pick());
        index.UpsertRange(expected);
        index.Compact();
        for (var round = 0; round < 50; round++)
        {
            var before = expected.Keys.ToHashSet();
            var touched = new HashSet<int>();
            var edits = round % 10 == 9 ? 480 : random.Next(1, 80);
            for (var j = 0; j < edits; j++)
            {
                var id = random.Next(2_500);
                if (random.Next(4) == 0)
                {
                    Assert.AreEqual(expected.Remove(id), index.Remove(id));
                }
                else
                {
                    var value = Pick() + Pick();
                    Assert.AreEqual(!expected.ContainsKey(id), index.Upsert(id, value));
                    expected[id] = value;
                }

                touched.Add(id);
            }

            var added = expected.Keys.Count(id => !before.Contains(id));
            var removed = before.Count(id => !expected.ContainsKey(id));
            var updated = touched.Count(id => before.Contains(id) && expected.ContainsKey(id));
            CheckQuery(index, expected, Pick());
            Assert.AreEqual(new AdaptiveGramIndexCompactionResult(added, updated, removed, expected.Count), index.Compact());
            Assert.AreEqual(0, index.PendingMutationCount);
            CheckItems(index, expected);
            foreach (var term in tokens)
            {
                CheckQuery(index, expected, term);
            }
        }
    }

    [TestMethod]
    public void Resize_FillsAnInteriorHoleAndANewTailInTheSameSparsePosting()
    {
        using var index = CreateIndex();
        var expected = Enumerable.Range(0, 1_024).ToDictionary(i => i, i => i % 128 == 0 ? "rare" : "other");
        index.UpsertRange(expected);
        index.Compact();
        for (var id = 127; id <= 129; id++)
        {
            index.Remove(id);
            expected.Remove(id);
        }

        for (var id = 1_024; id <= 1_029; id++)
        {
            index.Upsert(id, expected[id] = id == 1_025 ? "other" : "rare");
        }

        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(6, 0, 3, 1_027), index.Compact());
        CheckItems(index, expected);
        CheckQuery(index, expected, "rar");
        CheckQuery(index, expected, "rare");
        CheckQuery(index, expected, "other");
    }

    [TestMethod]
    public void Replacements_InDifferentOrderPreserveIdentityAndCurrentText()
    {
        using var index = new AdaptiveGramIndex<string>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 }, StringComparer.Ordinal);
        var keys = Enumerable.Range(0, 1_025).Select(i => $"row-{i}").ToArray();
        index.UpsertRange(keys.Select(key => (key, "unchanged")));
        index.Compact();
        int[] order = [1_024, 64, 1, 512, 63, 0, 700];
        for (var round = 0; round < 4; round++)
        {
            if (round == 2)
            {
                keys[512] = new string(keys[512].AsSpan());
            }

            foreach (var id in order)
            {
                Assert.IsFalse(index.Upsert(keys[id], $"updated-{round}-{id:D4}"));
            }

            Assert.AreEqual(new AdaptiveGramIndexCompactionResult(0, order.Length, 0, keys.Length), index.Compact());
            Assert.AreEqual(keys.Length - order.Length, index.CountContaining("unchanged"));
            Assert.AreEqual(order.Length, index.CountContaining("upd"));
            foreach (var id in order)
            {
                Assert.AreSame(keys[id], index.FindContaining<List<string>>($"updated-{round}-{id:D4}").Single());
            }
        }
    }

    [TestMethod]
    public void AutomaticCompaction_HandlesExactThresholdAndDuplicateRangeEntries()
    {
        using var index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 6 });
        index.UpsertRange(Enumerable.Range(0, 256).Select(i => (i, "seed")));
        Assert.AreEqual(0, index.PendingMutationCount);
        index.Remove(0);
        index.Remove(1);
        index.UpsertRange(new[] { (2, "old"), (2, "new") });
        Assert.AreEqual(4, index.PendingMutationCount);
        Assert.IsTrue(index.TryAdd(0, "again"));
        Assert.AreEqual(5, index.PendingMutationCount);
        Assert.IsFalse(index.TryAdd(0, "duplicate"));
        Assert.AreEqual(5, index.PendingMutationCount);
        Assert.IsTrue(index.TryAdd(1, "again"));
        Assert.AreEqual(0, index.PendingMutationCount);
        index.UpsertRange(new[] { (2, "a"), (3, "b"), (4, "c") });
        Assert.AreEqual(0, index.PendingMutationCount);
        for (var id = 10; id < 16; id++)
        {
            Assert.IsTrue(index.Remove(id));
        }

        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.AreEqual(250, index.Count);
        Assert.AreEqual(245, index.CountContaining("seed"));
        Assert.AreEqual(2, index.CountContaining("again"));
    }

    [TestMethod]
    public void BitmapMerge_CombinesDenseAdditionsWithSparseAndDenseSurvivors()
    {
        using var index = CreateIndex();
        var expected = Enumerable.Range(0, 4_096).ToDictionary(i => i, i => i switch
        {
            < 510 => "disappear",
            < 650 => "orange",
            < 664 => "pineapple",
            _ => "banana"
        });
        index.UpsertRange(expected);
        index.Compact();
        for (var id = 0; id < 512; id++)
        {
            index.Upsert(id, expected[id] = "orange-pineapple-banana-new");
        }

        index.Remove(4_095);
        expected.Remove(4_095);
        index.Compact();
        CheckItems(index, expected);
        foreach (var term in new[] { "dis", "ora", "pin", "ana", "new", "pineapple-banana" })
        {
            CheckQuery(index, expected, term);
        }
    }

    [TestMethod]
    public void FailedRebuild_LeavesTheOldSegmentAndPendingChangesUsable()
    {
        var comparer = new HookedComparer(17);
        using var index = CreateIndex(comparer);
        index.UpsertRange(Enumerable.Range(0, 2_048).Select(i => (i, "old")));
        index.Compact();
        index.Remove(17);
        index.Upsert(18, "new");
        comparer.OnHash = () => throw new InvalidOperationException("Test comparer failure.");
        Assert.ThrowsExactly<InvalidOperationException>(() => index.Compact());
        Assert.AreEqual(3, index.PendingMutationCount);
        Assert.AreEqual(2_046, index.CountContaining("old"));
        Assert.AreEqual(18, index.FindContaining<List<int>>("new").Single());
        Assert.IsFalse(index.TryGetText(17, out _));
        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(0, 1, 1, 2_047), index.Compact());
        Assert.AreEqual(2_046, index.CountContaining("old"));
    }

    [TestMethod]
    [DataRow(2_048, false)]
    [DataRow(2_048, true)]
    [DataRow(32, true)]
    public async Task Rebuild_AllowsConcurrentReadersAndSerializesWriters(int size, bool automatic)
    {
        var comparer = new HookedComparer(2);
        using var index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = automatic ? 4 : 0 }, comparer);
        index.UpsertRange(Enumerable.Range(0, size).Select(i => (i, "old")));
        index.Compact();
        index.Upsert(2, "new-a");
        using var rebuilding = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        using var waiting = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(10);
        // A lookup of the first pending key starts after the second edit is visible.
        comparer.OnHash = () =>
        {
            rebuilding.Set();
            if (!resume.Wait(timeout + timeout))
            {
                throw new TimeoutException("Rebuild was never released.");
            }
        };

        var compact = Task.Run(() =>
        {
            index.Upsert(3, "new-b");
            if (!automatic)
            {
                index.Compact();
            }
        });
        Task<bool>? queued = null;
        try
        {
            Assert.IsTrue(rebuilding.Wait(timeout));
            queued = Task.Run(() =>
            {
                waiting.Set();
                return index.TryAdd(size, "writer");
            });
            Assert.IsTrue(waiting.Wait(timeout));
            var read = Task.Run(() => (index.CountContaining("old"), index.FindContaining<List<int>>("new-").Order().ToArray()));
            var (old, changed) = await read.WaitAsync(timeout);
            Assert.AreEqual(size - 2, old);
            CollectionAssert.AreEqual(new[] { 2, 3 }, changed);
            Assert.IsFalse(queued.IsCompleted);
        }
        finally
        {
            resume.Set();
            await compact.WaitAsync(timeout);
            if (queued is not null)
            {
                Assert.IsTrue(await queued.WaitAsync(timeout));
            }
        }

        Assert.AreEqual(size + 1, index.Count);
        Assert.AreEqual(1, index.PendingMutationCount);
        Assert.AreEqual(size, index.FindContaining<List<int>>("writer").Single());
        Assert.AreEqual(2, index.CountContaining("new-"));
    }

    private static AdaptiveGramIndex<int> CreateIndex(IEqualityComparer<int>? comparer = null) =>
        new(new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 }, comparer);

    private static void CheckItems(AdaptiveGramIndex<int> index, Dictionary<int, string> expected)
    {
        Assert.AreEqual(expected.Count, index.Count);
        foreach (var (key, value) in expected)
        {
            Assert.IsTrue(index.TryGetText(key, out var actual));
            Assert.AreEqual(value, actual);
        }
    }

    private static void CheckQuery(AdaptiveGramIndex<int> index, Dictionary<int, string> expected, string term)
    {
        var ids = expected.Where(pair => pair.Value.Contains(term, StringComparison.Ordinal)).Select(pair => pair.Key).ToArray();
        Assert.AreEqual(ids.Length, index.CountContaining(term));
        Assert.AreEqual(ids.Length != 0, index.AnyContaining(term));
        CollectionAssert.AreEqual(ids.Order().ToArray(), index.FindContaining<List<int>>(term).Order().ToArray());
        var found = new HashSet<int>();
        Assert.AreEqual(ids.Length, index.VisitContaining(term, id => found.Add(id)));
        Assert.IsTrue(found.SetEquals(ids));
    }

    private sealed class HookedComparer(int key) : IEqualityComparer<int>
    {
        public Action? OnHash;

        public bool Equals(int x, int y) => x == y;

        public int GetHashCode(int obj)
        {
            if (obj == key)
            {
                Interlocked.Exchange(ref OnHash, null)?.Invoke();
            }

            return obj;
        }
    }
}
