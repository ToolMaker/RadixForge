// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge.Benchmarks;

internal readonly record struct InterfaceDbRangeEntry(int Value, string PhysicalKey);

internal readonly record struct InterfaceDbRangeReplacement(
    InterfaceDbRangeEntry OldEntry,
    InterfaceDbRangeEntry NewEntry);

internal readonly record struct InterfaceDbRangeQuery(
    int? LowerBound,
    int? UpperBound,
    bool IncludeLowerBound = true,
    bool IncludeUpperBound = true)
{
    public static InterfaceDbRangeQuery All { get; } = new(null, null);

    public static InterfaceDbRangeQuery Between(
        int lowerBound,
        int upperBound,
        bool includeLowerBound = true,
        bool includeUpperBound = true)
        => new(lowerBound, upperBound, includeLowerBound, includeUpperBound);

    public static InterfaceDbRangeQuery GreaterThan(int lowerBound)
        => new(lowerBound, null, IncludeLowerBound: false);

    public static InterfaceDbRangeQuery GreaterThanOrEqual(int lowerBound)
        => new(lowerBound, null);

    public static InterfaceDbRangeQuery LessThan(int upperBound)
        => new(null, upperBound, IncludeUpperBound: false);

    public static InterfaceDbRangeQuery LessThanOrEqual(int upperBound)
        => new(null, upperBound);

    public bool Contains(int value)
        => (!LowerBound.HasValue
            || value > LowerBound.Value
            || (IncludeLowerBound && value == LowerBound.Value))
           && (!UpperBound.HasValue
               || value < UpperBound.Value
               || (IncludeUpperBound && value == UpperBound.Value));

    public RadixKeyRange<int> ToRadixRange()
    {
        if (LowerBound.HasValue && UpperBound.HasValue)
        {
            return RadixKeyRange.Between(
                LowerBound.Value,
                UpperBound.Value,
                IncludeLowerBound,
                IncludeUpperBound);
        }

        if (LowerBound.HasValue)
        {
            return IncludeLowerBound
                ? RadixKeyRange.GreaterThanOrEqual(LowerBound.Value)
                : RadixKeyRange.GreaterThan(LowerBound.Value);
        }

        if (UpperBound.HasValue)
        {
            return IncludeUpperBound
                ? RadixKeyRange.LessThanOrEqual(UpperBound.Value)
                : RadixKeyRange.LessThan(UpperBound.Value);
        }

        return RadixKeyRange.All<int>();
    }
}

internal static class InterfaceDbRangeBenchmarkData
{
    public const int AgeDistinctValueCount = 42;
    public const int EntryCount = 50_000;
    public const int PendingReplacementCount = 1_000;
    public const int QueryCount = 8;

    public static InterfaceDbRangeEntry[] CreateEntries(int distinctValueCount)
    {
        ValidateDistinctValueCount(distinctValueCount);
        var minimumValue = GetMinimumValue(distinctValueCount);
        var multiplier = distinctValueCount == AgeDistinctValueCount ? 17 : 7_919;
        return Enumerable.Range(0, EntryCount)
            .Select(index => new InterfaceDbRangeEntry(
                minimumValue + ((index * multiplier) % distinctValueCount),
                $"person-{index:D8}"))
            .ToArray();
    }

