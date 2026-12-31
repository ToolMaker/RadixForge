// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal readonly record struct RangeEntry(int Key, int Value);

internal readonly record struct IntRangeQuery(
    int LowerBound,
    int UpperBound,
    bool IncludeLowerBound = true,
    bool IncludeUpperBound = true)
{
    public bool Contains(int key)
        => (key > LowerBound || (IncludeLowerBound && key == LowerBound))
            && (key < UpperBound || (IncludeUpperBound && key == UpperBound));
}

internal static class RangeBenchmarkData
{
    public const int EntryCount = 50_000;
    public const int ReplacementCount = 5_000;

    public static RangeEntry[] CreateEntries(int count = EntryCount)
        => Enumerable.Range(0, count)
            .Select(static index =>
            {
                var key = (index * 7_919) % EntryCount;
                return new RangeEntry(key, key + 1);
            })
            .Take(count)
            .ToArray();

    public static IntRangeQuery[] CreateQueries(int resultCount, int queryCount)
        => Enumerable.Range(0, queryCount)
            .Select(index =>
            {
                var lower = (index * 499) % (EntryCount - resultCount + 1);
                return new IntRangeQuery(lower, lower + resultCount - 1);
            })
            .ToArray();

    public static RangeEntry[] CreateRemovals(RangeEntry[] initial)
        => Enumerable.Range(0, ReplacementCount)
            .Select(index => initial[index * 7])
            .ToArray();

    public static RangeEntry[] CreateAdditions()
        => Enumerable.Range(0, ReplacementCount)
            .Select(static index => new RangeEntry(
                EntryCount + index,
                EntryCount + index + 1))
            .ToArray();
}

internal sealed class SortedDictionaryScanRangeIndex
{
    private readonly SortedDictionary<int, List<int>> _buckets = [];
    private int _count;

    public SortedDictionaryScanRangeIndex(IEnumerable<RangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => _count;

    public void Add(RangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Key, out var values))
        {
            values = [];
            _buckets.Add(entry.Key, values);
        }

        values.Add(entry.Value);
        _count++;
    }

    public bool Remove(RangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Key, out var values)
            || !values.Remove(entry.Value))
        {
            return false;
        }

        if (values.Count == 0)
        {
            _buckets.Remove(entry.Key);
        }

        _count--;
        return true;
    }

    public int CountInRange(IntRangeQuery query)
    {
        var count = 0;
        foreach (var bucket in _buckets)
        {
            if (query.Contains(bucket.Key))
            {
                count += bucket.Value.Count;
            }
        }

        return count;
    }

    public long VisitInRange(IntRangeQuery query)
    {
        long checksum = 0;
        foreach (var bucket in _buckets)
        {
            if (!query.Contains(bucket.Key))
            {
                continue;
            }

            foreach (var value in bucket.Value)
            {
                checksum += value;
            }
        }

        return checksum;
    }
}

internal sealed class SortedListRangeIndex
{
    private readonly SortedList<int, List<int>> _buckets = [];
    private int _count;

    public SortedListRangeIndex(IEnumerable<RangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => _count;

    public void Add(RangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Key, out var values))
        {
            values = [];
            _buckets.Add(entry.Key, values);
        }

        values.Add(entry.Value);
        _count++;
    }

    public bool Remove(RangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Key, out var values)
            || !values.Remove(entry.Value))
        {
            return false;
        }

        if (values.Count == 0)
        {
            _buckets.Remove(entry.Key);
        }

        _count--;
        return true;
    }

    public int CountInRange(IntRangeQuery query)
    {
        var start = LowerBound(query.LowerBound, query.IncludeLowerBound);
        var end = LowerBound(query.UpperBound, !query.IncludeUpperBound);
        var count = 0;
        for (var index = start; index < end; index++)
        {
            count += _buckets.Values[index].Count;
        }

        return count;
    }

    public long VisitInRange(IntRangeQuery query)
    {
        var start = LowerBound(query.LowerBound, query.IncludeLowerBound);
        var end = LowerBound(query.UpperBound, !query.IncludeUpperBound);
        long checksum = 0;
        for (var index = start; index < end; index++)
        {
            foreach (var value in _buckets.Values[index])
            {
                checksum += value;
            }
        }

        return checksum;
    }

    private int LowerBound(int key, bool inclusive)
    {
        var low = 0;
        var high = _buckets.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var candidate = _buckets.Keys[middle];
            if (candidate < key || (!inclusive && candidate == key))
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}

