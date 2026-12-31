// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Runtime.InteropServices;

namespace RadixForge;

internal sealed class RadixValueMultiset<TItem>
{
    private readonly Dictionary<RadixValueKey<TItem>, int> _counts;

    public RadixValueMultiset(
        IEqualityComparer<TItem> equalityComparer,
        int capacity = 0)
    {
        _counts = new Dictionary<RadixValueKey<TItem>, int>(
            capacity,
            new RadixValueKeyComparer<TItem>(equalityComparer));
    }

    public void Add(TItem value)
    {
        var key = new RadixValueKey<TItem>(value);
        ref var count = ref CollectionsMarshal.GetValueRefOrAddDefault(_counts, key, out _);
        count++;
    }

    public int GetCount(TItem value)
        => _counts.TryGetValue(new RadixValueKey<TItem>(value), out var count)
            ? count
            : 0;

    public bool TryTake(TItem value)
    {
        var key = new RadixValueKey<TItem>(value);
        if (!_counts.TryGetValue(key, out var count))
        {
            return false;
        }

        if (count == 1)
        {
            _counts.Remove(key);
        }
        else
        {
            _counts[key] = count - 1;
        }

        return true;
    }

    private readonly record struct RadixValueKey<TValue>(TValue Value);

    private sealed class RadixValueKeyComparer<TValue>(
        IEqualityComparer<TValue> equalityComparer)
        : IEqualityComparer<RadixValueKey<TValue>>
    {
        public bool Equals(
            RadixValueKey<TValue> x,
            RadixValueKey<TValue> y)
            => equalityComparer.Equals(x.Value, y.Value);

        public int GetHashCode(RadixValueKey<TValue> obj)
            => obj.Value is null ? 0 : equalityComparer.GetHashCode(obj.Value);
    }
}