    public static InterfaceDbRangeReplacement[] CreateReplacements(
        InterfaceDbRangeEntry[] entries,
        int distinctValueCount,
        int count = PendingReplacementCount)
    {
        ValidateDistinctValueCount(distinctValueCount);
        if (count < 0 || count > entries.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        var minimumValue = GetMinimumValue(distinctValueCount);
        var shift = distinctValueCount == AgeDistinctValueCount
            ? 17
            : distinctValueCount / 2;
        return Enumerable.Range(0, count)
            .Select(index =>
            {
                var oldEntry = entries[(index * 37) % entries.Length];
                var normalized = oldEntry.Value - minimumValue;
                var newValue = minimumValue + ((normalized + shift) % distinctValueCount);
                return new InterfaceDbRangeReplacement(
                    oldEntry,
                    new InterfaceDbRangeEntry(newValue, oldEntry.PhysicalKey));
            })
            .ToArray();
    }

    public static InterfaceDbRangeQuery[] CreateSelectiveQueries(int distinctValueCount)
        => CreateTailQueries(
            distinctValueCount,
            includedDistinctValues: distinctValueCount == AgeDistinctValueCount ? 2 : 50);

    public static InterfaceDbRangeQuery[] CreateBroadQueries(int distinctValueCount)
        => CreateTailQueries(
            distinctValueCount,
            includedDistinctValues: distinctValueCount == AgeDistinctValueCount
                ? distinctValueCount / 2
                : 5_000);

    public static InterfaceDbRangeQuery[] CreateTailQueries(
        int distinctValueCount,
        int includedDistinctValues)
    {
        ValidateDistinctValueCount(distinctValueCount);
        var minimumValue = GetMinimumValue(distinctValueCount);
        var offsets = new[] { 0, 1, -1, 0, 1, -1, 0, 0 };
        return offsets
            .Select(offset =>
            {
                var included = Math.Clamp(
                    includedDistinctValues + offset,
                    1,
                    distinctValueCount);
                var lowerBound = minimumValue + distinctValueCount - included;
                return InterfaceDbRangeQuery.GreaterThanOrEqual(lowerBound);
            })
            .ToArray();
    }

    private static int GetMinimumValue(int distinctValueCount)
        => distinctValueCount == AgeDistinctValueCount ? 18 : 0;

    private static void ValidateDistinctValueCount(int distinctValueCount)
    {
        if (distinctValueCount <= 1 || distinctValueCount > EntryCount)
        {
            throw new ArgumentOutOfRangeException(nameof(distinctValueCount));
        }
    }
}

internal sealed class InterfaceDbCurrentRangeIndex
{
    private readonly SortedDictionary<int, HashSet<string>> _buckets = [];
    private int _count;

    public InterfaceDbCurrentRangeIndex(IEnumerable<InterfaceDbRangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => _count;

    public bool Add(InterfaceDbRangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Value, out var physicalKeys))
        {
            physicalKeys = new HashSet<string>(StringComparer.Ordinal);
            _buckets.Add(entry.Value, physicalKeys);
        }

        if (!physicalKeys.Add(entry.PhysicalKey))
        {
            return false;
        }

        _count++;
        return true;
    }

    public bool Remove(InterfaceDbRangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Value, out var physicalKeys)
            || !physicalKeys.Remove(entry.PhysicalKey))
        {
            return false;
        }

        if (physicalKeys.Count == 0)
        {
            _buckets.Remove(entry.Value);
        }

        _count--;
        return true;
    }

    public int EstimateCount(InterfaceDbRangeQuery query)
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

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        // This intentionally mirrors InterfaceDB's current production path: it scans
        // every distinct value and grows the result set as matching buckets are found.
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bucket in _buckets)
        {
            if (query.Contains(bucket.Key))
            {
                result.UnionWith(bucket.Value);
            }
        }

        return result;
    }
}

internal sealed class InterfaceDbSortedListRangeIndex
{
    private readonly SortedList<int, HashSet<string>> _buckets = [];
    private int _count;

    public InterfaceDbSortedListRangeIndex(IEnumerable<InterfaceDbRangeEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    public int Count => _count;

    public bool Add(InterfaceDbRangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Value, out var physicalKeys))
        {
            physicalKeys = new HashSet<string>(StringComparer.Ordinal);
            _buckets.Add(entry.Value, physicalKeys);
        }

        if (!physicalKeys.Add(entry.PhysicalKey))
        {
            return false;
        }

