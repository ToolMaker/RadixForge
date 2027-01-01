// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Collections.Concurrent;
using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class AdaptiveGramIndexTests
{
    [TestMethod]
    public void Upsert_WhenValueIsPending_IsImmediatelySearchable()
    {
        using var index = CreateIndex();

        Assert.IsTrue(index.Upsert(7, "the quick brown fox"));

        CollectionAssert.AreEquivalent(new[] { 7 }, index.FindContaining<List<int>>("quick").ToArray());
        Assert.AreEqual(1, index.Count);
        Assert.AreEqual(1, index.PendingAdditionCount);
    }

    [TestMethod]
    public void Compact_WhenSparsePostingIsUsed_ReturnsExactMatches()
    {
        using var index = CreateIndex();
        index.UpsertRange(
        [
            new KeyValuePair<int, string>(1, "alpha-one"),
            new KeyValuePair<int, string>(2, "bravo-two"),
            new KeyValuePair<int, string>(3, "charlie-three")
        ]);

        index.Compact();

        CollectionAssert.AreEquivalent(new[] { 2 }, index.FindContaining<List<int>>("avo-t").ToArray());
        Assert.AreEqual(0, index.PendingMutationCount);
    }

    [TestMethod]
    public void Compact_WhenDensePostingIsUsed_ReturnsExactMatches()
    {
        using var index = CreateIndex(scanFallbackRatio: 1d);
        index.UpsertRange(Enumerable.Range(0, 256).Select(static id =>
            new KeyValuePair<int, string>(id, $"common-value-{id:D3}")));
        index.Compact();

        var matches = index.FindContaining<List<int>>("common");

        Assert.HasCount(256, matches);
        Assert.AreEqual(256, matches.Distinct().Count());
    }

    [TestMethod]
    public void FindContaining_WhenAllGramsExistOutOfOrder_VerifiesCandidates()
    {
        using var index = CreateIndex();
        index.Upsert(1, "abc-X-bcd");
        index.Upsert(2, "--abcd--");
        index.Compact();

        var matches = index.FindContaining<List<int>>("abcd");

        CollectionAssert.AreEquivalent(new[] { 2 }, matches.ToArray());
    }

    [TestMethod]
    public void FindContaining_WhenGramIsAbsent_ReturnsEmptySnapshot()
    {
        using var index = CreateIndex();
        index.Upsert(1, "alpha");
        index.Compact();

        Assert.IsEmpty(index.FindContaining<List<int>>("zulu"));
        Assert.IsFalse(index.AnyContaining("zulu"));
    }

    [TestMethod]
    public void FindContaining_WhenNeedleHasRepeatedGrams_DoesNotDuplicateResults()
    {
        using var index = CreateIndex();
        index.Upsert(1, "aaaaaa");
        index.Upsert(2, "baaab");
        index.Compact();

        CollectionAssert.AreEquivalent(new[] { 1 }, index.FindContaining<List<int>>("aaaa").ToArray());
    }

    [TestMethod]
    public void FindContaining_WhenNeedleIsShort_UsesExactOrdinalScan()
    {
        using var index = CreateIndex();
        index.UpsertRange(
        [
            new KeyValuePair<int, string>(1, "A"),
            new KeyValuePair<int, string>(2, "BA"),
            new KeyValuePair<int, string>(3, "abc")
        ]);
        index.Compact();

        CollectionAssert.AreEquivalent(new[] { 1, 2 }, index.FindContaining<List<int>>("A").ToArray());
        CollectionAssert.AreEquivalent(new[] { 2 }, index.FindContaining<List<int>>("BA").ToArray());
        Assert.IsEmpty(index.FindContaining<List<int>>("aB"));
    }

    [TestMethod]
    public void FindContaining_WhenNeedleIsEmpty_ReturnsAllVisibleItems()
    {
        using var index = CreateIndex();
        index.Upsert(1, string.Empty);
        index.Upsert(2, "value");
        index.Compact();
        index.Upsert(3, "pending");
        index.Remove(2);

        CollectionAssert.AreEquivalent(new[] { 1, 3 }, index.FindContaining<List<int>>(string.Empty).ToArray());
    }

    [TestMethod]
    public void FindContaining_PreservesEveryUtf16CodeUnit()
    {
        const string unpairedHighSurrogate = "A\ud800B";
        using var index = CreateIndex();
        index.Upsert(1, "A😀B");
        index.Upsert(2, unpairedHighSurrogate);
        index.Upsert(3, "Cafe\u0301");
        index.Upsert(4, "before\0after");
        index.Compact();

        CollectionAssert.AreEquivalent(new[] { 1 }, index.FindContaining<List<int>>("😀").ToArray());
        CollectionAssert.AreEquivalent(new[] { 2 }, index.FindContaining<List<int>>("\ud800").ToArray());
        CollectionAssert.AreEquivalent(new[] { 3 }, index.FindContaining<List<int>>("e\u0301").ToArray());
        CollectionAssert.AreEquivalent(new[] { 4 }, index.FindContaining<List<int>>("e\0a").ToArray());
    }

    [TestMethod]
    public void FindContaining_UsesOrdinalCaseSensitiveSemantics()
    {
        using var index = CreateIndex();
        index.Upsert(1, "RadixForge");
        index.Upsert(2, "radixforge");
        index.Compact();

        CollectionAssert.AreEquivalent(new[] { 1 }, index.FindContaining<List<int>>("Forge").ToArray());
        CollectionAssert.AreEquivalent(new[] { 2 }, index.FindContaining<List<int>>("forge").ToArray());
    }

    [TestMethod]
    public void FindContaining_WithMaximum_ReturnsAtMostRequestedCount()
    {
        using var index = CreateIndex();
        index.UpsertRange(Enumerable.Range(0, 100).Select(static id =>
            new KeyValuePair<int, string>(id, $"match-{id}")));
        index.Compact();

        var matches = index.FindContaining<List<int>>("match", maxResults: 7);

        Assert.HasCount(7, matches);
        Assert.AreEqual(7, matches.Distinct().Count());
        Assert.IsEmpty(index.FindContaining<List<int>>("match", maxResults: 0));
    }

    [TestMethod]
    public void CountAndAnyContaining_AgreeWithSnapshot()
    {
        using var index = CreateIndex();
        index.UpsertRange(Enumerable.Range(0, 50).Select(static id =>
            new KeyValuePair<int, string>(id, id % 5 == 0 ? "selected-value" : "other-value")));
        index.Compact();

        Assert.AreEqual(index.FindContaining<List<int>>("selected").Count, index.CountContaining("selected"));
        Assert.IsTrue(index.AnyContaining("selected"));
        Assert.IsFalse(index.AnyContaining("missing"));
    }

    [TestMethod]
    public void VisitContaining_VisitsWithoutConstructingSnapshot()
    {
        using var index = CreateIndex();
        index.Upsert(1, "first-match");
        index.Upsert(2, "second-match");
        index.Upsert(3, "different");
        index.Compact();
        var visited = new List<int>();

        var count = index.VisitContaining("match", visited.Add, maxResults: 1);

        Assert.AreEqual(1, count);
        Assert.HasCount(1, visited);
    }

    [TestMethod]
    public void Upsert_WhenItemExists_ReplacesItsSearchableText()
    {
        using var index = CreateIndex();
        index.Upsert(1, "old searchable text");
        index.Compact();

        Assert.IsFalse(index.Upsert(1, "new searchable text"));

        Assert.IsEmpty(index.FindContaining<List<int>>("old"));
        CollectionAssert.AreEquivalent(new[] { 1 }, index.FindContaining<List<int>>("new").ToArray());
        Assert.AreEqual(1, index.Count);
        Assert.AreEqual(1, index.PendingAdditionCount);
        Assert.AreEqual(1, index.PendingRemovalCount);
    }

    [TestMethod]
    public void TryAdd_WhenItemExists_DoesNotReplaceText()
    {
        using var index = CreateIndex();
        Assert.IsTrue(index.TryAdd(1, "original"));

        Assert.IsFalse(index.TryAdd(1, "replacement"));

        Assert.IsTrue(index.TryGetText(1, out var text));
        Assert.AreEqual("original", text);
    }

    [TestMethod]
    public void Remove_WhenValueIsPending_LeavesNoTombstone()
    {
        using var index = CreateIndex();
        index.Upsert(1, "pending-value");

        Assert.IsTrue(index.Remove(1));

        Assert.AreEqual(0, index.Count);
        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.IsFalse(index.TryGetText(1, out _));
    }

    [TestMethod]
    public void Remove_WhenValueIsCommitted_HidesItUntilCompaction()
    {
        using var index = CreateIndex();
        index.Upsert(1, "committed-value");
        index.Compact();

        Assert.IsTrue(index.Remove(1));

        Assert.IsEmpty(index.FindContaining<List<int>>("committed"));
        Assert.AreEqual(1, index.PendingRemovalCount);
        Assert.IsFalse(index.Remove(1));
    }

    [TestMethod]
    public void Compact_ReportsAddedUpdatedAndRemovedItems()
    {
        using var index = CreateIndex();
        index.Upsert(1, "one");
        index.Upsert(2, "two");
        var initial = index.Compact();
        index.Upsert(1, "one-updated");
        index.Remove(2);
        index.Upsert(3, "three");

        var result = index.Compact();

        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(2, 0, 0, 2), initial);
        Assert.AreEqual(new AdaptiveGramIndexCompactionResult(1, 1, 1, 2), result);
        Assert.AreEqual(0, index.PendingMutationCount);
    }

    [TestMethod]
    public void AutomaticCompactionThreshold_IsNotACapacityLimit()
    {
        using var index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 1_024 });

        index.UpsertRange(Enumerable.Range(0, 5_000).Select(static id =>
            new KeyValuePair<int, string>(id, $"document-number-{id:D5}")));

        Assert.AreEqual(5_000, index.Count);
        Assert.AreEqual(0, index.PendingMutationCount);
        CollectionAssert.AreEquivalent(
            new[] { 4_999 },
            index.FindContaining<List<int>>("number-04999").ToArray());
    }

    [TestMethod]
    public void AutomaticCompaction_WhenThresholdIsReached_ClearsOverlay()
    {
        using var index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 2 });

        index.Upsert(1, "first");
        Assert.AreEqual(1, index.PendingMutationCount);
        index.Upsert(2, "second");

        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.AreEqual(2, index.Count);
    }

    [TestMethod]
    public void UpsertRange_WhenEnumerationFails_DoesNotPartiallyMutate()
    {
        using var index = CreateIndex();

        Assert.ThrowsExactly<InvalidOperationException>(() => index.UpsertRange(FailingEntries()));

        Assert.AreEqual(0, index.Count);
        Assert.AreEqual(0, index.PendingMutationCount);
    }

    [TestMethod]
    public void CustomItemComparer_DefinesItemIdentity()
    {
        using var index = new AdaptiveGramIndex<string>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 },
            StringComparer.OrdinalIgnoreCase);
        index.Upsert("Customer-A", "first text");
        index.Compact();

        Assert.IsFalse(index.Upsert("customer-a", "replacement text"));

        Assert.AreEqual(1, index.Count);
        Assert.IsEmpty(index.FindContaining<List<string>>("first"));
        CollectionAssert.AreEquivalent(
            new[] { "customer-a" },
            index.FindContaining<List<string>>("replacement").ToArray());
    }

    [TestMethod]
    public void Clear_RemovesCommittedPendingAndTombstonedValues()
    {
        using var index = CreateIndex();
        index.Upsert(1, "committed");
        index.Compact();
        index.Remove(1);
        index.Upsert(2, "pending");

        index.Clear();

        Assert.AreEqual(0, index.Count);
        Assert.AreEqual(0, index.PendingMutationCount);
        Assert.IsEmpty(index.FindContaining<List<int>>(string.Empty));
    }

    [TestMethod]
    public void Cancellation_IsObservedByEveryQueryShape()
    {
        using var index = CreateIndex();
        index.Upsert(1, "searchable");
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.ThrowsExactly<OperationCanceledException>(
            () => index.FindContaining<List<int>>("search", cancellationToken: source.Token));
        Assert.ThrowsExactly<OperationCanceledException>(
            () => index.CountContaining("search", source.Token));
        Assert.ThrowsExactly<OperationCanceledException>(
            () => index.AnyContaining("search", source.Token));
        Assert.ThrowsExactly<OperationCanceledException>(
            () => index.VisitContaining("search", _ => { }, cancellationToken: source.Token));
    }

    [TestMethod]
    public void ConcurrentReadersAndWriter_RemainConsistentAndSafe()
    {
        using var index = new AdaptiveGramIndex<int>(
            new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 128 });
        index.UpsertRange(Enumerable.Range(0, 1_000).Select(static id =>
            new KeyValuePair<int, string>(id, $"record-{id:D4}-stable")));
        var failures = new ConcurrentQueue<Exception>();

        Parallel.For(0, 8, worker =>
        {
            try
            {
                for (var iteration = 0; iteration < 250; iteration++)
                {
                    if (worker == 0)
                    {
                        var id = iteration % 1_000;
                        index.Upsert(id, $"record-{id:D4}-updated-{iteration:D3}");
                    }
                    else
                    {
                        index.AnyContaining("record-");
                        index.CountContaining("stable");
                    }
                }
            }
            catch (Exception exception)
            {
                failures.Enqueue(exception);
            }
        });

        Assert.IsEmpty(failures);
        Assert.AreEqual(1_000, index.Count);
        Assert.AreEqual(1_000, index.CountContaining("record-"));
    }

    [TestMethod]
    public void RandomizedMutations_AgreeWithOrdinalDictionaryOracle()
    {
        using var index = CreateIndex();
        var oracle = new Dictionary<int, string>();
        var random = new Random(0x5EED);

        for (var iteration = 0; iteration < 2_000; iteration++)
        {
            var id = random.Next(0, 200);
            if (random.Next(5) == 0)
            {
                Assert.AreEqual(oracle.Remove(id), index.Remove(id));
            }
            else
            {
                var text = CreateRandomText(random, random.Next(0, 40));
                var expectedAdded = !oracle.ContainsKey(id);
                oracle[id] = text;
                Assert.AreEqual(expectedAdded, index.Upsert(id, text));
            }

            if (iteration % 37 == 0)
            {
                index.Compact();
            }

            var needle = iteration % 7 == 0 && oracle.Count > 0
                ? ChooseNeedle(random, oracle.Values.ElementAt(random.Next(oracle.Count)))
                : CreateRandomText(random, random.Next(0, 7));
            var expected = oracle
                .Where(pair => pair.Value.Contains(needle, StringComparison.Ordinal))
                .Select(static pair => pair.Key)
                .Order()
                .ToArray();
            var actual = index.FindContaining<List<int>>(needle).Order().ToArray();
            CollectionAssert.AreEqual(expected, actual);
        }
    }

    [TestMethod]
    public void InvalidArgumentsAndOptions_Throw()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new AdaptiveGramIndex<int>(
                new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = -1 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new AdaptiveGramIndex<int>(
                new AdaptiveGramIndexOptions { ScanFallbackRatio = 0d }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new AdaptiveGramIndex<int>(
                new AdaptiveGramIndexOptions { ScanFallbackRatio = double.NaN }));

        using var index = CreateIndex();
        Assert.ThrowsExactly<ArgumentNullException>(() => index.Upsert(1, null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => index.FindContaining<List<int>>(null!));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            index.FindContaining<List<int>>("value", maxResults: -1));
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            index.VisitContaining("value", null!));
    }

    [TestMethod]
    public void Dispose_IsIdempotentAndRejectsLaterOperations()
    {
        var index = CreateIndex();
        index.Upsert(1, "value");

        index.Dispose();
        index.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => index.FindContaining<List<int>>("value"));
        Assert.ThrowsExactly<ObjectDisposedException>(() => index.Upsert(2, "other"));
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = index.Count);
    }

    private static string ChooseNeedle(Random random, string text)
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var start = random.Next(text.Length);
        var length = random.Next(0, Math.Min(8, text.Length - start) + 1);
        return text.Substring(start, length);
    }

    private static AdaptiveGramIndex<int> CreateIndex(
        int automaticCompactionThreshold = 0,
        double scanFallbackRatio = AdaptiveGramIndexOptions.DefaultScanFallbackRatio) =>
        new(
            new AdaptiveGramIndexOptions
            {
                AutomaticCompactionThreshold = automaticCompactionThreshold,
                ScanFallbackRatio = scanFallbackRatio
            });

    private static string CreateRandomText(Random random, int length)
    {
        const string alphabet = "abcXYZ012-\0\ud800\udc00";
        return string.Create(length, random, static (span, state) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                span[index] = alphabet[state.Next(alphabet.Length)];
            }
        });
    }

    private static IEnumerable<KeyValuePair<int, string>> FailingEntries()
    {
        yield return new KeyValuePair<int, string>(1, "first");
        throw new InvalidOperationException("The source failed.");
    }
}
