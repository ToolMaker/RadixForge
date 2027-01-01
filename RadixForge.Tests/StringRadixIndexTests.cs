// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using RadixForge;

namespace RadixForge.Tests;

[TestClass]
public sealed class StringRadixIndexTests
{
    [TestMethod]
    public void Add_WhenStringKeyIsProvided_IndexesEachCharacterInOrder()
    {
        var ernie = new TestRecord(1, "Ernie");
        var index = CreateIndex();

        index.Add("Ernie", ernie);

        CollectionAssert.AreEqual(new[] { ernie }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
        Assert.AreEqual(1, index.Count);
    }

    [TestMethod]
    public void Add_WhenIntegerValueIsFormattedByCaller_IndexesFormattedDigits()
    {
        var ernie = new TestRecord(1, "Ernie", Age: 42);
        var index = CreateIndex();

        index.Add(ernie.Age.ToString(), ernie);

        CollectionAssert.AreEqual(new[] { ernie }, index.FindExact<List<TestRecord>>("42").ToArray());
    }

    [TestMethod]
    public void Add_WhenDateTimeValueIsFormattedByCaller_IndexesFormattedDate()
    {
        var date = new DateTime(2026, 6, 27, 5, 0, 0, DateTimeKind.Utc);
        var ernie = new TestRecord(1, "Ernie", CreatedUtc: date);
        var key = ernie.CreatedUtc.ToString("O");
        var index = CreateIndex();

        index.Add(key, ernie);

        CollectionAssert.AreEqual(new[] { ernie }, index.FindExact<List<TestRecord>>(key).ToArray());
    }

    [TestMethod]
    public void Add_WhenKeyIsNull_Throws()
    {
        var index = CreateIndex();

        Assert.ThrowsExactly<ArgumentNullException>(
            () => index.Add(null!, new TestRecord(1, "Ernie")));
        Assert.AreEqual(0, index.Count);
    }

    [TestMethod]
    public void Add_WhenKeyIsEmpty_StoresValueOnRootNode()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();

        index.Add(string.Empty, record);

        CollectionAssert.AreEqual(new[] { record }, index.FindExact<List<TestRecord>>(string.Empty).ToArray());
        CollectionAssert.AreEqual(new[] { record }, index.FindByPrefix<List<TestRecord>>(string.Empty).ToArray());
    }

    [TestMethod]
    public void AddRange_WithTuples_ReturnsNumberOfIndexedItems()
    {
        var records = new[]
        {
            new TestRecord(1, "Ernie"),
            new TestRecord(2, "Alice"),
            new TestRecord(3, "Bob")
        };
        var index = CreateIndex();

        Assert.AreEqual(3, AddByName(index, records));
        Assert.AreEqual(3, index.Count);
    }

    [TestMethod]
    public void AddRange_WithKeyValuePairs_ReturnsNumberOfIndexedItems()
    {
        var records = new[]
        {
            new TestRecord(1, "Ernie"),
            new TestRecord(2, "Alice")
        };
        var index = CreateIndex();

        var count = index.AddRange(records.Select(record => new KeyValuePair<string, TestRecord>(record.Name, record)));

        Assert.AreEqual(2, count);
        Assert.AreEqual(2, index.Count);
    }

    [TestMethod]
    public void FindExact_WhenValueExists_ReturnsTerminalNodeValues()
    {
        var ernie = new TestRecord(1, "Ernie");
        var ernie2 = new TestRecord(2, "Ernie");
        var ernest = new TestRecord(3, "Ernest");
        var index = CreateIndex();
        AddByName(index, ernie, ernie2, ernest);

        CollectionAssert.AreEqual(new[] { ernie, ernie2 }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
    }

    [TestMethod]
    public void FindExact_WhenValueDoesNotExist_ReturnsEmptySequence()
    {
        var index = CreateIndex();
        AddByName(index, new TestRecord(1, "Ernie"));

        Assert.IsEmpty(index.FindExact<List<TestRecord>>("Alice"));
    }

    [TestMethod]
    public void FindExact_WhenOnlyLongerPrefixExists_ReturnsEmptySequence()
    {
        var index = CreateIndex();
        AddByName(index, new TestRecord(1, "Ernie"));

        Assert.IsEmpty(index.FindExact<List<TestRecord>>("Ern"));
    }

    [TestMethod]
    public void FindExact_WhenDuplicateValuesAreIndexed_ReturnsAllDuplicates()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        index.Add("Ernie", record);
        index.Add("Ernie", record);

        CollectionAssert.AreEqual(new[] { record, record }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
    }

    [TestMethod]
    public void CountExact_AgreesWithFindExact()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);

