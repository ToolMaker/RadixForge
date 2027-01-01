// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class RadixIndexStressTests
{
    [TestMethod]
    public void OrdinalIgnoreCase_ParallelMixedKeysMatchRuntimeWithoutSharingInputBuffers()
    {
        var codec = RadixKeyCodecs.Utf16OrdinalIgnoreCase;
        // The last three strings deliberately compete for the same cache slot.
        string[] keys = ["Été", "Δοκιμή", "東京", "ßſİı", "A\0éB", "σςΣ", "𐐨A𐐀", "ø\ud800ñ\udc00",
            "\u00e9\u10e9\u20e9", "\ufe79\uf0e9\u00e9", "\u10e9\u00e9"];
        Parallel.For(0, 64, iteration =>
        {
            Span<byte> encoded = stackalloc byte[64];
            for (var j = 0; j < keys.Length; j++)
            {
                var key = keys[(iteration + j) % keys.Length];
                var length = codec.Encode(key, encoded);
                Assert.AreEqual(2 * key.Length, length);
                for (var offset = 0; offset < key.Length;)
                {
                    var pair = char.IsSurrogatePair(key, offset);
                    var part = key.Substring(offset, pair ? 2 : 1);
                    var upper = part.ToUpperInvariant();
                    var expected = string.Equals(part, upper, StringComparison.OrdinalIgnoreCase) ? upper : part;
                    foreach (var unit in expected)
                    {
                        Assert.AreEqual(unit, (char)((encoded[2 * offset] << 8) | encoded[2 * offset + 1]));
                        offset++;
                    }
                }
            }
        });
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void RandomizedOperations_MatchReferenceModel()
    {
        const int initialCount = 3_000;
        const int operationCount = 12_000;
        var random = new Random(483_921);
        var active = new Dictionary<string, string>(StringComparer.Ordinal);
        using var index = CreateIndex();
        var nextId = 0;

        for (var i = 0; i < initialCount; i++)
        {
            AddRandomEntry(index, active, random, ref nextId);
        }

        index.Compact();

        for (var operation = 0; operation < operationCount; operation++)
        {
            var choice = random.Next(100);
            if (choice < 45 || active.Count == 0)
            {
                AddRandomEntry(index, active, random, ref nextId);
            }
            else if (choice < 75)
            {
                var selected = active.ElementAt(random.Next(active.Count));

                Assert.IsTrue(index.Remove(selected.Value, selected.Key));
                active.Remove(selected.Key);
            }
            else
            {
                AssertQueriesMatchReference(index, active, random);
            }

            if (operation % 251 == 0)
            {
                index.Compact();
            }
        }

        index.Compact();

        Assert.AreEqual(active.Count, index.Count);
        AssertSetEquals(active.Keys, index.FindByPrefix<List<string>>(string.Empty), "final full-prefix query");
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void HighFanInReverseRemoval_RemainsCorrectBeforeAndAfterCompaction()
    {
        const int count = 10_000;
        const int removedCount = count / 2;
        using var index = CreateIndex();

        for (var id = 0; id < count; id++)
        {
            index.Add("active", $"record/{id:D8}");
        }

        index.Compact();

        for (var id = count - 1; id >= count - removedCount; id--)
        {
            Assert.IsTrue(index.Remove("active", $"record/{id:D8}"));
        }

        var expected = Enumerable.Range(0, count - removedCount)
            .Select(static id => $"record/{id:D8}");

        Assert.AreEqual(count - removedCount, index.Count);
        Assert.AreEqual(count - removedCount, index.CountExact("active"));
        AssertSetEquals(expected, index.FindExact<List<string>>("active"), "pre-compaction high-fan-in query");

        var result = index.Compact();

        Assert.AreEqual(removedCount, result.RemovedCount);
        Assert.AreEqual(count - removedCount, index.Count);
        Assert.AreEqual(count - removedCount, index.CountExact("active"));
        AssertSetEquals(expected, index.FindExact<List<string>>("active"), "post-compaction high-fan-in query");
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public async Task ConcurrentReadersWritersAndCompaction_ProduceDeterministicFinalState()
    {
        const int writerCount = 8;
        const int entriesPerWriter = 2_500;
        using var index = CreateIndex();
        using var start = new ManualResetEventSlim();

        var writers = Enumerable.Range(0, writerCount)
            .Select(writer => Task.Run(() =>
            {
                start.Wait();
                for (var id = 0; id < entriesPerWriter; id++)
                {
                    index.Add($"writer-{writer:D2}-{id:D8}", $"physical/{writer:D2}/{id:D8}");
                    if ((id & 255) == 0)
                    {
                        index.Compact();
                    }
                }
            }))
            .ToArray();

        var readers = Enumerable.Range(0, 8)
            .Select(reader => Task.Run(() =>
            {
                start.Wait();
                for (var iteration = 0; iteration < 2_000; iteration++)
                {
                    _ = index.FindByPrefix<List<string>>($"writer-{(reader + iteration) % writerCount:D2}-").Count;
                }
            }))
            .ToArray();

        start.Set();
        await Task.WhenAll(writers.Concat(readers));
        index.Compact();

        var allItems = index.FindByPrefix<List<string>>(string.Empty);
        Assert.AreEqual(writerCount * entriesPerWriter, index.Count);
        Assert.HasCount(writerCount * entriesPerWriter, allItems);
        Assert.AreEqual(allItems.Count, allItems.Distinct(StringComparer.Ordinal).Count());
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public async Task ConcurrentOwnedAddsAndRemoves_LeaveOnlyExpectedItems()
    {
        const int workerCount = 8;
        const int entriesPerWorker = 1_000;
        using var index = CreateIndex();
        using var start = new ManualResetEventSlim();

        var workers = Enumerable.Range(0, workerCount)
            .Select(worker => Task.Run(() =>
            {
                start.Wait();
                for (var id = 0; id < entriesPerWorker; id++)
                {
                    var value = $"group-{id % 20:D2}";
                    var physicalKey = $"owned/{worker:D2}/{id:D8}";
                    index.Add(value, physicalKey);
                    if ((id & 63) == 0)
                    {
                        index.Compact();
                    }

                    if ((id & 1) == 0)
                    {
                        Assert.IsTrue(index.Remove(value, physicalKey));
                    }
                }
            }))
            .ToArray();

        start.Set();
        await Task.WhenAll(workers);
        index.Compact();

        var expected = Enumerable.Range(0, workerCount)
            .SelectMany(worker => Enumerable.Range(0, entriesPerWorker)
                .Where(static id => (id & 1) == 1)
                .Select(id => $"owned/{worker:D2}/{id:D8}"));

        Assert.AreEqual(workerCount * entriesPerWorker / 2, index.Count);
        AssertSetEquals(expected, index.FindByPrefix<List<string>>(string.Empty), "concurrent owned mutations");
    }

    [TestMethod]
    public void AddRange_WhenSourceThrows_DoesNotPartiallyMutateIndex()
    {
        using var index = CreateIndex();
        index.Add("existing", "physical/existing");

        Assert.ThrowsExactly<InvalidOperationException>(() => index.AddRange(ThrowingEntries()));

        Assert.AreEqual(1, index.Count);
        CollectionAssert.AreEqual(
            new[] { "physical/existing" },
            index.FindExact<List<string>>("existing").ToArray());
        Assert.IsEmpty(index.FindExact<List<string>>("partial"));
    }

    [TestMethod]
    public void UnicodeSurrogatePair_UsesConsistentUtf16Paths()
    {
        const string value = "A\U0001F600Z";
        using var index = CreateIndex();

        index.Add(value, "emoji");

        CollectionAssert.AreEqual(new[] { "emoji" }, index.FindExact<List<string>>(value).ToArray());
        CollectionAssert.AreEqual(new[] { "emoji" }, index.FindByPrefix<List<string>>("A\ud83d").ToArray());
        Assert.IsEmpty(index.FindByPrefix<List<string>>("A\ude00"));
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void OrdinalIgnoreCaseNormalizer_MatchesRuntimeEquivalenceClassesAcrossBmp()
    {
        var foldedByClass = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Span<byte> encoded = stackalloc byte[2];

        for (var codeUnit = (int)char.MinValue; codeUnit <= char.MaxValue; codeUnit++)
        {
            var key = ((char)codeUnit).ToString();
            Assert.AreEqual(2, RadixKeyCodecs.Utf16OrdinalIgnoreCase.Encode(key, encoded));
            var folded = ((char)((encoded[0] << 8) | encoded[1])).ToString();

            Assert.IsTrue(
                string.Equals(key, folded, StringComparison.OrdinalIgnoreCase),
                $"U+{codeUnit:X4} did not remain in its ordinal-ignore-case class.");

            if (foldedByClass.TryGetValue(key, out var expected))
            {
                Assert.AreEqual(
                    expected,
                    folded,
                    $"U+{codeUnit:X4} did not normalize to its class representative.");
            }
            else
            {
                foldedByClass.Add(key, folded);
            }
        }
    }

    [TestMethod]
    public void DeepSharedPath_AddRemoveAndCompactionRemainCorrect()
    {
        var shared = new string('x', 512);
        var first = shared + "a";
        var second = shared + "b";
        using var index = CreateIndex();

        index.Add(first, "first");
        index.Compact();
        index.Add(second, "second");
        index.Compact();

        AssertSetEquals(new[] { "first", "second" }, index.FindByPrefix<List<string>>(shared), "deep shared prefix");
        Assert.IsTrue(index.Remove(first, "first"));
        index.Compact();
        CollectionAssert.AreEqual(new[] { "second" }, index.FindByPrefix<List<string>>(shared).ToArray());
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void VeryDeepSharedPath_AddCompactionIsIterative()
    {
        var key = new string('x', 50_000);
        using var index = CreateIndex();

        index.Add(key, "first");
        index.Compact();
        index.Add(key, "second");

        var result = index.Compact();

        Assert.AreEqual(1, result.AddedCount);
        CollectionAssert.AreEqual(new[] { "first", "second" }, index.FindExact<List<string>>(key).ToArray());
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void VeryDeepSharedPath_RemoveCompactionIsIterative()
    {
        var key = new string('x', 50_000);
        using var index = CreateIndex();
        index.Add(key, "first");
        index.Add(key, "second");
        index.Compact();

        Assert.IsTrue(index.Remove(key, "first"));
        var result = index.Compact();

        Assert.AreEqual(1, result.RemovedCount);
        CollectionAssert.AreEqual(new[] { "second" }, index.FindExact<List<string>>(key).ToArray());
    }

    [TestMethod]
    [DataRow(RadixIndexMutationMode.Direct)]
    [DataRow(RadixIndexMutationMode.Buffered)]
    public void BatchBuffers_ValidateBeforeWritingAndPreserveLongSiblings(RadixIndexMutationMode mode)
    {
        using var index = new RadixIndex<string, int>(new TestBatchCodec(), new RadixIndexOptions
        {
            MutationMode = mode,
            AutomaticCompactionThreshold = 0
        });
        var common = new string('x', 600);
        var huge = common + new string('z', 34_000);
        var items = Enumerable.Range(0, 240).Select(i => (Key: common + i, Item: i)).ToList();
        items.AddRange([("", 700), (common, 701), (huge, 702), (huge + "x", 703), (common + "Ω", 704)]);
        index.Add("previous", -1);
        Assert.ThrowsExactly<InvalidOperationException>(() => index.AddRange(items.Append(("wrong", 800))));
        Assert.ThrowsExactly<FormatException>(() => index.AddRange(items.Append(("throw", 801))));
        Assert.AreEqual(1, index.Count);
        Assert.AreEqual(0, index.CountByPrefix(common));

        Assert.AreEqual(items.Count, index.AddRange(items));
        index.Compact();
        foreach (var (key, value) in items)
        {
            Assert.AreEqual(value, index.FindExact<List<int>>(key).Single());
        }

        Assert.IsTrue(index.Remove(huge, 702));
        Assert.IsTrue(index.Remove(common + "1", 1));
        index.Add(huge, 805);
        index.Add(common + "1", 806);
        index.Compact();
        Assert.AreEqual(805, index.FindExact<List<int>>(huge).Single());
        Assert.AreEqual(703, index.FindExact<List<int>>(huge + "x").Single());
        Assert.AreEqual(704, index.FindExact<List<int>>(common + "Ω").Single());
        Assert.AreEqual(806, index.FindExact<List<int>>(common + "1").Single());
        Assert.AreEqual(700, index.FindExact<List<int>>("").Single());
    }

    private sealed class TestBatchCodec : IRadixKeyCodec<string>
    {
        public int GetEncodedLength(string key) => key is "throw" or "wrong"
            ? 2048 : RadixKeyCodecs.Utf16Ordinal.GetEncodedLength(key);

        public int Encode(string key, Span<byte> destination)
        {
            if (key is "throw" or "wrong")
            {
                destination.Fill(0x45);
                if (key == "throw") throw new FormatException("Simulated partial encode.");
                return destination.Length - 1;
            }

            return RadixKeyCodecs.Utf16Ordinal.Encode(key, destination);
        }
    }

    [TestMethod]
    [DataRow(RadixIndexMutationMode.Direct)]
    [DataRow(RadixIndexMutationMode.Buffered)]
    public void AdaptiveChildStorage_CrossesAllGrowthAndShrinkBoundaries(RadixIndexMutationMode mode)
    {
        var options = new RadixIndexOptions { MutationMode = mode, AutomaticCompactionThreshold = 0 };
        using var index = new RadixIndex<byte, int>(RadixKeyCodecs.Byte, options);
        // Keep the extreme byte values alive while repeatedly creating holes
        // in the middle of the index and promoting the shrunken node again.
        var keys = new byte[] { 0, 255 }.Concat(Enumerable.Range(1, 62).Select(i => (byte)(i * 3))).ToArray();
        var count = 0;
        foreach (var size in new[] { 4, 5, 4, 17, 16, 49, 48, 49, 37, 36, 49, 12, 17, 3, 5, 2, 64 })
        {
            while (count < size)
            {
                index.Add(keys[count], keys[count]);
                count++;
            }

            while (count > size)
            {
                count--;
                Assert.IsTrue(index.Remove(keys[count], keys[count]));
            }

            var expected = keys.Take(size).Select(key => (int)key).ToArray();
            CollectionAssert.AreEquivalent(expected, index.FindInRange<List<int>>(RadixKeyRange.All<byte>()).ToArray());
            index.Compact();
            Assert.AreEqual(size, index.CountByPrefix(0, 0));
            Assert.AreEqual(size - 2, index.CountInRange(RadixKeyRange.Between<byte>(1, 254)));
            CollectionAssert.AreEquivalent(expected, index.FindByPrefix<List<int>>(0, 0).ToArray());
            foreach (var key in keys)
            {
                Assert.AreEqual(expected.Contains(key) ? 1 : 0, index.CountExact(key));
            }
        }
    }

    [TestMethod]
    public void DirectExactSnapshots_PreserveComparerTiesAndFirstDuplicateRemoval()
    {
        var comparer = Comparer<int>.Create((left, right) => (left % 3).CompareTo(right % 3));
        using var sorted = new RadixIndex<string, int>(RadixKeyCodecs.Utf16Ordinal, itemComparer: comparer);
        using var insertionOrder = new RadixIndex<string, int>(RadixKeyCodecs.Utf16Ordinal);
        foreach (var value in Enumerable.Range(0, 96))
        {
            sorted.Add("same", value);
            insertionOrder.Add("same", value % 17);
        }

        CollectionAssert.AreEqual(sorted.FindByPrefix<List<int>>("same").ToArray(), sorted.FindExact<List<int>>("same").ToArray());
        Assert.IsTrue(insertionOrder.Remove("same", 3));
        var expected = Enumerable.Range(0, 96).Where(i => i != 3).Select(i => i % 17).ToArray();
        CollectionAssert.AreEqual(expected, insertionOrder.FindExact<List<int>>("same").ToArray());
    }

    [TestMethod]
    public void IgnoreCaseEncoding_PreservesMixedUtf16AndRespectsDestinationSlice()
    {
        const string key = "early\0\u03c2\ud801\udc28-a\ud800-B\udfff" + "late/END";
        var sigma = string.Equals("ς", "Σ", StringComparison.OrdinalIgnoreCase) ? "Σ" : "ς";
        var deseret = string.Equals("\U00010428", "\U00010400", StringComparison.OrdinalIgnoreCase)
            ? "\U00010400"
            : "\U00010428";
        var expected = "EARLY\0" + sigma + deseret + "-A\ud800-B\udfffLATE/END";
        var codec = RadixKeyCodecs.Utf16OrdinalIgnoreCase;
        var length = codec.GetEncodedLength(key);
        var bytes = Enumerable.Repeat((byte)0xcc, length + 2).ToArray();
        Assert.ThrowsExactly<ArgumentException>(() => codec.Encode(key, bytes.AsSpan(1, length - 1)));
        Assert.AreEqual(length, codec.Encode(key, bytes.AsSpan(1)));
        Assert.AreEqual((byte)0xcc, bytes[0]);
        Assert.AreEqual((byte)0xcc, bytes[^1]);
        var ordinal = new byte[length];
        RadixKeyCodecs.Utf16Ordinal.Encode(expected, ordinal);
        CollectionAssert.AreEqual(ordinal, bytes[1..^1]);
    }

    [TestMethod]
    public void AdaptiveChildStorage_PromotesAndDemotesWithoutLosingBranches()
    {
        using var index = CreateIndex();

        index.Add("aa", "first");
        index.Add("ab", "second");
        index.Compact();

        Assert.IsTrue(index.Remove("ab", "second"));
        index.Compact();
        CollectionAssert.AreEqual(new[] { "first" }, index.FindByPrefix<List<string>>("a").ToArray());

        index.Add("ac", "third");
        index.Compact();

        AssertSetEquals(new[] { "first", "third" }, index.FindByPrefix<List<string>>("a"), "re-promoted branch");
        Assert.AreEqual(1, index.CountExact("aa"));
        Assert.AreEqual(0, index.CountExact("ab"));
        Assert.AreEqual(1, index.CountExact("ac"));
    }

    private static RadixIndex<string, string> CreateIndex()
        => new(
            RadixKeyCodecs.Utf16Ordinal,
            options: new RadixIndexOptions
            {
                MutationMode = RadixIndexMutationMode.Buffered,
                AutomaticCompactionThreshold = 0
            },
            itemEqualityComparer: StringComparer.Ordinal);

    private static void AddRandomEntry(
        RadixIndex<string, string> index,
        IDictionary<string, string> active,
        Random random,
        ref int nextId)
    {
        var value = $"group-{random.Next(200):D3}";
        var physicalKey = $"differential/{nextId++:D8}";
        index.Add(value, physicalKey);
        active.Add(physicalKey, value);
    }

    private static void AssertQueriesMatchReference(
        RadixIndex<string, string> index,
        IReadOnlyDictionary<string, string> active,
        Random random)
    {
        var bucket = random.Next(200);
        var exact = $"group-{bucket:D3}";
        var expectedExact = active
            .Where(pair => string.Equals(pair.Value, exact, StringComparison.Ordinal))
            .Select(static pair => pair.Key)
            .ToArray();
        AssertSetEquals(expectedExact, index.FindExact<List<string>>(exact), $"exact query '{exact}'");
        Assert.AreEqual(expectedExact.Length, index.CountExact(exact));

        var prefix = random.Next(4) switch
        {
            0 => string.Empty,
            1 => "group-",
            2 => $"group-{bucket / 10:D2}",
            _ => exact
        };
        var expectedPrefix = active
            .Where(pair => pair.Value.StartsWith(prefix, StringComparison.Ordinal))
            .Select(static pair => pair.Key)
            .ToArray();
        AssertSetEquals(expectedPrefix, index.FindByPrefix<List<string>>(prefix), $"prefix query '{prefix}'");
        Assert.AreEqual(expectedPrefix.Length, index.CountByPrefix(prefix));
    }

    private static void AssertSetEquals(
        IEnumerable<string> expected,
        IEnumerable<string> actual,
        string context)
    {
        var expectedSet = expected.ToHashSet(StringComparer.Ordinal);
        var actualSet = actual.ToHashSet(StringComparer.Ordinal);
        Assert.IsTrue(
            expectedSet.SetEquals(actualSet),
            $"{context}: expected {expectedSet.Count} items, found {actualSet.Count}.");
    }

    private static IEnumerable<(string Key, string Item)> ThrowingEntries()
    {
        yield return ("partial", "physical/partial");
        throw new InvalidOperationException("Synthetic source failure.");
    }
}
