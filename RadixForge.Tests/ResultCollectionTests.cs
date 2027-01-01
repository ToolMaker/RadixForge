// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Collections.ObjectModel;

namespace RadixForge.Tests;

[TestClass]
public sealed class ResultCollectionTests
{
    private static RadixIndex<string, string> Create(RadixIndexMutationMode mode, IComparer<string>? comparer = null) =>
        new(RadixKeyCodecs.Utf16Ordinal, new RadixIndexOptions { MutationMode = mode, AutomaticCompactionThreshold = 0 },
            itemComparer: comparer, itemEqualityComparer: StringComparer.Ordinal);

    [TestMethod]
    [DataRow(RadixIndexMutationMode.Direct)]
    [DataRow(RadixIndexMutationMode.Buffered)]
    public void EveryRadixQuery_FillsTheRequestedType(RadixIndexMutationMode mode)
    {
        using var index = Create(mode);
        index.Add("ab", "foo");
        index.Add("ab", "foo");
        index.Add("ac", "bar");
        index.Add("ba", "outside");
        var matches = index.FindByPrefix<List<string>>("a");
        CollectionAssert.AreEquivalent(new[] { "foo", "foo", "bar" }, matches);
        IReadOnlySet<string> distinct = index.FindByPrefix<HashSet<string>>("a");
        Assert.IsTrue(distinct.SetEquals(["foo", "bar"]));
        Assert.IsTrue(index.FindByPrefix<HashSet<string>>("ax", 2).SetEquals(distinct));
        Assert.IsTrue(index.FindExact<HashSet<string>>("ab").SetEquals(["foo"]));
        var range = RadixKeyRange.Between("ab", "ba", includeUpperBound: false);
        Assert.IsTrue(index.FindInRange<HashSet<string>>(range).SetEquals(distinct));
        var custom = index.FindByPrefix<RecordingCollection>("a");
        Assert.AreEqual(3, custom.Writes);
        CollectionAssert.AreEqual(matches, custom);
        index.Clear();
        Assert.HasCount(2, distinct);
        Assert.HasCount(3, matches);
        Assert.IsEmpty(index.FindExact<HashSet<string>>("absent"));
    }

    [TestMethod]
    public void Factory_UsesTheSameInstanceAndPreservesComparer()
    {
        using var index = Create(RadixIndexMutationMode.Direct);
        index.Add("abc", "key");
        index.Add("abc", "KEY");
        int creations = 0;
        var original = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ISet<string> result = index.FindByPrefix<ISet<string>>("a", capacity =>
        {
            Assert.AreEqual(2, capacity);
            creations++;
            return original;
        });
        Assert.AreSame(original, result);
        Assert.AreEqual(1, creations);
        Assert.HasCount(1, result);
        Assert.AreEqual("key", result.Single(), ignoreCase: true);
        var custom = index.FindExact("abc", n => new WithoutDefaultConstructor(n));
        Assert.AreEqual(2, custom.CapacityHint);
        result.Clear();
        Assert.AreEqual(2, index.CountExact("abc"));
        Assert.AreNotSame(index.FindExact<List<string>>("none"), index.FindExact<List<string>>("none"));
    }

    [TestMethod]
    public void Buffered_RemovesIndividualValuesBeforeApplyingSetEquality()
    {
        using var index = Create(RadixIndexMutationMode.Buffered);
        for (int i = 0; i < 64; i++) index.Add("a", "same");
        index.Add("ab", "Same");
        index.Compact();
        for (int i = 0; i < 63; i++) Assert.IsTrue(index.Remove("a", "same"));
        index.Add("ay", "new");
        var seen = 0;
        HashSet<string> Make(int n)
        {
            seen = n;
            return new(n, StringComparer.Ordinal);
        }
        var present = index.FindByPrefix("a", Make);
        Assert.AreEqual(3, seen);
        Assert.IsTrue(present.SetEquals(["same", "Same", "new"]));
        Assert.IsTrue(index.FindInRange(RadixKeyRange.All<string>(), Make).SetEquals(present));
        Assert.AreEqual(3, seen);
        Assert.IsTrue(index.Remove("a", "same"));
        Assert.IsTrue(index.FindByPrefix<HashSet<string>>("a").SetEquals(["Same", "new"]));
        index.Compact();
        Assert.IsTrue(index.FindByPrefix<HashSet<string>>("a").SetEquals(["Same", "new"]));
    }