        _count++;
        return true;
    }

    public bool Remove(InterfaceDbRangeEntry entry)
    {
        if (!_buckets.TryGetValue(entry.Value, out var physicalKeys)
            || !physicalKeys.Remove(entry.PhysicalKey))
        {
            return false;
        }

        if (physicalKeys.Count == 0)
        {
            _buckets.Remove(entry.Value);
        }

        _count--;
        return true;
    }

    public int EstimateCount(InterfaceDbRangeQuery query)
    {
        var (start, end) = GetBounds(query);
        var count = 0;
        for (var index = start; index < end; index++)
        {
            count += _buckets.Values[index].Count;
        }

        return count;
    }

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var (start, end) = GetBounds(query);
        var capacity = 0;
        for (var index = start; index < end; index++)
        {
            capacity += _buckets.Values[index].Count;
        }

        var result = new HashSet<string>(capacity, StringComparer.Ordinal);
        for (var index = start; index < end; index++)
        {
            result.UnionWith(_buckets.Values[index]);
        }

        return result;
    }

    private (int Start, int End) GetBounds(InterfaceDbRangeQuery query)
    {
        var start = !query.LowerBound.HasValue
            ? 0
            : query.IncludeLowerBound
                ? LowerBound(query.LowerBound.Value)
                : UpperBound(query.LowerBound.Value);
        var end = !query.UpperBound.HasValue
            ? _buckets.Count
            : query.IncludeUpperBound
                ? UpperBound(query.UpperBound.Value)
                : LowerBound(query.UpperBound.Value);
        return (start, end);
    }

    private int LowerBound(int value)
    {
        var low = 0;
        var high = _buckets.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_buckets.Keys[middle] < value)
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

    private int UpperBound(int value)
    {
        var low = 0;
        var high = _buckets.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_buckets.Keys[middle] <= value)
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

internal sealed class InterfaceDbRadixRangeIndex : IDisposable
{
    private readonly RadixIndex<int, string> _index;
    private readonly Action<string> _candidateVisitor;
    private HashSet<string>? _candidateTarget;

    public InterfaceDbRadixRangeIndex(
        IEnumerable<InterfaceDbRangeEntry> entries,
        RadixIndexMutationMode mutationMode)
    {
        _index = new RadixIndex<int, string>(
            RadixKeyCodecs.Int32,
            new RadixIndexOptions
            {
                MutationMode = mutationMode,
                AutomaticCompactionThreshold = 0
            });
        _candidateVisitor = AddCandidate;
        foreach (var entry in entries)
        {
            Add(entry);
        }

        if (mutationMode == RadixIndexMutationMode.Buffered)
        {
            _index.Compact();
        }
    }

    public int Count => _index.Count;

    public int PendingAdditionCount => _index.PendingAdditionCount;

    public int PendingRemovalCount => _index.PendingRemovalCount;

    public void Add(InterfaceDbRangeEntry entry)
        => _index.Add(entry.Value, entry.PhysicalKey);

    public bool Remove(InterfaceDbRangeEntry entry)
        => _index.Remove(entry.Value, entry.PhysicalKey);

    public int EstimateCount(InterfaceDbRangeQuery query)
        => _index.CountInRange(query.ToRadixRange());

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var result = new HashSet<string>(EstimateCount(query), StringComparer.Ordinal);
        _candidateTarget = result;
        try
        {
            _index.VisitInRange(query.ToRadixRange(), _candidateVisitor);
        }
        finally
        {
            _candidateTarget = null;
        }

        return result;
    }

    public RadixIndexCompactionResult Compact() => _index.Compact();

    public void Dispose() => _index.Dispose();

    private void AddCandidate(string physicalKey) => _candidateTarget!.Add(physicalKey);
}

internal sealed class InterfaceDbPackedDeltaRangeIndex
{
    private static readonly IComparer<InterfaceDbRangeEntry> EntryComparer =
        Comparer<InterfaceDbRangeEntry>.Create(static (left, right) =>
        {
            var valueComparison = left.Value.CompareTo(right.Value);
            return valueComparison != 0
                ? valueComparison
                : StringComparer.Ordinal.Compare(left.PhysicalKey, right.PhysicalKey);
        });

    private readonly Dictionary<int, HashSet<string>> _additions = [];
    private readonly Dictionary<int, HashSet<string>> _removals = [];
    private InterfaceDbRangeEntry[] _snapshot;
    private int _count;
    private int _pendingAdditionCount;
    private int _pendingRemovalCount;

