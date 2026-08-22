using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class RadixIndexStressTests
{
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
        AssertSetEquals(active.Keys, index.FindByPrefix(string.Empty), "final full-prefix query");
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
        AssertSetEquals(expected, index.FindExact("active"), "pre-compaction high-fan-in query");

        var result = index.Compact();

        Assert.AreEqual(removedCount, result.RemovedCount);
        Assert.AreEqual(count - removedCount, index.Count);
        Assert.AreEqual(count - removedCount, index.CountExact("active"));
        AssertSetEquals(expected, index.FindExact("active"), "post-compaction high-fan-in query");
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
                    _ = index.FindByPrefix($"writer-{(reader + iteration) % writerCount:D2}-").Count;
                }
            }))
            .ToArray();

        start.Set();
        await Task.WhenAll(writers.Concat(readers));
        index.Compact();

        var allItems = index.FindByPrefix(string.Empty);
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
        AssertSetEquals(expected, index.FindByPrefix(string.Empty), "concurrent owned mutations");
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
            index.FindExact("existing").ToArray());
        Assert.IsEmpty(index.FindExact("partial"));
    }

    [TestMethod]
    public void UnicodeSurrogatePair_UsesConsistentUtf16Paths()
    {
        const string value = "A\U0001F600Z";
        using var index = CreateIndex();

        index.Add(value, "emoji");

        CollectionAssert.AreEqual(new[] { "emoji" }, index.FindExact(value).ToArray());
        CollectionAssert.AreEqual(new[] { "emoji" }, index.FindByPrefix("A\ud83d").ToArray());
        Assert.IsEmpty(index.FindByPrefix("A\ude00"));
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void OrdinalIgnoreCaseNormalizer_MatchesRuntimeEquivalenceClassesAcrossBmp()
    {
        var foldedByClass = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var codeUnit = (int)char.MinValue; codeUnit <= char.MaxValue; codeUnit++)
        {
            var key = ((char)codeUnit).ToString();
            var folded = OrdinalStringKeyNormalizer.Normalize(
                key,
                StringComparison.OrdinalIgnoreCase);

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

        AssertSetEquals(new[] { "first", "second" }, index.FindByPrefix(shared), "deep shared prefix");
        Assert.IsTrue(index.Remove(first, "first"));
        index.Compact();
        CollectionAssert.AreEqual(new[] { "second" }, index.FindByPrefix(shared).ToArray());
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
        CollectionAssert.AreEqual(new[] { "first", "second" }, index.FindExact(key).ToArray());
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
        CollectionAssert.AreEqual(new[] { "second" }, index.FindExact(key).ToArray());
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
        CollectionAssert.AreEqual(new[] { "first" }, index.FindByPrefix("a").ToArray());

        index.Add("ac", "third");
        index.Compact();

        AssertSetEquals(new[] { "first", "third" }, index.FindByPrefix("a"), "re-promoted branch");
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
        AssertSetEquals(expectedExact, index.FindExact(exact), $"exact query '{exact}'");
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
        AssertSetEquals(expectedPrefix, index.FindByPrefix(prefix), $"prefix query '{prefix}'");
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