    [TestMethod]
    [DataRow(RadixIndexMutationMode.Direct)]
    [DataRow(RadixIndexMutationMode.Buffered)]
    public void CustomInsertion_ObservesTheOrderedVisibleResults(RadixIndexMutationMode mode)
    {
        using var index = Create(mode, StringComparer.Ordinal);
        index.Add("aa", "z");
        index.Add("aa", "b");
        index.Add("ab", "c");
        index.Compact();
        index.Remove("aa", "b");
        index.Add("ac", "a");
        var results = index.FindByPrefix<RecordingCollection>("a");
        CollectionAssert.AreEqual(new[] { "a", "c", "z" }, results);
        CollectionAssert.AreEqual(results, index.FindInRange<RecordingCollection>(RadixKeyRange.All<string>()));
        CollectionAssert.AreEqual(results, index.FindByPrefix<RecordingCollection>("ax", 2));
        CollectionAssert.AreEqual(results, index.FindByPrefix<List<string>>("a"));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.FindByPrefix<RejectingCollection>("a"));
        index.Add("ad", "d");
        Assert.AreEqual(4, index.Count);
    }

    [TestMethod]
    public void InvalidDestinations_ReleaseLockWithoutChangingIndex()
    {
        using var index = Create(RadixIndexMutationMode.Direct);
        index.Add("ab", "value");
        Assert.ThrowsExactly<ArgumentNullException>(() => index.FindByPrefix<List<string>>("a", null!));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.FindByPrefix<List<string>>("a", _ => null!));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.FindExact("ab", _ => new List<string> { "seed" }));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.FindExact("ab", _ => Array.Empty<string>()));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.FindByPrefix<RejectingCollection>("a"));
        Assert.ThrowsExactly<FormatException>(() => index.FindByPrefix<List<string>>("a", _ => throw new FormatException()));
        index.Add("ac", "valid");
        Assert.HasCount(2, index.FindByPrefix<HashSet<string>>("a"));
    }

    [TestMethod]
    public void Substrings_WriteOncePerMatchAcrossCompactionAndDeltas()
    {
        using var index = new AdaptiveGramIndex<string>(new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });
        for (int i = 0; i < 600; i++) index.Upsert(i.ToString(), i % 2 == 0 ? "abcdef" : "abc");
        index.Compact();
        index.Remove("0");
        index.Upsert("1", "new");
        index.Upsert("x", "abcdef");
        foreach (var term in new[] { "", "ab", "abc", "abcd", "xxx" })
        {
            var original = new RecordingCollection();
            var custom = index.FindContaining(term, _ => original);
            Assert.AreSame(original, custom);
            Assert.AreEqual(index.CountContaining(term), custom.Writes);
            Assert.IsTrue(index.FindContaining<HashSet<string>>(term).SetEquals(custom));
            CollectionAssert.AreEqual(index.FindContaining<List<string>>(term), custom);
        }
        Assert.AreEqual(4, index.FindContaining<RecordingCollection>("abc", 4).Writes);
        Assert.IsEmpty(index.FindContaining<HashSet<string>>("abc", 0));
        Assert.ThrowsExactly<OperationCanceledException>(() =>
            index.FindContaining<HashSet<string>>("abc", new CancellationToken(true)));
        Assert.ThrowsExactly<InvalidOperationException>(() => index.FindContaining<RejectingCollection>("abc"));
        index.Upsert("valid", "xyz");
        Assert.Contains("valid", index.FindContaining<HashSet<string>>("xyz"));
    }

    [TestMethod]
    public void SubstringLimit_CountsMatchesBeforeDestinationDeduplication()
    {
        using var index = new AdaptiveGramIndex<string>();
        index.Upsert("x", "query");
        index.Upsert("X", "query");
        index.Compact();
        index.Upsert("z", "query");
        var keys = index.FindContaining("query", n => new HashSet<string>(n, StringComparer.OrdinalIgnoreCase), maxResults: 2);
        Assert.HasCount(1, keys);
        Assert.AreEqual("x", keys.Single(), ignoreCase: true);
    }

    private sealed class RecordingCollection : Collection<string>
    {
        public int Writes { get; private set; }
        protected override void InsertItem(int index, string item)
        {
            Writes++;
            base.InsertItem(index, item);
        }
    }

    private sealed class WithoutDefaultConstructor(int capacity) : Collection<string>
    {
        public int CapacityHint { get; } = capacity;
    }

    private sealed class RejectingCollection : Collection<string>
    {
        protected override void InsertItem(int index, string item) => throw new InvalidOperationException();
    }
}