    public InterfaceDbPackedDeltaRangeIndex(IEnumerable<InterfaceDbRangeEntry> entries)
    {
        _snapshot = entries.ToArray();
        Array.Sort(_snapshot, EntryComparer);
        DeduplicateSnapshot();
        _count = _snapshot.Length;
    }

    public int Count => _count;

    public int PendingAdditionCount => _pendingAdditionCount;

    public int PendingRemovalCount => _pendingRemovalCount;

    public bool Add(InterfaceDbRangeEntry entry)
    {
        if (RemoveOverlay(_removals, entry))
        {
            _pendingRemovalCount--;
            _count++;
            return true;
        }

        if (ContainsOverlay(_additions, entry) || ContainsSnapshot(entry))
        {
            return false;
        }

        AddOverlay(_additions, entry);
        _pendingAdditionCount++;
        _count++;
        return true;
    }

    public bool Remove(InterfaceDbRangeEntry entry)
    {
        if (RemoveOverlay(_additions, entry))
        {
            _pendingAdditionCount--;
            _count--;
            return true;
        }

        if (ContainsOverlay(_removals, entry) || !ContainsSnapshot(entry))
        {
            return false;
        }

        AddOverlay(_removals, entry);
        _pendingRemovalCount++;
        _count--;
        return true;
    }

    public int EstimateCount(InterfaceDbRangeQuery query)
    {
        var (start, end) = GetSnapshotBounds(query);
        var count = end - start;
        foreach (var bucket in _removals)
        {
            if (query.Contains(bucket.Key))
            {
                count -= bucket.Value.Count;
            }
        }

        foreach (var bucket in _additions)
        {
            if (query.Contains(bucket.Key))
            {
                count += bucket.Value.Count;
            }
        }

        return count;
    }

    public HashSet<string> Search(InterfaceDbRangeQuery query)
    {
        var result = new HashSet<string>(EstimateCount(query), StringComparer.Ordinal);
        var (start, end) = GetSnapshotBounds(query);
        HashSet<string>? valueRemovals = null;
        var currentValue = 0;
        var hasCurrentValue = false;
        for (var index = start; index < end; index++)
        {
            var entry = _snapshot[index];
            if (!hasCurrentValue || entry.Value != currentValue)
            {
                currentValue = entry.Value;
                hasCurrentValue = true;
                _removals.TryGetValue(currentValue, out valueRemovals);
            }

            if (valueRemovals is null || !valueRemovals.Contains(entry.PhysicalKey))
            {
                result.Add(entry.PhysicalKey);
            }
        }

        foreach (var bucket in _additions)
        {
            if (query.Contains(bucket.Key))
            {
                result.UnionWith(bucket.Value);
            }
        }

        return result;
    }

    public void Compact()
    {
        if (_pendingAdditionCount == 0 && _pendingRemovalCount == 0)
        {
            return;
        }

        var sortedAdditions = new InterfaceDbRangeEntry[_pendingAdditionCount];
        var additionOutput = 0;
        foreach (var bucket in _additions)
        {
            foreach (var physicalKey in bucket.Value)
            {
                sortedAdditions[additionOutput++] = new InterfaceDbRangeEntry(bucket.Key, physicalKey);
            }
        }

        Array.Sort(sortedAdditions, EntryComparer);
        var merged = new InterfaceDbRangeEntry[_count];
        var snapshotIndex = 0;
        var additionIndex = 0;
        var outputIndex = 0;
        MoveToNextRetainedSnapshotEntry(ref snapshotIndex);
        while (snapshotIndex < _snapshot.Length && additionIndex < sortedAdditions.Length)
        {
            if (EntryComparer.Compare(_snapshot[snapshotIndex], sortedAdditions[additionIndex]) <= 0)
            {
                merged[outputIndex++] = _snapshot[snapshotIndex++];
                MoveToNextRetainedSnapshotEntry(ref snapshotIndex);
            }
            else
            {
                merged[outputIndex++] = sortedAdditions[additionIndex++];
            }
        }

        while (snapshotIndex < _snapshot.Length)
        {
            merged[outputIndex++] = _snapshot[snapshotIndex++];
            MoveToNextRetainedSnapshotEntry(ref snapshotIndex);
        }

        sortedAdditions.AsSpan(additionIndex).CopyTo(merged.AsSpan(outputIndex));
        outputIndex += sortedAdditions.Length - additionIndex;
        if (outputIndex != merged.Length)
        {
            throw new InvalidOperationException(
                $"Packed-delta compaction expected {merged.Length} entries but wrote {outputIndex}.");
        }

        _snapshot = merged;
        _additions.Clear();
        _removals.Clear();
        _pendingAdditionCount = 0;
        _pendingRemovalCount = 0;
    }

