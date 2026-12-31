// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using Akade.IndexedSet;
using BTree;
using Kaos.Collections;
using LargeCollections;

namespace RadixForge.Benchmarks;

internal readonly record struct InterfaceDbRangeTreeKey(
    int Value,
    string? PhysicalKey,
    sbyte Boundary) : IComparable<InterfaceDbRangeTreeKey>
{
    public static InterfaceDbRangeTreeKey Before(int value) => new(value, null, -1);

    public static InterfaceDbRangeTreeKey Entry(InterfaceDbRangeEntry entry)
        => new(entry.Value, entry.PhysicalKey, 0);

    public static InterfaceDbRangeTreeKey After(int value) => new(value, null, 1);

    public int CompareTo(InterfaceDbRangeTreeKey other)
    {
        var valueComparison = Value.CompareTo(other.Value);
        if (valueComparison != 0)
        {
            return valueComparison;
        }

        var boundaryComparison = Boundary.CompareTo(other.Boundary);
        if (boundaryComparison != 0 || Boundary != 0)
        {
            return boundaryComparison;
        }

        return StringComparer.Ordinal.Compare(PhysicalKey, other.PhysicalKey);
    }
}

internal readonly struct InterfaceDbRangeTreeKeyComparer
    : IComparer<InterfaceDbRangeTreeKey>
{
    public int Compare(InterfaceDbRangeTreeKey x, InterfaceDbRangeTreeKey y)
        => x.CompareTo(y);
}

internal static class InterfaceDbRangeTreeBounds
{
    public static (InterfaceDbRangeTreeKey Lower, InterfaceDbRangeTreeKey Upper) Get(
        InterfaceDbRangeQuery query)
    {
        var lower = !query.LowerBound.HasValue
            ? InterfaceDbRangeTreeKey.Before(int.MinValue)
            : query.IncludeLowerBound
                ? InterfaceDbRangeTreeKey.Before(query.LowerBound.Value)
                : InterfaceDbRangeTreeKey.After(query.LowerBound.Value);
        var upper = !query.UpperBound.HasValue
            ? InterfaceDbRangeTreeKey.After(int.MaxValue)
            : query.IncludeUpperBound
                ? InterfaceDbRangeTreeKey.After(query.UpperBound.Value)
                : InterfaceDbRangeTreeKey.Before(query.UpperBound.Value);
        return (lower, upper);
    }
}

internal sealed class InterfaceDbC5RangeIndex
{
    private readonly C5.TreeSet<InterfaceDbRangeTreeKey> _entries = [];

    public InterfaceDbC5RangeIndex(IEnumerable<InterfaceDbRangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => _entries.Count;

    public bool Add(InterfaceDbRangeEntry entry)
        => _entries.Add(InterfaceDbRangeTreeKey.Entry(entry));

    public bool Remove(InterfaceDbRangeEntry entry)
        => _entries.Remove(InterfaceDbRangeTreeKey.Entry(entry));

    public int EstimateCount(InterfaceDbRangeQuery query)
    {
        var (lower, upper) = InterfaceDbRangeTreeBounds.Get(query);
        return _entries.CountFromTo(lower, upper);
    }

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var (lower, upper) = InterfaceDbRangeTreeBounds.Get(query);
        var result = new HashSet<string>(
            _entries.CountFromTo(lower, upper),
            StringComparer.Ordinal);
        foreach (var entry in _entries.RangeFromTo(lower, upper))
        {
            result.Add(entry.PhysicalKey!);
        }

        return result;
    }
}

internal sealed class InterfaceDbKaosRangeIndex
{
    private readonly RankedSet<InterfaceDbRangeTreeKey> _entries = [];