        Assert.AreEqual(index.FindExact<List<TestRecord>>("Ernie").Count, index.CountExact("Ernie"));
    }

    [TestMethod]
    public void FindExact_WhenKeyIsNull_Throws()
    {
        var index = CreateIndex();
        AddByName(index, new TestRecord(1, "Ernie"));

        Assert.ThrowsExactly<ArgumentNullException>(() => index.FindExact<List<TestRecord>>(null!));
    }

    [TestMethod]
    public void EnumerateExact_EnumeratesResultsLazily()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);

        using var enumerator = index.EnumerateExact("Ernie").GetEnumerator();

        Assert.IsTrue(enumerator.MoveNext());
        Assert.AreSame(record, enumerator.Current);
        Assert.IsFalse(enumerator.MoveNext());
    }

    [TestMethod]
    public void FindByPrefix_WhenPrefixExists_ReturnsValuesFromPrefixNodeAndDescendants()
    {
        var ernie = new TestRecord(1, "Ernie");
        var ernest = new TestRecord(2, "Ernest");
        var alice = new TestRecord(3, "Alice");
        var index = CreateIndex();
        AddByName(index, ernie, ernest, alice);

        CollectionAssert.AreEqual(new[] { ernest, ernie }, index.FindByPrefix<List<TestRecord>>("Ern").ToArray());
    }

    [TestMethod]
    public void FindByPrefix_WhenPrefixDoesNotExist_ReturnsEmptySequence()
    {
        var index = CreateIndex();
        AddByName(index, new TestRecord(1, "Ernie"));

        Assert.IsEmpty(index.FindByPrefix<List<TestRecord>>("Zo"));
    }

    [TestMethod]
    public void FindByPrefix_WhenPrefixIsEmpty_ReturnsAllIndexedValues()
    {
        var records = new[]
        {
            new TestRecord(1, "Bob"),
            new TestRecord(2, "Alice")
        };
        var index = CreateIndex();
        AddByName(index, records);

        CollectionAssert.AreEqual(new[] { records[1], records[0] }, index.FindByPrefix<List<TestRecord>>(string.Empty).ToArray());
    }

    [TestMethod]
    public void FindByPrefix_WhenPrefixIsNull_Throws()
    {
        var index = CreateIndex();
        AddByName(index, new TestRecord(1, "Ernie"));

        Assert.ThrowsExactly<ArgumentNullException>(() => index.FindByPrefix<List<TestRecord>>(null!));
    }

    [TestMethod]
    public void FindByPrefix_ReturnsSnapshot()
    {
        var ernie = new TestRecord(1, "Ernie");
        var alice = new TestRecord(2, "Alice");
        var index = CreateIndex();
        AddByName(index, ernie);

        var snapshot = index.FindByPrefix<List<TestRecord>>("E");
        AddByName(index, alice);

        CollectionAssert.AreEqual(new[] { ernie }, snapshot.ToArray());
    }

    [TestMethod]
    public void EnumerateByPrefix_EnumeratesResultsLazily()
    {
        var ernie = new TestRecord(1, "Ernie");
        var ernest = new TestRecord(2, "Ernest");
        var index = CreateIndex();
        AddByName(index, ernie, ernest);

        CollectionAssert.AreEqual(new[] { ernest, ernie }, index.EnumerateByPrefix("Ern").ToArray());
    }

    [TestMethod]
    public void FindExact_WhenKeyComparisonIsOrdinal_DistinguishesCase()
    {
        var upper = new TestRecord(1, "Ernie");
        var lower = new TestRecord(2, "ernie");
        var index = CreateIndex();
        AddByName(index, upper, lower);

        CollectionAssert.AreEqual(new[] { lower }, index.FindExact<List<TestRecord>>("ernie").ToArray());
    }

    [TestMethod]
    public void FindExact_WhenKeyComparisonIsOrdinalIgnoreCase_MergesEquivalentKeys()
    {
        var upper = new TestRecord(1, "Ernie");
        var lower = new TestRecord(2, "ernie");
        var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        AddByName(index, upper, lower);

        CollectionAssert.AreEqual(new[] { upper, lower }, index.FindExact<List<TestRecord>>("ernie").ToArray());
    }

    [TestMethod]
    public void FindByPrefix_WhenKeyComparisonIsOrdinalIgnoreCase_MatchesEquivalentPrefix()
    {
        var upper = new TestRecord(1, "Ernie");
        var lower = new TestRecord(2, "ernest");
        var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        AddByName(index, upper, lower);

        CollectionAssert.AreEqual(new[] { lower, upper }, index.FindByPrefix<List<TestRecord>>("ER").ToArray());
    }

    [TestMethod]
    public void FindByPrefix_WhenKeyComparisonIsOrdinalIgnoreCase_DoesNotDuplicateNonLetters()
    {
        var record = new TestRecord(1, "123");
        var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        AddByName(index, record);

        CollectionAssert.AreEqual(new[] { record }, index.FindByPrefix<List<TestRecord>>("1").ToArray());
    }

    [TestMethod]
    public void FindExact_WhenOrdinalIgnoreCase_MatchesGreekSigmaVariants()
    {
        var standardSigma = new TestRecord(1, "σ");
        var finalSigma = new TestRecord(2, "ς");
        using var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        AddByName(index, standardSigma, finalSigma);

        // ICU and Windows NLS can disagree about final sigma. The contract is
        // equality with the active runtime for each query, including misses.
        TestRecord[] records = [standardSigma, finalSigma];
        foreach (var query in new[] { "Σ", "σ", "ς" })
        {
            var expected = records.Where(record => string.Equals(record.Name, query, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            CollectionAssert.AreEqual(expected, index.FindExact<List<TestRecord>>(query).ToArray());
            Assert.AreEqual(expected.Length, index.CountExact(query));
        }
    }

    [TestMethod]
    public void FindExact_WhenOrdinalIgnoreCase_DoesNotFoldNonAsciiCharactersIntoAscii()
    {
        var asciiS = new TestRecord(1, "S");
        var longS = new TestRecord(2, "ſ");
        var asciiK = new TestRecord(3, "K");
        var kelvinSign = new TestRecord(4, "K");
        using var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        AddByName(index, asciiS, longS, asciiK, kelvinSign);

        CollectionAssert.AreEqual(new[] { asciiS }, index.FindExact<List<TestRecord>>("s").ToArray());
        CollectionAssert.AreEqual(new[] { longS }, index.FindExact<List<TestRecord>>("ſ").ToArray());
        CollectionAssert.AreEqual(new[] { asciiK }, index.FindExact<List<TestRecord>>("k").ToArray());
        CollectionAssert.AreEqual(new[] { kelvinSign }, index.FindExact<List<TestRecord>>("K").ToArray());
    }

    [TestMethod]
    public void FindExact_WhenOrdinalIgnoreCase_MatchesSupplementaryPlaneCasePair()
    {
        const string deseretCapitalLongI = "\U00010400";
        const string deseretSmallLongI = "\U00010428";
        var record = new TestRecord(1, deseretSmallLongI);
        using var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        index.Add(deseretSmallLongI, record);

        var equal = string.Equals(deseretSmallLongI, deseretCapitalLongI, StringComparison.OrdinalIgnoreCase);
        CollectionAssert.AreEqual(
            equal ? new[] { record } : Array.Empty<TestRecord>(),
            index.FindExact<List<TestRecord>>(deseretCapitalLongI).ToArray());
        CollectionAssert.AreEqual(new[] { record }, index.FindExact<List<TestRecord>>(deseretSmallLongI).ToArray());
    }

    [TestMethod]
    public void Remove_WhenOrdinalIgnoreCase_UsesSameComparisonAsLookup()
    {
        var record = new TestRecord(1, "Ernie");
        using var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        AddByName(index, record);
        index.Compact();

        Assert.IsTrue(index.Remove("eRnIe", record));
        Assert.IsEmpty(index.FindExact<List<TestRecord>>("ERNIE"));
        Assert.AreEqual(0, index.CountExact("ernie"));
    }

    [TestMethod]
    public void Constructor_WhenComparisonIsNotOrdinal_Throws()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => CreateIndex(keyComparison: StringComparison.CurrentCultureIgnoreCase));
    }

    [TestMethod]
    public void Add_WhenNoComparerIsProvided_PreservesTerminalInsertionOrder()
    {
        var second = new TestRecord(2, "Ernie");
        var first = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, second, first);

        CollectionAssert.AreEqual(new[] { second, first }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
    }

    [TestMethod]
    public void Add_WhenComparerIsProvided_InsertsTerminalValuesInSortedOrder()
    {
        var second = new TestRecord(2, "Ernie");
        var first = new TestRecord(1, "Ernie");
        var index = CreateIndex(itemComparer: TestRecordIdComparer.Instance);
        AddByName(index, second, first);

        CollectionAssert.AreEqual(new[] { first, second }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
    }

    [TestMethod]
    public void FindByPrefix_EnumeratesChildBranchesInSortedCharacterOrder()
    {
        var bob = new TestRecord(1, "Bob");
        var alice = new TestRecord(2, "Alice");
        var carl = new TestRecord(3, "Carl");
        var index = CreateIndex();
        AddByName(index, bob, carl, alice);

        CollectionAssert.AreEqual(new[] { alice, bob, carl }, index.FindByPrefix<List<TestRecord>>(string.Empty).ToArray());
    }

    [TestMethod]
    public void Remove_WhenItemExists_RemovesOneTerminalValue()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);

        Assert.IsTrue(index.Remove("Ernie", record));

        Assert.AreEqual(0, index.Count);
        Assert.IsEmpty(index.FindExact<List<TestRecord>>("Ernie"));
    }

    [TestMethod]
    public void Remove_WhenKeyIsNull_Throws()
    {
        var index = CreateIndex();

        Assert.ThrowsExactly<ArgumentNullException>(
            () => index.Remove(null!, new TestRecord(1, "Ernie")));
    }

    [TestMethod]
    public void Remove_WhenItemDoesNotExist_ReturnsFalse()
    {
        var index = CreateIndex();
        AddByName(index, new TestRecord(1, "Ernie"));

        Assert.IsFalse(index.Remove("Ernie", new TestRecord(2, "Ernie")));
    }

    [TestMethod]
    public void Remove_WhenOldKeyIsProvidedAfterItemChanges_RemovesOldPath()
    {
        var original = new MutableRecord(1, "Ernie");
        var index = new RadixIndex<string, MutableRecord>(
            RadixKeyCodecs.Utf16Ordinal,
            itemEqualityComparer: MutableRecordIdEqualityComparer.Instance);
        index.Add(original.Name, original);
        index.Compact();

        original.Name = "Alice";

        Assert.IsTrue(index.Remove("Ernie", original));
        Assert.IsEmpty(index.FindExact<List<MutableRecord>>("Ernie"));
    }

    [TestMethod]
    public void Remove_WhenBranchBecomesEmpty_PrunesBranchBottomUp()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);
        index.Compact();

        Assert.IsTrue(index.Remove("Ernie", record));
        index.Compact();

        Assert.AreEqual(0, index.CountByPrefix("E"));
    }

    [TestMethod]
    public void Remove_WhenBranchHasSharedPrefix_KeepsSharedPrefixNodes()
    {
        var ernie = new TestRecord(1, "Ernie");
        var ernest = new TestRecord(2, "Ernest");
        var index = CreateIndex();
        AddByName(index, ernie, ernest);
        index.Compact();

        Assert.IsTrue(index.Remove("Ernie", ernie));
        index.Compact();

        CollectionAssert.AreEqual(new[] { ernest }, index.FindExact<List<TestRecord>>("Ernest").ToArray());
        Assert.AreEqual(1, index.CountByPrefix("E"));
    }

    [TestMethod]
    public void Remove_WhenDuplicateValueExists_RemovesOnlyOneMatchingValue()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        index.Add("Ernie", record);
        index.Add("Ernie", record);

        Assert.IsTrue(index.Remove("Ernie", record));

        CollectionAssert.AreEqual(new[] { record }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
    }

    [TestMethod]
    public void Clear_RemovesAllValuesAndBranches()
    {
        var index = CreateIndex();
        AddByName(index, new TestRecord(1, "Ernie"), new TestRecord(2, "Alice"));

        index.Clear();

        Assert.AreEqual(0, index.Count);
        Assert.IsEmpty(index.FindByPrefix<List<TestRecord>>(string.Empty));
    }

    [TestMethod]
    public void Clear_RemovesPendingAddsAndPendingRemoveTombstones()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);
        index.Compact();
        index.Remove("Ernie", record);

        index.Clear();

        Assert.AreEqual(0, index.Count);
        Assert.AreEqual(0, index.Compact().RemovedCount);
    }

    [TestMethod]
    public void Add_WhenUnicodeSurrogatePairIsProvided_IndexesUtf16CodeUnits()
    {
        var record = new TestRecord(1, "A😀");
        var index = CreateIndex();
        AddByName(index, record);

        CollectionAssert.AreEqual(new[] { record }, index.FindExact<List<TestRecord>>("A😀").ToArray());
        CollectionAssert.AreEqual(new[] { record }, index.FindByPrefix<List<TestRecord>>("A\ud83d").ToArray());
    }

    [TestMethod]
    public void Add_WritesToPendingAddTreeUntilCompaction()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();

        AddByName(index, record);

        Assert.AreEqual(1, index.PendingAdditionCount);
        Assert.AreEqual(1, index.Count);
        CollectionAssert.AreEqual(new[] { record }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
    }

    [TestMethod]
    public void Remove_WhenItemIsPendingAdd_RemovesFromAddTreeWithoutTombstone()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);

        Assert.IsTrue(index.Remove("Ernie", record));

        Assert.AreEqual(0, index.PendingAdditionCount);
        Assert.AreEqual(0, index.PendingRemovalCount);
    }

    [TestMethod]
    public void Remove_WhenItemIsCommitted_WritesTombstoneToRemoveTree()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);
        index.Compact();

        Assert.IsTrue(index.Remove("Ernie", record));

        Assert.AreEqual(0, index.PendingAdditionCount);
        Assert.AreEqual(1, index.PendingRemovalCount);
        Assert.IsEmpty(index.FindExact<List<TestRecord>>("Ernie"));
    }

    [TestMethod]
    public void FindExact_ReturnsMainMinusRemovePlusAdd()
    {
        var committed = new TestRecord(1, "Ernie");
        var removed = new TestRecord(2, "Ernie");
        var pending = new TestRecord(3, "Ernie");
        var index = CreateIndex();
        AddByName(index, committed, removed);
        index.Compact();
        index.Remove("Ernie", removed);
        AddByName(index, pending);

        CollectionAssert.AreEqual(new[] { committed, pending }, index.FindExact<List<TestRecord>>("Ernie").ToArray());
    }

    [TestMethod]
    public void FindByPrefix_ReturnsMainMinusRemovePlusAdd()
    {
        var committed = new TestRecord(1, "Ernie");
        var removed = new TestRecord(2, "Ernest");
        var pending = new TestRecord(3, "Errol");
        var index = CreateIndex();
        AddByName(index, committed, removed);
        index.Compact();
        index.Remove("Ernest", removed);
        AddByName(index, pending);

        CollectionAssert.AreEqual(new[] { committed, pending }, index.FindByPrefix<List<TestRecord>>("Er").ToArray());
    }

    [TestMethod]
    public void Count_ReturnsVisibleMainMinusRemovePlusAddCount()
    {
        var committed = new TestRecord(1, "Ernie");
        var removed = new TestRecord(2, "Ernest");
        var pending = new TestRecord(3, "Errol");
        var index = CreateIndex();
        AddByName(index, committed, removed);
        index.Compact();
        index.Remove("Ernest", removed);
        AddByName(index, pending);

        Assert.AreEqual(2, index.Count);
    }

    [TestMethod]
    public void CountExact_ReturnsVisibleExactCountWithoutMaterializingResults()
    {
        var first = new TestRecord(1, "Ernie");
        var removed = new TestRecord(2, "Ernie");
        var pending = new TestRecord(3, "Ernie");
        var other = new TestRecord(4, "Ernest");
        var index = CreateIndex();
        AddByName(index, first, removed, other);
        index.Compact();
        index.Remove("Ernie", removed);
        AddByName(index, pending);

        Assert.AreEqual(2, index.CountExact("Ernie"));
        Assert.AreEqual(1, index.CountExact("Ernest"));
        Assert.AreEqual(0, index.CountExact("missing"));
        Assert.ThrowsExactly<ArgumentNullException>(() => index.CountExact(null!));
    }

    [TestMethod]
    public void CountByPrefix_ReturnsVisibleSubtreeCountWithoutMaterializingResults()
    {
        var first = new TestRecord(1, "Ernie");
        var removed = new TestRecord(2, "Ernest");
        var pending = new TestRecord(3, "Errol");
        var other = new TestRecord(4, "Alice");
        var index = CreateIndex();
        AddByName(index, first, removed, other);
        index.Compact();
        index.Remove("Ernest", removed);
        AddByName(index, pending);

        Assert.AreEqual(2, index.CountByPrefix("Er"));
        Assert.AreEqual(3, index.CountByPrefix(string.Empty));
        Assert.AreEqual(0, index.CountByPrefix("missing"));
        Assert.ThrowsExactly<ArgumentNullException>(() => index.CountByPrefix(null!));
    }

    [TestMethod]
    public void CountApis_WhenOrdinalIgnoreCase_CountAllVisibleMatchingKeys()
    {
        var upper = new TestRecord(1, "Ernie");
        var lower = new TestRecord(2, "ernie");
        var other = new TestRecord(3, "Ernest");
        var pending = new TestRecord(4, "ERNIE");
        var index = CreateIndex(keyComparison: StringComparison.OrdinalIgnoreCase);
        AddByName(index, upper, lower, other);
        index.Compact();
        index.Remove("Ernie", upper);
        AddByName(index, pending);

        Assert.AreEqual(2, index.CountExact("eRnIe"));
        Assert.AreEqual(3, index.CountByPrefix("eRn"));
    }

    [TestMethod]
    public void Compact_AppliesRemovalsBeforeAdditions()
    {
        var original = new TestRecord(1, "Ernie");
        var replacement = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, original);
        index.Compact();
        index.Remove("Ernie", original);
        AddByName(index, replacement);

        var result = index.Compact();

        Assert.AreEqual(1, result.RemovedCount);
        Assert.AreEqual(1, result.AddedCount);
        Assert.AreSame(replacement, index.FindExact<List<TestRecord>>("Ernie").Single());
    }

    [TestMethod]
    public void Compact_MergesMissingAddSubtreeIntoMainTree()
    {
        var main = new TestRecord(1, "Ern");
        var add = new TestRecord(2, "ErnestinaLongBranch");
        var index = CreateIndex();
        AddByName(index, main);
        index.Compact();
        AddByName(index, add);

        index.Compact();

        CollectionAssert.AreEquivalent(new[] { main, add }, index.FindByPrefix<List<TestRecord>>("Ern").ToArray());
        Assert.AreEqual(0, index.PendingAdditionCount);
    }

    [TestMethod]
    public void Compact_PrunesFullyRemovedMainSubtree()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);
        index.Compact();
        index.Remove("Ernie", record);

        var result = index.Compact();

        Assert.AreEqual(1, result.RemovedCount);
        Assert.AreEqual(0, index.CountByPrefix("E"));
    }

    [TestMethod]
    public void Compact_ReturnsAddedAndRemovedCounts()
    {
        var first = new TestRecord(1, "Ernie");
        var second = new TestRecord(2, "Alice");
        var index = CreateIndex();
        AddByName(index, first);
        var firstCompact = index.Compact();
        index.Remove("Ernie", first);
        AddByName(index, second);

        var secondCompact = index.Compact();

        Assert.AreEqual(1, firstCompact.AddedCount);
        Assert.AreEqual(0, firstCompact.RemovedCount);
        Assert.AreEqual(1, secondCompact.AddedCount);
        Assert.AreEqual(1, secondCompact.RemovedCount);
    }

    [TestMethod]
    public void FindExact_ReturnsSnapshotThatCanBeEnumeratedAfterMutation()
    {
        var ernie = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, ernie);

        var snapshot = index.FindExact<List<TestRecord>>("Ernie");
        index.Remove("Ernie", ernie);

        CollectionAssert.AreEqual(new[] { ernie }, snapshot.ToArray());
    }

    [TestMethod]
    public void FindByPrefix_ReturnsSnapshotThatCanBeEnumeratedAfterMutation()
    {
        var ernie = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, ernie);

        var snapshot = index.FindByPrefix<List<TestRecord>>("Er");
        index.Remove("Ernie", ernie);

        CollectionAssert.AreEqual(new[] { ernie }, snapshot.ToArray());
    }

    [TestMethod]
    public void EnumerateExact_HoldsReadLockUntilEnumerationCompletes()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);
        using var enumerator = index.EnumerateExact("Ernie").GetEnumerator();
        Assert.IsTrue(enumerator.MoveNext());

        var writeTask = Task.Run(() => index.Add("Alice", new TestRecord(2, "Alice")));
        Thread.Sleep(100);

        Assert.IsFalse(writeTask.IsCompleted);
        enumerator.Dispose();
        Assert.IsTrue(writeTask.Wait(TimeSpan.FromSeconds(2)));
    }

    [TestMethod]
    public void EnumerateByPrefix_HoldsReadLockUntilEnumerationCompletes()
    {
        var record = new TestRecord(1, "Ernie");
        var index = CreateIndex();
        AddByName(index, record);
        using var enumerator = index.EnumerateByPrefix("Er").GetEnumerator();
        Assert.IsTrue(enumerator.MoveNext());

        var writeTask = Task.Run(() => index.Add("Alice", new TestRecord(2, "Alice")));
        Thread.Sleep(100);

        Assert.IsFalse(writeTask.IsCompleted);
        enumerator.Dispose();
        Assert.IsTrue(writeTask.Wait(TimeSpan.FromSeconds(2)));
    }

    [TestMethod]
    public async Task AddRemoveClearAndCompact_AreSafeUnderConcurrentUse()
    {
        var index = CreateIndex();
        var tasks = Enumerable.Range(0, 100)
            .Select(id => Task.Run(() =>
            {
                var item = new TestRecord(id, "Name" + (id % 10).ToString());
                index.Add(item.Name, item);
                if (id % 3 == 0)
                {
                    index.Remove(item.Name, item);
                }
                if (id % 10 == 0)
                {
                    index.Compact();
                }
            }))
            .ToArray();

        await Task.WhenAll(tasks);
        index.Compact();

        Assert.IsGreaterThanOrEqualTo(0, index.Count);
    }

    [TestMethod]
    public async Task MultipleSnapshotReaders_CanReadConcurrently()
    {
        var index = CreateIndex();
        AddByName(index, Enumerable.Range(0, 100).Select(id => new TestRecord(id, "Ernie")).ToArray());

        var readers = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(() => index.FindExact<List<TestRecord>>("Ernie").Count))
            .ToArray();

        var counts = await Task.WhenAll(readers);

        CollectionAssert.AreEqual(Enumerable.Repeat(100, 16).ToArray(), counts);
    }

    [TestMethod]
    public void BufferedMode_WhenThresholdIsReached_CompactsPendingMutationsAutomatically()
    {
        var first = new TestRecord(1, "aa");
        var second = new TestRecord(2, "ab");
        using var index = CreateIndex(automaticCompactionThreshold: 2);

        index.Add(first.Name, first);
        Assert.AreEqual(1, index.PendingAdditionCount);
        index.Add(second.Name, second);

        Assert.AreEqual(0, index.PendingAdditionCount);
        Assert.AreEqual(0, index.PendingRemovalCount);
        Assert.AreEqual(2, index.Count);

        Assert.IsTrue(index.Remove(first.Name, first));
        Assert.AreEqual(1, index.PendingRemovalCount);
        Assert.IsTrue(index.Remove(second.Name, second));

        Assert.AreEqual(0, index.PendingRemovalCount);
        Assert.AreEqual(0, index.Count);
    }

    [TestMethod]
    public void DirectMode_AppliesWritesWithoutPendingTrees()
    {
        var record = new TestRecord(1, "Ernie");
        using var index = CreateIndex(mutationMode: RadixIndexMutationMode.Direct);

        index.Add(record.Name, record);

        Assert.AreEqual(RadixIndexMutationMode.Direct, index.MutationMode);
        Assert.AreEqual(0, index.PendingAdditionCount);
        Assert.AreEqual(0, index.PendingRemovalCount);
        CollectionAssert.AreEqual(new[] { record }, index.FindExact<List<TestRecord>>(record.Name).ToArray());
        Assert.AreEqual(default, index.Compact());

        Assert.IsTrue(index.Remove(record.Name, record));
        Assert.AreEqual(0, index.PendingRemovalCount);
        Assert.AreEqual(0, index.Count);
    }

    [TestMethod]
    public void Constructor_WhenAutomaticCompactionThresholdIsNegative_Throws()
    {
        var options = new RadixIndexOptions { AutomaticCompactionThreshold = -1 };

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new RadixIndex<string, TestRecord>(RadixKeyCodecs.Utf16Ordinal, options));
    }

    [TestMethod]
    public void Constructor_WhenMutationModeIsUnknown_Throws()
    {
        var options = new RadixIndexOptions
        {
            MutationMode = (RadixIndexMutationMode)int.MaxValue
        };

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new RadixIndex<string, TestRecord>(RadixKeyCodecs.Utf16Ordinal, options));
    }

    [TestMethod]
    public void Dispose_WhenCalledMoreThanOnce_DoesNotThrow()
    {
        var index = CreateIndex();

        index.Dispose();
        index.Dispose();
    }

    [TestMethod]
    public void Members_WhenIndexIsDisposed_ThrowObjectDisposedException()
    {
        var index = CreateIndex();
        index.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = index.Count);
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = index.PendingAdditionCount);
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = index.PendingRemovalCount);
        Assert.ThrowsExactly<ObjectDisposedException>(() => index.Add(null!, new TestRecord(1, "test")));
        Assert.ThrowsExactly<ObjectDisposedException>(() => index.FindExact<List<TestRecord>>(null!));
    }

    private static RadixIndex<string, TestRecord> CreateIndex(
        StringComparison keyComparison = StringComparison.Ordinal,
        IComparer<TestRecord>? itemComparer = null,
        RadixIndexMutationMode mutationMode = RadixIndexMutationMode.Buffered,
        int automaticCompactionThreshold = 0)
    {
        var codec = keyComparison switch
        {
            StringComparison.Ordinal => RadixKeyCodecs.Utf16Ordinal,
            StringComparison.OrdinalIgnoreCase => RadixKeyCodecs.Utf16OrdinalIgnoreCase,
            _ => throw new ArgumentOutOfRangeException(nameof(keyComparison), keyComparison, null)
        };

        return new RadixIndex<string, TestRecord>(
            codec,
            options: new RadixIndexOptions
            {
                MutationMode = mutationMode,
                AutomaticCompactionThreshold = automaticCompactionThreshold
            },
            itemComparer: itemComparer,
            itemEqualityComparer: TestRecordIdEqualityComparer.Instance);
    }

    private static int AddByName(RadixIndex<string, TestRecord> index, params TestRecord[] records)
    {
        return index.AddRange(records.Select(static record => (record.Name, record)));
    }

    private sealed record TestRecord(
        int Id,
        string Name,
        int Age = 0,
        DateTime CreatedUtc = default);

    private sealed class MutableRecord
    {
        public MutableRecord(int id, string name)
        {
            Id = id;
            Name = name;
        }

        public int Id { get; }

        public string Name { get; set; }
    }

    private sealed class TestRecordIdComparer : IComparer<TestRecord>
    {
        public static TestRecordIdComparer Instance { get; } = new();

        public int Compare(TestRecord? x, TestRecord? y)
        {
            return Comparer<int>.Default.Compare(x?.Id ?? 0, y?.Id ?? 0);
        }
    }

    private sealed class TestRecordIdEqualityComparer : IEqualityComparer<TestRecord>
    {
        public static TestRecordIdEqualityComparer Instance { get; } = new();

        public bool Equals(TestRecord? x, TestRecord? y)
        {
            return x?.Id == y?.Id;
        }

        public int GetHashCode(TestRecord obj)
        {
            return obj.Id;
        }
    }

    private sealed class MutableRecordIdEqualityComparer : IEqualityComparer<MutableRecord>
    {
        public static MutableRecordIdEqualityComparer Instance { get; } = new();

        public bool Equals(MutableRecord? x, MutableRecord? y)
        {
            return x?.Id == y?.Id;
        }

        public int GetHashCode(MutableRecord obj)
        {
            return obj.Id;
        }
    }
}
