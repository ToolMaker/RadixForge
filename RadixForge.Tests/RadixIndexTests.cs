// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class RadixIndexTests
{
    [TestMethod]
    public void OrdinalStrings_ExactPrefixAndEmptyKeyRemainDistinct()
    {
        using var index = CreateStringIndex();
        index.Add(string.Empty, "empty");
        index.Add("catalog", "catalog");
        index.Add("cat", "cat");
        index.Add("cater", "cater");
        index.Add("dog", "dog");

        CollectionAssert.AreEqual(new[] { "cat" }, index.FindExact("cat").ToArray());
        CollectionAssert.AreEqual(
            new[] { "cat", "catalog", "cater" },
            index.FindByPrefix("cat").Order().ToArray());
        Assert.AreEqual(5, index.CountByPrefix(string.Empty));
        CollectionAssert.AreEqual(new[] { "empty" }, index.FindExact(string.Empty).ToArray());
    }

    [TestMethod]
    public void PrefixEndingInsideCompressedSegment_ReturnsWholeSubtree()
    {
        using var index = CreateStringIndex();
        index.Add("abcdefghijklmnop", "first");
        index.Add("abcdefghijkzzzzz", "second");

        CollectionAssert.AreEquivalent(
            new[] { "first", "second" },
            index.FindByPrefix("abcde").ToArray());
        Assert.AreEqual(0, index.CountByPrefix("abcdf"));
    }

    [TestMethod]
    public void DuplicateValues_AreCountedAndRemovedOneAtATime()
    {
        using var index = CreateStringIndex();
        index.Add("same", "value");
        index.Add("same", "value");

        Assert.AreEqual(2, index.CountExact("same"));
        Assert.IsTrue(index.Remove("same", "value"));
        Assert.AreEqual(1, index.CountExact("same"));
        Assert.IsTrue(index.Remove("same", "value"));
        Assert.IsFalse(index.Remove("same", "value"));
    }

    [TestMethod]
    public void BufferedMode_MaintainsVisibleStateBeforeAndAfterCompaction()
    {
        using var index = CreateStringIndex(RadixIndexMutationMode.Buffered);
        index.Add("user/1", "first");
        index.Add("user/2", "second");
        Assert.AreEqual(2, index.PendingAdditionCount);

        var firstCompaction = index.Compact();
        Assert.AreEqual(new RadixIndexCompactionResult(2, 0), firstCompaction);
        Assert.IsTrue(index.Remove("user/1", "first"));
        index.Add("user/3", "third");

        CollectionAssert.AreEquivalent(
            new[] { "second", "third" },
            index.FindByPrefix("user/").ToArray());
        Assert.AreEqual(1, index.PendingAdditionCount);
        Assert.AreEqual(1, index.PendingRemovalCount);

        var secondCompaction = index.Compact();
        Assert.AreEqual(new RadixIndexCompactionResult(1, 1), secondCompaction);
        CollectionAssert.AreEquivalent(
            new[] { "second", "third" },
            index.FindByPrefix("user/").ToArray());
    }

    [TestMethod]
    public void BufferedMode_RemovesPendingAdditionWithoutCreatingTombstone()
    {
        using var index = CreateStringIndex(RadixIndexMutationMode.Buffered);
        index.Add("key", "value");

        Assert.IsTrue(index.Remove("key", "value"));
        Assert.AreEqual(0, index.Count);
        Assert.AreEqual(0, index.PendingAdditionCount);
        Assert.AreEqual(0, index.PendingRemovalCount);
    }

    [TestMethod]
    public void AutomaticCompaction_FoldsPendingMutationsAtThreshold()
    {
        using var index = new RadixIndex<string, string>(
            RadixKeyCodecs.Utf16Ordinal,
            new RadixIndexOptions
            {
                MutationMode = RadixIndexMutationMode.Buffered,
                AutomaticCompactionThreshold = 2
            });

        index.Add("a", "a");
        index.Add("b", "b");

        Assert.AreEqual(0, index.PendingAdditionCount);
        Assert.AreEqual(2, index.Count);
    }

    [TestMethod]
    public void OrdinalIgnoreCaseCodec_MatchesUnicodeAndSupplementaryCasePairs()
    {
        using var index = new RadixIndex<string, string>(
            RadixKeyCodecs.Utf16OrdinalIgnoreCase);
        var deseretLower = char.ConvertFromUtf32(0x10428);
        var deseretUpper = char.ConvertFromUtf32(0x10400);
        index.Add("σigma", "sigma");
        index.Add(deseretLower + "name", "deseret");

        CollectionAssert.AreEqual(new[] { "sigma" }, index.FindExact("ΣIGMA").ToArray());
        CollectionAssert.AreEqual(
            new[] { "deseret" },
            index.FindByPrefix(deseretUpper).ToArray());
    }

    [TestMethod]
    public void Utf16OrdinalCodec_PreservesUnpairedSurrogates()
    {
        using var index = CreateStringIndex();
        var key = "a\ud800b";
        index.Add(key, "value");

        CollectionAssert.AreEqual(new[] { "value" }, index.FindExact(key).ToArray());
        Assert.AreEqual(1, index.CountByPrefix("a\ud800"));
    }

    [TestMethod]
    public void SignedIntegerCodec_PreservesOrderAndSupportsHighBytePartitions()
    {
        using var index = new RadixIndex<int, int>(RadixKeyCodecs.Int32);
        var values = new[] { int.MaxValue, -1, 0, int.MinValue, -100, 100 };
        foreach (var value in values)
        {
            index.Add(value, value);
        }

        CollectionAssert.AreEqual(
            values.Order().ToArray(),
            index.FindByPrefix(0, encodedPrefixLength: 0).ToArray());
        Assert.AreEqual(2, index.CountByPrefix(-1, encodedPrefixLength: 1));
        CollectionAssert.AreEqual(new[] { -1 }, index.FindExact(-1).ToArray());
    }

    [TestMethod]
    public void ByteArrayCodec_CopiesCallerKeyAndSupportsAllChildShapes()
    {
        using var index = new RadixIndex<byte[], int>(RadixKeyCodecs.ByteArray);
        var key = new byte[] { 1, 2, 3 };
        index.Add(key, 123);
        key[0] = 99;

        CollectionAssert.AreEqual(
            new[] { 123 },
            index.FindExact(new byte[] { 1, 2, 3 }).ToArray());

        for (var value = 0; value <= byte.MaxValue; value++)
        {
            index.Add(new[] { (byte)value, (byte)255 }, value);
        }

        for (var value = 0; value <= byte.MaxValue; value += 2)
        {
            Assert.IsTrue(index.Remove(new[] { (byte)value, (byte)255 }, value));
        }

        for (var value = 1; value <= byte.MaxValue; value += 2)
        {
            Assert.AreEqual(1, index.CountExact(new[] { (byte)value, (byte)255 }));
        }
    }

    [TestMethod]
    public void Visitor_ComputesResultsWithoutAResultCollection()
    {
        using var index = new RadixIndex<string, int>(RadixKeyCodecs.Utf16Ordinal);
        index.Add("aa", 10);
        index.Add("ab", 20);
        index.Add("b", 30);
        var sum = 0;

        var visited = index.VisitByPrefix("a", value => sum += value);

        Assert.AreEqual(2, visited);
        Assert.AreEqual(30, sum);
    }

    [TestMethod]
    public void Snapshot_RemainsStableAfterMutation()
    {
        using var index = CreateStringIndex();
        index.Add("key", "value");
        var snapshot = index.FindExact("key");

        index.Remove("key", "value");

        CollectionAssert.AreEqual(new[] { "value" }, snapshot.ToArray());
    }

    [TestMethod]
    public void LazyEnumeration_HoldsReadLockUntilDisposed()
    {
        using var index = CreateStringIndex();
        index.Add("key", "value");
        using var enumerator = index.EnumerateByPrefix("k").GetEnumerator();
        Assert.IsTrue(enumerator.MoveNext());

        var writer = Task.Run(() => index.Add("other", "other"));
        Thread.Sleep(100);

        Assert.IsFalse(writer.IsCompleted);
        enumerator.Dispose();
        Assert.IsTrue(writer.Wait(TimeSpan.FromSeconds(2)));
    }

    [TestMethod]
    public async Task ConcurrentOwnedWrites_ProduceDeterministicFinalState()
    {
        using var index = new RadixIndex<int, int>(RadixKeyCodecs.Int32);
        var writers = Enumerable.Range(0, 8)
            .Select(worker => Task.Run(() =>
            {
                var start = worker * 2_000;
                for (var value = start; value < start + 2_000; value++)
                {
                    index.Add(value, value);
                }
            }))
            .ToArray();

        await Task.WhenAll(writers);

        Assert.AreEqual(16_000, index.Count);
        Assert.AreEqual(16_000, index.CountByPrefix(0, encodedPrefixLength: 0));
    }

    [TestMethod]
    public void VeryLongKeys_DoNotRequireRecursiveTraversal()
    {
        using var index = CreateStringIndex(RadixIndexMutationMode.Buffered);
        var key = new string('x', 100_000);
        index.Add(key, "first");
        index.Compact();
        index.Add(key, "second");
        index.Compact();

        Assert.IsTrue(index.Remove(key, "first"));
        index.Compact();

        CollectionAssert.AreEqual(new[] { "second" }, index.FindExact(key).ToArray());
    }

    [TestMethod]
    public void InvalidPrefixLength_Throws()
    {
        using var index = new RadixIndex<int, int>(RadixKeyCodecs.Int32);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => index.CountByPrefix(1, -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => index.CountByPrefix(1, 5));
    }

    [TestMethod]
    public void InvalidCodecLengthContract_ThrowsWithoutMutatingIndex()
    {
        using var index = new RadixIndex<string, string>(new BrokenCodec());

        Assert.ThrowsExactly<InvalidOperationException>(() => index.Add("key", "value"));
        Assert.AreEqual(0, index.Count);
    }

    [TestMethod]
    public void DisposedIndex_RejectsOperationsAndCanBeDisposedAgain()
    {
        var index = CreateStringIndex();
        index.Dispose();
        index.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = index.Count);
        Assert.ThrowsExactly<ObjectDisposedException>(() => index.Add("key", "value"));
    }

    private static RadixIndex<string, string> CreateStringIndex(
        RadixIndexMutationMode mutationMode = RadixIndexMutationMode.Direct)
        => new(
            RadixKeyCodecs.Utf16Ordinal,
            new RadixIndexOptions
            {
                MutationMode = mutationMode,
                AutomaticCompactionThreshold = 0
            },
            itemEqualityComparer: StringComparer.Ordinal);

    private sealed class BrokenCodec : IRadixKeyCodec<string>
    {
        public int GetEncodedLength(string key) => 4;

        public int Encode(string key, Span<byte> destination) => 3;
    }
}