    public InterfaceDbKaosRangeIndex(IEnumerable<InterfaceDbRangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => _entries.Count;

    public bool Add(InterfaceDbRangeEntry entry)
        => _entries.Add(InterfaceDbRangeTreeKey.Entry(entry));

    public bool Remove(InterfaceDbRangeEntry entry)
        => _entries.Remove(InterfaceDbRangeTreeKey.Entry(entry));

    public int EstimateCount(InterfaceDbRangeQuery query)
    {
        var (start, end) = GetBounds(query);
        return end - start;
    }

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var (start, end) = GetBounds(query);
        var result = new HashSet<string>(end - start, StringComparer.Ordinal);
        if (start == end)
        {
            return result;
        }

        foreach (var entry in _entries.ElementsBetweenIndexes(start, end - 1))
        {
            result.Add(entry.PhysicalKey!);
        }

        return result;
    }

    private (int Start, int End) GetBounds(InterfaceDbRangeQuery query)
    {
        var (lower, upper) = InterfaceDbRangeTreeBounds.Get(query);
        return (GetInsertionIndex(lower), GetInsertionIndex(upper));
    }

    private int GetInsertionIndex(InterfaceDbRangeTreeKey key)
    {
        var index = _entries.IndexOf(key);
        return index < 0 ? ~index : index;
    }
}

internal sealed class InterfaceDbDevAmRangeIndex
{
    private const ushort NodeCapacity = 64;
    private readonly BPlusTree<InterfaceDbRangeTreeKey, string> _entries =
        new(NodeCapacity);

    public InterfaceDbDevAmRangeIndex(IEnumerable<InterfaceDbRangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => checked((int)_entries.Count);

    public bool Add(InterfaceDbRangeEntry entry)
        => !_entries.InsertOrUpdate(
            InterfaceDbRangeTreeKey.Entry(entry),
            entry.PhysicalKey);

    public bool Remove(InterfaceDbRangeEntry entry)
        => _entries.Remove(InterfaceDbRangeTreeKey.Entry(entry), out _);

    public int EstimateCount(InterfaceDbRangeQuery query)
    {
        var count = 0;
        foreach (var _ in GetRange(query))
        {
            count++;
        }

        return count;
    }

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in GetRange(query))
        {
            result.Add(entry.Value);
        }

        return result;
    }

    private IEnumerable<KeyValuePair<InterfaceDbRangeTreeKey, string>> GetRange(
        InterfaceDbRangeQuery query)
    {
        var (lower, upper) = InterfaceDbRangeTreeBounds.Get(query);
        return _entries.GetRange(lower, upper, true);
    }
}

internal sealed class InterfaceDbLargeCollectionsRangeIndex
{
    private readonly LargeBPlusTree<
        InterfaceDbRangeTreeKey,
        string,
        InterfaceDbRangeTreeKeyComparer> _entries =
        new(new InterfaceDbRangeTreeKeyComparer());

    public InterfaceDbLargeCollectionsRangeIndex(
        IEnumerable<InterfaceDbRangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => checked((int)_entries.Count);

    public bool Add(InterfaceDbRangeEntry entry)
    {
        var key = InterfaceDbRangeTreeKey.Entry(entry);
        if (_entries.ContainsKey(key))
        {
            return false;
        }

        _entries.Set(key, entry.PhysicalKey);
        return true;
    }

    public bool Remove(InterfaceDbRangeEntry entry)
        => _entries.Remove(InterfaceDbRangeTreeKey.Entry(entry));

    public int EstimateCount(InterfaceDbRangeQuery query)
    {
        var (lower, upper) = InterfaceDbRangeTreeBounds.Get(query);
        return checked((int)_entries.CountInRange(lower, upper));
    }

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var (lower, upper) = InterfaceDbRangeTreeBounds.Get(query);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in _entries.GetRange(lower, upper))
        {
            result.Add(entry.Value);
        }

        return result;
    }
}

internal sealed class InterfaceDbAkadeRangeIndex
{
    private const string PrimaryIndexName = "PhysicalKey";
    private const string RangeIndexName = "Value";
    private static readonly Func<InterfaceDbRangeEntry, string> PhysicalKeyAccessor =
        static entry => entry.PhysicalKey;
    private static readonly Func<InterfaceDbRangeEntry, int> ValueAccessor =
        static entry => entry.Value;