    private void MoveToNextRetainedSnapshotEntry(ref int index)
    {
        while (index < _snapshot.Length && ContainsOverlay(_removals, _snapshot[index]))
        {
            index++;
        }
    }

    private void DeduplicateSnapshot()
    {
        if (_snapshot.Length < 2)
        {
            return;
        }

        var outputIndex = 1;
        for (var inputIndex = 1; inputIndex < _snapshot.Length; inputIndex++)
        {
            if (EntryComparer.Compare(_snapshot[inputIndex - 1], _snapshot[inputIndex]) == 0)
            {
                continue;
            }

            _snapshot[outputIndex++] = _snapshot[inputIndex];
        }

        if (outputIndex != _snapshot.Length)
        {
            Array.Resize(ref _snapshot, outputIndex);
        }
    }

    private bool ContainsSnapshot(InterfaceDbRangeEntry entry)
    {
        var low = LowerBound(entry.Value);
        var high = UpperBound(entry.Value);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var comparison = StringComparer.Ordinal.Compare(
                _snapshot[middle].PhysicalKey,
                entry.PhysicalKey);
            if (comparison < 0)
            {
                low = middle + 1;
            }
            else if (comparison > 0)
            {
                high = middle;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    private (int Start, int End) GetSnapshotBounds(InterfaceDbRangeQuery query)
    {
        var start = !query.LowerBound.HasValue
            ? 0
            : query.IncludeLowerBound
                ? LowerBound(query.LowerBound.Value)
                : UpperBound(query.LowerBound.Value);
        var end = !query.UpperBound.HasValue
            ? _snapshot.Length
            : query.IncludeUpperBound
                ? UpperBound(query.UpperBound.Value)
                : LowerBound(query.UpperBound.Value);
        return (start, end);
    }

    private int LowerBound(int value)
    {
        var low = 0;
        var high = _snapshot.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_snapshot[middle].Value < value)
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

    private int UpperBound(int value)
    {
        var low = 0;
        var high = _snapshot.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_snapshot[middle].Value <= value)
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

    private static void AddOverlay(
        Dictionary<int, HashSet<string>> overlay,
        InterfaceDbRangeEntry entry)
    {
        if (!overlay.TryGetValue(entry.Value, out var physicalKeys))
        {
            physicalKeys = new HashSet<string>(StringComparer.Ordinal);
            overlay.Add(entry.Value, physicalKeys);
        }

        physicalKeys.Add(entry.PhysicalKey);
    }

    private static bool ContainsOverlay(
        Dictionary<int, HashSet<string>> overlay,
        InterfaceDbRangeEntry entry)
        => overlay.TryGetValue(entry.Value, out var physicalKeys)
           && physicalKeys.Contains(entry.PhysicalKey);

    private static bool RemoveOverlay(
        Dictionary<int, HashSet<string>> overlay,
        InterfaceDbRangeEntry entry)
    {
        if (!overlay.TryGetValue(entry.Value, out var physicalKeys)
            || !physicalKeys.Remove(entry.PhysicalKey))
        {
            return false;
        }

        if (physicalKeys.Count == 0)
        {
            overlay.Remove(entry.Value);
        }

        return true;
    }
}