internal sealed class SortedSetRangeIndex
{
    private static readonly RangeEntryComparer EntryComparer = new();
    private readonly SortedSet<RangeEntry> _entries;

    public SortedSetRangeIndex(IEnumerable<RangeEntry> entries)
    {
        _entries = new SortedSet<RangeEntry>(entries, EntryComparer);
    }

    public int Count => _entries.Count;

    public bool Add(RangeEntry entry) => _entries.Add(entry);

    public bool Remove(RangeEntry entry) => _entries.Remove(entry);

    public int CountInRange(IntRangeQuery query)
    {
        var count = 0;
        foreach (var entry in GetInclusiveView(query))
        {
            if (query.Contains(entry.Key))
            {
                count++;
            }
        }

        return count;
    }

    public long VisitInRange(IntRangeQuery query)
    {
        long checksum = 0;
        foreach (var entry in GetInclusiveView(query))
        {
            if (query.Contains(entry.Key))
            {
                checksum += entry.Value;
            }
        }

        return checksum;
    }

    private SortedSet<RangeEntry> GetInclusiveView(IntRangeQuery query)
        => _entries.GetViewBetween(
            new RangeEntry(query.LowerBound, int.MinValue),
            new RangeEntry(query.UpperBound, int.MaxValue));

    private sealed class RangeEntryComparer : IComparer<RangeEntry>
    {
        public int Compare(RangeEntry x, RangeEntry y)
        {
            var keyComparison = x.Key.CompareTo(y.Key);
            return keyComparison != 0
                ? keyComparison
                : x.Value.CompareTo(y.Value);
        }
    }
}

internal sealed class PackedRangeIndex
{
    private static readonly Comparison<RangeEntry> EntryComparison = static (left, right) =>
    {
        var keyComparison = left.Key.CompareTo(right.Key);
        return keyComparison != 0
            ? keyComparison
            : left.Value.CompareTo(right.Value);
    };
    private RangeEntry[] _entries;

    public PackedRangeIndex(IEnumerable<RangeEntry> entries)
    {
        _entries = entries.ToArray();
        Array.Sort(_entries, EntryComparison);
    }

    public int Count => _entries.Length;

    public int CountInRange(IntRangeQuery query)
    {
        var start = LowerBound(query.LowerBound, query.IncludeLowerBound);
        var end = LowerBound(query.UpperBound, !query.IncludeUpperBound);
        return end - start;
    }

    public long VisitInRange(IntRangeQuery query)
    {
        var start = LowerBound(query.LowerBound, query.IncludeLowerBound);
        var end = LowerBound(query.UpperBound, !query.IncludeUpperBound);
        long checksum = 0;
        for (var index = start; index < end; index++)
        {
            checksum += _entries[index].Value;
        }

        return checksum;
    }

    public void ReplaceBatch(
        IReadOnlyCollection<RangeEntry> removals,
        IReadOnlyCollection<RangeEntry> additions)
    {
        var removalSet = removals.ToHashSet();
        var retained = GC.AllocateUninitializedArray<RangeEntry>(_entries.Length - removals.Count);
        var retainedCount = 0;
        foreach (var entry in _entries)
        {
            if (!removalSet.Contains(entry))
            {
                retained[retainedCount++] = entry;
            }
        }

        if (retainedCount != retained.Length)
        {
            throw new InvalidOperationException("A packed range replacement did not find every removal.");
        }

        var sortedAdditions = additions.ToArray();
        Array.Sort(sortedAdditions, EntryComparison);
        var merged = GC.AllocateUninitializedArray<RangeEntry>(retained.Length + sortedAdditions.Length);
        var retainedIndex = 0;
        var additionIndex = 0;
        var outputIndex = 0;
        while (retainedIndex < retained.Length && additionIndex < sortedAdditions.Length)
        {
            merged[outputIndex++] = EntryComparison(
                retained[retainedIndex],
                sortedAdditions[additionIndex]) <= 0
                ? retained[retainedIndex++]
                : sortedAdditions[additionIndex++];
        }

        retained.AsSpan(retainedIndex).CopyTo(merged.AsSpan(outputIndex));
        outputIndex += retained.Length - retainedIndex;
        sortedAdditions.AsSpan(additionIndex).CopyTo(merged.AsSpan(outputIndex));
        _entries = merged;
    }

    private int LowerBound(int key, bool inclusive)
    {
        var low = 0;
        var high = _entries.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var candidate = _entries[middle].Key;
            if (candidate < key || (!inclusive && candidate == key))
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
