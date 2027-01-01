// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class RadixIndexRangeTests
{
    [TestMethod]
    public void IntegerRanges_RespectInclusiveExclusiveAndUnboundedBounds()
    {
        using var index = CreateIntegerIndex(RadixIndexMutationMode.Direct);
        foreach (var value in Enumerable.Range(-10, 21))
        {
            index.Add(value, value);
        }

        index.Add(0, 1000);

        AssertRange(index, RadixKeyRange.Between(-2, 2), -2, -1, 0, 1, 2, 1000);
        AssertRange(
            index,
            RadixKeyRange.Between(-2, 2, includeLowerBound: false, includeUpperBound: false),
            -1,
            0,
            1,
            1000);
        AssertRange(index, RadixKeyRange.GreaterThan(8), 9, 10);
        AssertRange(index, RadixKeyRange.GreaterThanOrEqual(8), 8, 9, 10);
        AssertRange(index, RadixKeyRange.LessThan(-8), -10, -9);
        AssertRange(index, RadixKeyRange.LessThanOrEqual(-8), -10, -9, -8);
        AssertRange(index, RadixKeyRange.All<int>(), Enumerable.Range(-10, 21).Append(1000).ToArray());
    }

    [TestMethod]
    public void StringRanges_HandleEmptyKeysAndBoundsThatAreKeyPrefixes()
    {
        using var index = new RadixIndex<string, string>(RadixKeyCodecs.Utf16Ordinal);
        var keys = new[] { string.Empty, "a", "aa", "ab", "b", "ba", "c" };
        foreach (var key in keys)
        {
            index.Add(key, key);
        }

        AssertRange(index, RadixKeyRange.Between("a", "b"), "a", "aa", "ab", "b");
        AssertRange(
            index,
            RadixKeyRange.Between("a", "b", includeLowerBound: false, includeUpperBound: false),
            "aa",
            "ab");
        AssertRange(index, RadixKeyRange.Between("a", "a"), "a");
        AssertRange(
            index,
            RadixKeyRange.Between("a", "a", includeLowerBound: false),
            []);
        AssertRange(index, RadixKeyRange.LessThan(string.Empty), []);
        AssertRange(index, RadixKeyRange.GreaterThan(string.Empty), "a", "aa", "ab", "b", "ba", "c");
    }

    [TestMethod]
    public void BufferedRanges_ApplyAdditionAndRemovalOverlaysBeforeAndAfterCompaction()
    {
        using var index = CreateIntegerIndex(RadixIndexMutationMode.Buffered);
        for (var value = 0; value < 20; value++)
        {
            index.Add(value, value);
        }

        index.Compact();
        Assert.IsTrue(index.Remove(5, 5));
        Assert.IsTrue(index.Remove(10, 10));
        index.Add(8, 800);
        index.Add(12, 1200);

        var range = RadixKeyRange.Between(5, 12);
        var expected = new[] { 6, 7, 8, 800, 9, 11, 12, 1200 };
        AssertRange(index, range, expected);

        var compacted = index.Compact();

        Assert.AreEqual(2, compacted.AddedCount);
        Assert.AreEqual(2, compacted.RemovedCount);
        AssertRange(index, range, expected);
    }

    [TestMethod]
    public void VisitInRange_VisitsEveryDuplicateAndReturnsItsCount()
    {
        using var index = CreateIntegerIndex(RadixIndexMutationMode.Direct);
        index.Add(1, 10);
        index.Add(2, 20);
        index.Add(2, 21);
        index.Add(3, 30);
        var visitedValues = new List<int>();

        var visited = index.VisitInRange(
            RadixKeyRange.Between(2, 3, includeUpperBound: false),
            visitedValues.Add);

        Assert.AreEqual(2, visited);
        CollectionAssert.AreEquivalent(new[] { 20, 21 }, visitedValues);
    }

    [TestMethod]
    public void VisitInRange_WhenVisitorThrows_ReleasesTraversalResourcesAndReadLock()
    {
        using var index = CreateIntegerIndex(RadixIndexMutationMode.Direct);
        index.Add(1, 10);
        index.Add(2, 20);
        var range = RadixKeyRange.Between(1, 2);

        Assert.ThrowsExactly<InvalidOperationException>(() =>
            index.VisitInRange(range, static _ => throw new InvalidOperationException("Synthetic visitor failure.")));

        index.Add(3, 30);
        Assert.AreEqual(3, index.Count);
    }

    [TestMethod]
    public void VeryLongRangeBounds_UsePooledEncodingBuffersWithoutChangingResults()
    {
        var lower = new string('a', 1_000);
        var middle = new string('b', 1_000);
        var upper = new string('c', 1_000);
        using var index = new RadixIndex<string, string>(RadixKeyCodecs.Utf16Ordinal);
        index.Add(lower, "lower");
        index.Add(middle, "middle");
        index.Add(upper, "upper");

        AssertRange(
            index,
            RadixKeyRange.Between(lower, upper, includeLowerBound: false),
            "middle",
            "upper");
    }

    [TestMethod]
    public void FindInRange_UsesConfiguredItemComparerForSnapshotOrdering()
    {
        using var index = new RadixIndex<int, string>(
            RadixKeyCodecs.Int32,
            itemComparer: Comparer<string>.Create(
                static (left, right) => string.CompareOrdinal(right, left)));
        index.Add(1, "a");
        index.Add(2, "c");
        index.Add(3, "b");

        CollectionAssert.AreEqual(
            new[] { "c", "b", "a" },
            index.FindInRange<List<string>>(RadixKeyRange.Between(1, 3)).ToArray());
    }

    [TestMethod]
    public void ByteArrayRanges_UseUnsignedLexicographicByteOrderingAcrossNode256()
    {
        using var index = new RadixIndex<byte[], int>(RadixKeyCodecs.ByteArray);
        index.Add([], -1);
        for (var value = 0; value <= byte.MaxValue; value++)
        {
            index.Add([(byte)value], value);
        }

        var results = index.FindInRange<List<int>>(
            RadixKeyRange.Between(new byte[] { 32 }, new byte[] { 63 }));

        Assert.HasCount(32, results);
        CollectionAssert.AreEqual(Enumerable.Range(32, 32).ToArray(), results.ToArray());
        Assert.AreEqual(257, index.CountInRange(RadixKeyRange.All<byte[]>()));
        Assert.AreEqual(1, index.CountInRange(RadixKeyRange.LessThan(new byte[] { 0 })));
    }

    [TestMethod]
    public void InvertedEncodedBounds_AreRejectedByEveryRangeOperation()
    {
        using var index = CreateIntegerIndex(RadixIndexMutationMode.Direct);
        var range = RadixKeyRange.Between(10, -10);

        Assert.ThrowsExactly<ArgumentException>(() => index.CountInRange(range));
        Assert.ThrowsExactly<ArgumentException>(() => index.FindInRange<List<int>>(range));
        Assert.ThrowsExactly<ArgumentException>(() => index.VisitInRange(range, static _ => { }));
    }

    [TestMethod]
    public void RangeFactories_ExposeBoundsAndValueEquality()
    {
        var first = RadixKeyRange.Between(10, 20, includeLowerBound: false);
        var second = RadixKeyRange.Between(10, 20, includeLowerBound: false);
        var all = RadixKeyRange.All<int>();

        Assert.AreEqual(first, second);
        Assert.IsTrue(first == second);
        Assert.IsFalse(first != second);
        Assert.AreEqual(first.GetHashCode(), second.GetHashCode());
        Assert.AreEqual(10, first.LowerBound);
        Assert.AreEqual(20, first.UpperBound);
        Assert.IsFalse(first.IncludeLowerBound);
        Assert.IsTrue(first.IncludeUpperBound);
        Assert.IsFalse(all.HasLowerBound);
        Assert.IsFalse(all.HasUpperBound);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = all.LowerBound);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = all.UpperBound);
        Assert.ThrowsExactly<ArgumentNullException>(() => RadixKeyRange.Between(null!, "upper"));
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void RandomizedRanges_MatchReferenceModelInBothMutationModes()
    {
        foreach (var mode in new[] { RadixIndexMutationMode.Direct, RadixIndexMutationMode.Buffered })
        {
            AssertRandomizedRanges(mode);
        }
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public async Task ConcurrentRangeReadersAndWriters_ProduceDeterministicFinalState()
    {
        using var index = CreateIntegerIndex(RadixIndexMutationMode.Direct);
        using var start = new ManualResetEventSlim();
        var writers = Enumerable.Range(0, 4)
            .Select(worker => Task.Run(() =>
            {
                start.Wait();
                var first = worker * 2_500;
                for (var value = first; value < first + 2_500; value++)
                {
                    index.Add(value, value);
                }
            }))
            .ToArray();
        var readers = Enumerable.Range(0, 4)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                for (var iteration = 0; iteration < 500; iteration++)
                {
                    _ = index.CountInRange(RadixKeyRange.Between(1_000, 8_999));
                }
            }))
            .ToArray();

        start.Set();
        await Task.WhenAll(writers.Concat(readers));

        Assert.AreEqual(8_000, index.CountInRange(RadixKeyRange.Between(1_000, 8_999)));
    }

    [TestMethod]
    public void DisposedIndex_RejectsRangeOperations()
    {
        var index = CreateIntegerIndex(RadixIndexMutationMode.Direct);
        var range = RadixKeyRange.Between(1, 2);
        index.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => index.CountInRange(range));
        Assert.ThrowsExactly<ObjectDisposedException>(() => index.FindInRange<List<int>>(range));
        Assert.ThrowsExactly<ObjectDisposedException>(() => index.VisitInRange(range, static _ => { }));
    }

    private static RadixIndex<int, int> CreateIntegerIndex(RadixIndexMutationMode mutationMode)
        => new(
            RadixKeyCodecs.Int32,
            new RadixIndexOptions
            {
                MutationMode = mutationMode,
                AutomaticCompactionThreshold = 0
            });

    private static void AssertRandomizedRanges(RadixIndexMutationMode mode)
    {
        const int entryCount = 3_000;
        const int queryCount = 600;
        var random = new Random(719_311 + (int)mode);
        var active = new Dictionary<int, int>();
        using var index = CreateIntegerIndex(mode);

        for (var item = 0; item < entryCount; item++)
        {
            var key = random.Next(-1_000, 1_001);
            active.Add(item, key);
            index.Add(key, item);
        }

        if (mode == RadixIndexMutationMode.Buffered)
        {
            index.Compact();
        }

        foreach (var item in active.Keys.Where(static item => item % 7 == 0).ToArray())
        {
            var key = active[item];
            Assert.IsTrue(index.Remove(key, item));
            active.Remove(item);
        }

        for (var item = entryCount; item < entryCount + 300; item++)
        {
            var key = random.Next(-1_000, 1_001);
            active.Add(item, key);
            index.Add(key, item);
        }

        for (var query = 0; query < queryCount; query++)
        {
            var lower = random.Next(-1_100, 1_101);
            var upper = random.Next(lower, 1_102);
            var includeLower = random.Next(2) == 0;
            var includeUpper = random.Next(2) == 0;
            var range = RadixKeyRange.Between(lower, upper, includeLower, includeUpper);
            var expected = active
                .Where(pair => (pair.Value > lower || (includeLower && pair.Value == lower))
                    && (pair.Value < upper || (includeUpper && pair.Value == upper)))
                .Select(static pair => pair.Key)
                .Order()
                .ToArray();
            var actual = index.FindInRange<List<int>>(range).Order().ToArray();
            var visited = new List<int>();
            var visitCount = index.VisitInRange(range, visited.Add);

            CollectionAssert.AreEqual(expected, actual, $"{mode}, query {query}");
            CollectionAssert.AreEqual(expected, visited.Order().ToArray(), $"{mode}, visit {query}");
            Assert.AreEqual(expected.Length, index.CountInRange(range), $"{mode}, count {query}");
            Assert.AreEqual(expected.Length, visitCount, $"{mode}, visit count {query}");
        }
    }

    private static void AssertRange<TItem>(
        RadixIndex<int, TItem> index,
        RadixKeyRange<int> range,
        params TItem[] expected)
    {
        var actual = index.FindInRange<List<TItem>>(range).ToArray();
        var visited = new List<TItem>();
        var visitedCount = index.VisitInRange(range, visited.Add);

        CollectionAssert.AreEquivalent(expected, actual);
        CollectionAssert.AreEquivalent(expected, visited.ToArray());
        Assert.AreEqual(expected.Length, index.CountInRange(range));
        Assert.AreEqual(expected.Length, visitedCount);
    }

    private static void AssertRange<TItem>(
        RadixIndex<string, TItem> index,
        RadixKeyRange<string> range,
        params TItem[] expected)
    {
        var actual = index.FindInRange<List<TItem>>(range).ToArray();
        var visited = new List<TItem>();
        var visitedCount = index.VisitInRange(range, visited.Add);

        CollectionAssert.AreEquivalent(expected, actual);
        CollectionAssert.AreEquivalent(expected, visited.ToArray());
        Assert.AreEqual(expected.Length, index.CountInRange(range));
        Assert.AreEqual(expected.Length, visitedCount);
    }
}
