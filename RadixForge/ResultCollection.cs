// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge;

internal static class ResultCollection<TItem>
{
    internal static TCollection Create<TCollection>(int capacity)
        where TCollection : class, ICollection<TItem>, new()
    {
        var results = new TCollection();
        EnsureCapacity(results, capacity);
        return results;
    }

    internal static TCollection GetEmpty<TCollection>(Func<int, TCollection> collectionFactory, int capacity)
        where TCollection : class, ICollection<TItem>
    {
        var results = collectionFactory(capacity);
        if (results is null || results.IsReadOnly || results.Count != 0)
        {
            throw new InvalidOperationException("The result collection must be non-null, empty and writable.");
        }

        return results;
    }

    // ICollection has no capacity API. Other collection types can reserve
    // their own storage using the count supplied to the caller's factory.
    internal static void EnsureCapacity(ICollection<TItem>? results, int capacity)
    {
        if (results is List<TItem> list)
        {
            list.EnsureCapacity(capacity);
        }
        else if (results is HashSet<TItem> set)
        {
            set.EnsureCapacity(capacity);
        }
    }
}