    private readonly IndexedSet<string, InterfaceDbRangeEntry> _entries;

    public InterfaceDbAkadeRangeIndex(IEnumerable<InterfaceDbRangeEntry> entries)
    {
        _entries = IndexedSetBuilder
            .Create(entries, PhysicalKeyAccessor, PrimaryIndexName)
            .WithRangeIndex(ValueAccessor, Comparer<int>.Default, RangeIndexName)
            .Build();
    }

    public int Count => _entries.Count;

    public bool Add(InterfaceDbRangeEntry entry) => _entries.Add(entry);

    public bool Remove(InterfaceDbRangeEntry entry)
        => _entries.Remove(entry.PhysicalKey);

    public int EstimateCount(InterfaceDbRangeQuery query)
        => Query(query).Count();

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Query(query))
        {
            result.Add(entry.PhysicalKey);
        }

        return result;
    }

    private IEnumerable<InterfaceDbRangeEntry> Query(InterfaceDbRangeQuery query)
    {
        if (_entries.Count == 0)
        {
            return Array.Empty<InterfaceDbRangeEntry>();
        }

        var minimum = _entries.Min(ValueAccessor, RangeIndexName);
        var maximum = _entries.Max(ValueAccessor, RangeIndexName);
        if (query.LowerBound.HasValue && query.UpperBound.HasValue)
        {
            if (query.LowerBound.Value > query.UpperBound.Value
                || (query.LowerBound.Value == query.UpperBound.Value
                    && (!query.IncludeLowerBound || !query.IncludeUpperBound))
                || query.LowerBound.Value > maximum
                || query.UpperBound.Value < minimum)
            {
                return Array.Empty<InterfaceDbRangeEntry>();
            }

            var lower = Math.Max(query.LowerBound.Value, minimum);
            var upper = Math.Min(query.UpperBound.Value, maximum);
            return _entries.Range(
                ValueAccessor,
                lower,
                upper,
                lower == minimum && query.LowerBound.Value < minimum
                    ? true
                    : query.IncludeLowerBound,
                upper == maximum && query.UpperBound.Value > maximum
                    ? true
                    : query.IncludeUpperBound,
                RangeIndexName);
        }

        if (query.LowerBound.HasValue)
        {
            if (query.LowerBound.Value > maximum
                || (query.LowerBound.Value == maximum && !query.IncludeLowerBound))
            {
                return Array.Empty<InterfaceDbRangeEntry>();
            }

            if (query.LowerBound.Value < minimum)
            {
                return _entries.GreaterThanOrEqual(ValueAccessor, minimum, RangeIndexName);
            }

            return query.IncludeLowerBound
                ? _entries.GreaterThanOrEqual(
                    ValueAccessor,
                    query.LowerBound.Value,
                    RangeIndexName)
                : _entries.GreaterThan(
                    ValueAccessor,
                    query.LowerBound.Value,
                    RangeIndexName);
        }

        if (query.UpperBound.HasValue)
        {
            if (query.UpperBound.Value < minimum
                || (query.UpperBound.Value == minimum && !query.IncludeUpperBound))
            {
                return Array.Empty<InterfaceDbRangeEntry>();
            }

            if (query.UpperBound.Value > maximum)
            {
                return _entries.LessThanOrEqual(ValueAccessor, maximum, RangeIndexName);
            }

            return query.IncludeUpperBound
                ? _entries.LessThanOrEqual(
                    ValueAccessor,
                    query.UpperBound.Value,
                    RangeIndexName)
                : _entries.LessThan(
                    ValueAccessor,
                    query.UpperBound.Value,
                    RangeIndexName);
        }

        return _entries.GreaterThanOrEqual(ValueAccessor, minimum, RangeIndexName);
    }
}
