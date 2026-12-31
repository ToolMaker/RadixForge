// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

namespace RadixForge;

/// <summary>
/// A concurrent, mutable, multi-value adaptive radix index over canonically
/// encoded keys.
/// </summary>
/// <remarks>
/// Keys are path-compressed byte sequences. Sparse child sets use Node4 and
/// Node16 layouts and grow to Node48 or Node256 only when fan-out requires it.
/// The supplied codec defines key equality, ordering, and prefix semantics.
/// The index stores strong references to values. In buffered mode, removal
/// tombstones retain references until compaction or clearing.
/// </remarks>
/// <typeparam name="TKey">The caller-facing key type.</typeparam>
/// <typeparam name="TItem">The indexed value type.</typeparam>
public sealed class RadixIndex<TKey, TItem> : IDisposable
    where TKey : notnull
{
    private const int StackKeyBufferSize = 256;
    private readonly AdaptiveRadixTree<TItem> _addTree;
    private readonly int _automaticCompactionThreshold;
    private readonly IComparer<TItem>? _itemComparer;
    private readonly IEqualityComparer<TItem> _itemEqualityComparer;
    private readonly IRadixKeyCodec<TKey> _keyCodec;
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly AdaptiveRadixTree<TItem> _mainTree;
    private readonly RadixIndexMutationMode _mutationMode;
    private readonly AdaptiveRadixTree<TItem> _removeTree;
    private int _disposed;

    /// <summary>
    /// Initializes a radix index.
    /// </summary>
    /// <param name="keyCodec">The deterministic codec defining key semantics.</param>
    /// <param name="options">Mutation options, or <see langword="null" /> for defaults.</param>
    /// <param name="itemComparer">An optional comparer used to sort snapshot results.</param>
    /// <param name="itemEqualityComparer">The comparer used to match values during removal.</param>
    public RadixIndex(
        IRadixKeyCodec<TKey> keyCodec,
        RadixIndexOptions? options = null,
        IComparer<TItem>? itemComparer = null,
        IEqualityComparer<TItem>? itemEqualityComparer = null)
    {
        ArgumentNullException.ThrowIfNull(keyCodec);
        var resolvedOptions = options ?? RadixIndexOptions.Default;
        if (resolvedOptions.MutationMode is not RadixIndexMutationMode.Buffered
            and not RadixIndexMutationMode.Direct)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                resolvedOptions.MutationMode,
                "Only buffered and direct mutation modes are supported.");
        }

        if (resolvedOptions.AutomaticCompactionThreshold < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                resolvedOptions.AutomaticCompactionThreshold,
                "The automatic compaction threshold cannot be negative.");
        }

        _keyCodec = keyCodec;
        _mutationMode = resolvedOptions.MutationMode;
        _automaticCompactionThreshold = resolvedOptions.AutomaticCompactionThreshold;
        _itemComparer = itemComparer;
        _itemEqualityComparer = itemEqualityComparer ?? EqualityComparer<TItem>.Default;
        _mainTree = CreateTree();
        _addTree = CreateTree();
        _removeTree = CreateTree();
    }

    /// <summary>Gets the configured automatic-compaction threshold.</summary>
    public int AutomaticCompactionThreshold => _automaticCompactionThreshold;

    /// <summary>Gets the number of values currently visible through the index.</summary>
    public int Count
    {
        get
        {
            ThrowIfDisposed();
            _lock.EnterReadLock();
            try
            {
                if (_mutationMode == RadixIndexMutationMode.Direct)
                {
                    return _mainTree.Count;
                }

                return VisibleCount(_mainTree.Count, _addTree.Count, _removeTree.Count);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the codec defining key equality and prefix behavior.</summary>
    public IRadixKeyCodec<TKey> KeyCodec => _keyCodec;

    /// <summary>Gets the configured mutation strategy.</summary>
    public RadixIndexMutationMode MutationMode => _mutationMode;

    /// <summary>Gets the number of values waiting in the addition overlay.</summary>
    public int PendingAdditionCount
    {
        get
        {
            ThrowIfDisposed();
            _lock.EnterReadLock();
            try
            {
                return _addTree.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the number of removal tombstones waiting for compaction.</summary>
    public int PendingRemovalCount
    {
        get
        {
            ThrowIfDisposed();
            _lock.EnterReadLock();
            try
            {
                return _removeTree.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Adds one value under the supplied key.</summary>
    public void Add(TKey key, TItem item)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);

        _lock.EnterWriteLock();
        try
        {
            AddCore(encoded.Bytes, item);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>Adds a sequence of key/value entries atomically with respect to readers.</summary>
    /// <returns>The number of values added.</returns>
    public int AddRange(IEnumerable<(TKey Key, TItem Item)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return AddRangeCore(entries.Select(static entry =>
            new KeyValuePair<TKey, TItem>(entry.Key, entry.Item)));
    }

    /// <summary>Adds a sequence of key/value entries atomically with respect to readers.</summary>
    /// <returns>The number of values added.</returns>
    public int AddRange(IEnumerable<KeyValuePair<TKey, TItem>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return AddRangeCore(entries);
    }

    /// <summary>Removes all values and releases references held by the index.</summary>
    public void Clear()
    {
        ThrowIfDisposed();
        _lock.EnterWriteLock();
        try
        {
            _mainTree.Clear();
            _addTree.Clear();
            _removeTree.Clear();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>Folds pending buffered mutations into the main tree.</summary>
    public RadixIndexCompactionResult Compact()
    {
        ThrowIfDisposed();
        _lock.EnterWriteLock();
        try
        {
            return CompactCore();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>Counts visible values whose key begins with the encoded prefix.</summary>
    public int CountByPrefix(TKey prefix)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(prefix);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, prefix, stackBuffer);
        return CountVisible(encoded.Bytes, includeDescendants: true);
    }

    /// <summary>
    /// Counts values matching the first <paramref name="encodedPrefixLength" />
    /// bytes of the encoded key. This overload enables numeric high-byte partitions.
    /// </summary>
    public int CountByPrefix(TKey key, int encodedPrefixLength)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return CountVisible(
            SlicePrefix(encoded.Bytes, encodedPrefixLength),
            includeDescendants: true);
    }

    /// <summary>Counts visible values whose key exactly matches the supplied key.</summary>
    public int CountExact(TKey key)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return CountVisible(encoded.Bytes, includeDescendants: false);
    }

    /// <summary>
    /// Counts visible values whose encoded keys fall within the supplied range.
    /// </summary>
    /// <remarks>
    /// Range ordering is the lexicographic byte ordering produced by
    /// <see cref="KeyCodec" />.
    /// </remarks>
    public int CountInRange(RadixKeyRange<TKey> range)
    {
        ThrowIfDisposed();
        Span<byte> lowerStackBuffer = stackalloc byte[StackKeyBufferSize];
        Span<byte> upperStackBuffer = stackalloc byte[StackKeyBufferSize];
        using var lowerEncoded = range.HasLowerBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.LowerBound, lowerStackBuffer)
            : default;
        using var upperEncoded = range.HasUpperBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.UpperBound, upperStackBuffer)
            : default;
        ValidateEncodedRange(range, lowerEncoded.Bytes, upperEncoded.Bytes);
        return CountVisibleRange(range, lowerEncoded.Bytes, upperEncoded.Bytes);
    }

    /// <summary>Releases locks and strong references. Repeated calls are safe.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _lock.EnterWriteLock();
        try
        {
            _mainTree.Clear();
            _addTree.Clear();
            _removeTree.Clear();
        }
        finally
        {
            _lock.ExitWriteLock();
            _lock.Dispose();
        }
    }

    /// <summary>
    /// Lazily enumerates exact matches while holding a read lock. Dispose the
    /// enumerator promptly so writers can continue.
    /// </summary>
    public IEnumerable<TItem> EnumerateExact(TKey key)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        return EnumerateVisible(EncodeToArray(key), includeDescendants: false);
    }

    /// <summary>
    /// Lazily enumerates prefix matches while holding a read lock. Dispose the
    /// enumerator promptly so writers can continue.
    /// </summary>
    public IEnumerable<TItem> EnumerateByPrefix(TKey prefix)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(prefix);
        return EnumerateVisible(EncodeToArray(prefix), includeDescendants: true);
    }

    /// <summary>Lazily enumerates a byte-length prefix of an encoded key.</summary>
    public IEnumerable<TItem> EnumerateByPrefix(TKey key, int encodedPrefixLength)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        var encoded = EncodeToArray(key);
        ValidatePrefixLength(encoded.Length, encodedPrefixLength);
        return EnumerateVisible(encoded[..encodedPrefixLength], includeDescendants: true);
    }

    /// <summary>Returns a snapshot of values matching an encoded key prefix.</summary>
    public IReadOnlyList<TItem> FindByPrefix(TKey prefix)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(prefix);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, prefix, stackBuffer);
        return FindSnapshot(encoded.Bytes, includeDescendants: true);
    }

    /// <summary>Returns a snapshot matching a byte-length prefix of an encoded key.</summary>
    public IReadOnlyList<TItem> FindByPrefix(TKey key, int encodedPrefixLength)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return FindSnapshot(
            SlicePrefix(encoded.Bytes, encodedPrefixLength),
            includeDescendants: true);
    }

    /// <summary>Returns a snapshot of values exactly matching the supplied key.</summary>
    public IReadOnlyList<TItem> FindExact(TKey key)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return FindSnapshot(encoded.Bytes, includeDescendants: false);
    }

    /// <summary>
    /// Returns a snapshot of values whose encoded keys fall within the supplied range.
    /// </summary>
    /// <remarks>Snapshot result order is not guaranteed unless an item comparer was supplied.</remarks>
    public IReadOnlyList<TItem> FindInRange(RadixKeyRange<TKey> range)
    {
        ThrowIfDisposed();
        Span<byte> lowerStackBuffer = stackalloc byte[StackKeyBufferSize];
        Span<byte> upperStackBuffer = stackalloc byte[StackKeyBufferSize];
        using var lowerEncoded = range.HasLowerBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.LowerBound, lowerStackBuffer)
            : default;
        using var upperEncoded = range.HasUpperBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.UpperBound, upperStackBuffer)
            : default;
        ValidateEncodedRange(range, lowerEncoded.Bytes, upperEncoded.Bytes);
        return FindRangeSnapshot(range, lowerEncoded.Bytes, upperEncoded.Bytes);
    }

    /// <summary>Removes one visible matching value from the supplied key.</summary>
    public bool Remove(TKey key, TItem item)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);

        _lock.EnterWriteLock();
        try
        {
            if (_mutationMode == RadixIndexMutationMode.Direct)
            {
                return _mainTree.Remove(encoded.Bytes, item);
            }

            if (_addTree.Remove(encoded.Bytes, item))
            {
                return true;
            }

            var committedCount = _mainTree.CountMatchingValue(encoded.Bytes, item);
            var removedCount = _removeTree.CountMatchingValue(encoded.Bytes, item);
            if (committedCount <= removedCount)
            {
                return false;
            }

            _removeTree.Add(encoded.Bytes, item);
            CompactIfNeeded();
            return true;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Visits exact matches. In direct mode without an item comparer, traversal
    /// avoids a result collection and the callback runs under a read lock. Other
    /// configurations snapshot visible values and invoke the callback after the lock.
    /// </summary>
    /// <returns>The number of visited values.</returns>
    public int VisitExact(TKey key, Action<TItem> visitor)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(visitor);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return VisitVisible(encoded.Bytes, includeDescendants: false, visitor);
    }

    /// <summary>
    /// Visits values whose encoded keys fall within the supplied range. In direct
    /// mode without an item comparer, traversal avoids a result collection and the
    /// callback runs under a read lock. Other configurations snapshot visible values
    /// and invoke the callback after the lock.
    /// </summary>
    /// <returns>The number of visited values.</returns>
    public int VisitInRange(RadixKeyRange<TKey> range, Action<TItem> visitor)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(visitor);
        Span<byte> lowerStackBuffer = stackalloc byte[StackKeyBufferSize];
        Span<byte> upperStackBuffer = stackalloc byte[StackKeyBufferSize];
        using var lowerEncoded = range.HasLowerBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.LowerBound, lowerStackBuffer)
            : default;
        using var upperEncoded = range.HasUpperBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.UpperBound, upperStackBuffer)
            : default;
        ValidateEncodedRange(range, lowerEncoded.Bytes, upperEncoded.Bytes);
        return VisitVisibleRange(
            range,
            lowerEncoded.Bytes,
            upperEncoded.Bytes,
            visitor);
    }

    /// <summary>
    /// Visits prefix matches. In direct mode without an item comparer, traversal
    /// avoids a result collection and the callback runs under a read lock. Other
    /// configurations snapshot visible values and invoke the callback after the lock.
    /// </summary>
    /// <returns>The number of visited values.</returns>
    public int VisitByPrefix(TKey prefix, Action<TItem> visitor)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(visitor);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, prefix, stackBuffer);
        return VisitVisible(encoded.Bytes, includeDescendants: true, visitor);
    }

    /// <summary>Visits a byte-length prefix of an encoded key.</summary>
    /// <returns>The number of visited values.</returns>
    public int VisitByPrefix(TKey key, int encodedPrefixLength, Action<TItem> visitor)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(visitor);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return VisitVisible(
            SlicePrefix(encoded.Bytes, encodedPrefixLength),
            includeDescendants: true,
            visitor);
    }

    internal static int VisibleCount(int committed, int added, int removed)
        => checked((int)((long)committed + added - removed));

    // Snapshots first collect committed values, remove hidden entries, then
    // append additions. The two pre-filter totals are never held together.
    internal static int SnapshotCapacity(int committed, int added, int removed)
        => Math.Max(committed, VisibleCount(committed, added, removed));

    private void EnsureCanAdd(int additions)
    {
        var visible = VisibleCount(_mainTree.Count, _addTree.Count, _removeTree.Count);
        if (additions > int.MaxValue - visible)
        {
            throw new InvalidOperationException("The radix index cannot contain more than Int32.MaxValue values.");
        }
    }

    private void AddCore(ReadOnlySpan<byte> encodedKey, TItem item)
    {
        if (_mutationMode == RadixIndexMutationMode.Buffered)
        {
            EnsureCanAdd(1);
        }

        var target = _mutationMode == RadixIndexMutationMode.Direct ? _mainTree : _addTree;
        target.Add(encodedKey, item);
        CompactIfNeeded();
    }

    private int AddRangeCore(IEnumerable<KeyValuePair<TKey, TItem>> entries)
    {
        ThrowIfDisposed();
        var capacity = entries.TryGetNonEnumeratedCount(out var count) ? Math.Clamp(count, 0, 4096) : 0;
        using var buffers = new RadixBatchKeyBuffer();
        var encodedEntries = new List<(ReadOnlyMemory<byte> Key, TItem Item)>(capacity);
        foreach (var entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry.Key);
            var length = RadixEncodedKeyBuffer<TKey>.GetLength(_keyCodec, entry.Key);
            var key = buffers.Allocate(length);
            RadixEncodedKeyBuffer<TKey>.EncodeExactly(_keyCodec, entry.Key, key.Span);
            encodedEntries.Add((key, entry.Value));
        }

        if (encodedEntries.Count == 0)
        {
            return 0;
        }

        _lock.EnterWriteLock();
        try
        {
            EnsureCanAdd(encodedEntries.Count);
            var target = _mutationMode == RadixIndexMutationMode.Direct ? _mainTree : _addTree;
            foreach (var entry in encodedEntries)
            {
                target.Add(entry.Key.Span, entry.Item);
            }

            CompactIfNeeded();
            return encodedEntries.Count;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private RadixIndexCompactionResult CompactCore()
    {
        var removedCount = _removeTree.ApplyTo(_mainTree, remove: true);
        _removeTree.Clear();
        var addedCount = _addTree.ApplyTo(_mainTree, remove: false);
        _addTree.Clear();
        return new RadixIndexCompactionResult(addedCount, removedCount);
    }

    private void CompactIfNeeded()
    {
        if (_mutationMode != RadixIndexMutationMode.Buffered
            || _automaticCompactionThreshold == 0
            || (long)_addTree.Count + _removeTree.Count < _automaticCompactionThreshold)
        {
            return;
        }

        CompactCore();
    }

    private int CountVisible(ReadOnlySpan<byte> key, bool includeDescendants)
    {
        _lock.EnterReadLock();
        try
        {
            if (_mutationMode == RadixIndexMutationMode.Direct)
            {
                return GetCount(_mainTree, key, includeDescendants);
            }

            return VisibleCount(
                GetCount(_mainTree, key, includeDescendants),
                GetCount(_addTree, key, includeDescendants),
                GetCount(_removeTree, key, includeDescendants));
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private int CountVisibleRange(
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound)
    {
        _lock.EnterReadLock();
        try
        {
            if (_mutationMode == RadixIndexMutationMode.Direct)
            {
                return GetRangeCount(_mainTree, range, lowerBound, upperBound);
            }

            return VisibleCount(
                GetRangeCount(_mainTree, range, lowerBound, upperBound),
                GetRangeCount(_addTree, range, lowerBound, upperBound),
                GetRangeCount(_removeTree, range, lowerBound, upperBound));
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private AdaptiveRadixTree<TItem> CreateTree()
        => new(_itemComparer, _itemEqualityComparer);

    private byte[] EncodeToArray(TKey key)
    {
        var length = RadixEncodedKeyBuffer<TKey>.GetLength(_keyCodec, key);
        var encoded = GC.AllocateUninitializedArray<byte>(length);
        RadixEncodedKeyBuffer<TKey>.EncodeExactly(_keyCodec, key, encoded);
        return encoded;
    }

    private IEnumerable<TItem> EnumerateVisible(byte[] key, bool includeDescendants)
    {
        _lock.EnterReadLock();
        try
        {
            if (_mutationMode == RadixIndexMutationMode.Direct)
            {
                foreach (var item in _mainTree.EnumerateMatching(key, includeDescendants))
                {
                    yield return item;
                }

                yield break;
            }

            var removedCount = GetCount(_removeTree, key, includeDescendants);
            RadixValueMultiset<TItem>? removals = null;
            if (removedCount > 0)
            {
                removals = new RadixValueMultiset<TItem>(
                    _itemEqualityComparer,
                    removedCount);
                foreach (var removed in _removeTree.EnumerateMatching(key, includeDescendants))
                {
                    removals.Add(removed);
                }
            }

            foreach (var item in _mainTree.EnumerateMatching(key, includeDescendants))
            {
                if (removals is null || !removals.TryTake(item))
                {
                    yield return item;
                }
            }

            foreach (var item in _addTree.EnumerateMatching(key, includeDescendants))
            {
                yield return item;
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private IReadOnlyList<TItem> FindSnapshot(ReadOnlySpan<byte> key, bool includeDescendants)
    {
        _lock.EnterReadLock();
        try
        {
            return FindSnapshotCore(key, includeDescendants);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private IReadOnlyList<TItem> FindSnapshotCore(ReadOnlySpan<byte> key, bool includeDescendants)
    {
        var main = _mainTree.Select(key, includeDescendants);
        var mainCount = main.Count;
        if (_mutationMode == RadixIndexMutationMode.Direct)
        {
            if (mainCount == 0)
            {
                return Array.Empty<TItem>();
            }

            var directResults = new List<TItem>(mainCount);
            main.CopyTo(new(directResults));
            if (_itemComparer is not null && (includeDescendants || !StrictlyOrdered(directResults, _itemComparer)))
            {
                directResults.Sort(_itemComparer);
            }

            return directResults;
        }

        var additions = _addTree.Select(key, includeDescendants);
        var addCount = additions.Count;
        if (mainCount == 0 && addCount == 0)
        {
            return Array.Empty<TItem>();
        }

        var removals = _removeTree.Select(key, includeDescendants);
        var results = new List<TItem>(SnapshotCapacity(mainCount, addCount, removals.Count));
        main.CopyTo(new(results));
        if (removals.Count > 0)
        {
            var removed = new List<TItem>(removals.Count);
            removals.CopyTo(new(removed));
            FilterRemovedValues(results, removed);
        }

        additions.CopyTo(new(results));
        if (_itemComparer is not null)
        {
            results.Sort(_itemComparer);
        }

        return results;
    }

    // An exact node already maintains comparer order. Keep the original
    // snapshot sort for ties so equal-ranked values retain the same behavior.
    private static bool StrictlyOrdered(List<TItem> values, IComparer<TItem> comparer)
    {
        for (var i = 1; i < values.Count; i++)
        {
            if (comparer.Compare(values[i - 1], values[i]) >= 0)
            {
                return false;
            }
        }

        return true;
    }

    private IReadOnlyList<TItem> FindRangeSnapshot(
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound)
    {
        _lock.EnterReadLock();
        try
        {
            return FindRangeSnapshotCore(range, lowerBound, upperBound);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private IReadOnlyList<TItem> FindRangeSnapshotCore(
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound)
    {
        var mainCount = GetRangeCount(_mainTree, range, lowerBound, upperBound);
        if (_mutationMode == RadixIndexMutationMode.Direct)
        {
            if (mainCount == 0)
            {
                return Array.Empty<TItem>();
            }

            var directResults = new List<TItem>(mainCount);
            VisitTreeRange(_mainTree, range, lowerBound, upperBound, new(directResults));
            if (_itemComparer is not null)
            {
                directResults.Sort(_itemComparer);
            }

            return directResults;
        }

        var addCount = GetRangeCount(_addTree, range, lowerBound, upperBound);
        if (mainCount == 0 && addCount == 0)
        {
            return Array.Empty<TItem>();
        }

        var removedCount = GetRangeCount(_removeTree, range, lowerBound, upperBound);
        var results = new List<TItem>(SnapshotCapacity(mainCount, addCount, removedCount));
        VisitTreeRange(_mainTree, range, lowerBound, upperBound, new(results));
        if (removedCount > 0)
        {
            var removed = new List<TItem>(removedCount);
            VisitTreeRange(_removeTree, range, lowerBound, upperBound, new(removed));
            FilterRemovedValues(results, removed);
        }

        VisitTreeRange(_addTree, range, lowerBound, upperBound, new(results));
        if (_itemComparer is not null)
        {
            results.Sort(_itemComparer);
        }

        return results;
    }

    private static int GetCount(
        AdaptiveRadixTree<TItem> tree,
        ReadOnlySpan<byte> key,
        bool includeDescendants)
        => includeDescendants ? tree.CountByPrefix(key) : tree.CountExact(key);

    private static int GetRangeCount(
        AdaptiveRadixTree<TItem> tree,
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound)
        => tree.CountInRange(
            lowerBound,
            range.HasLowerBound,
            range.IncludeLowerBound,
            upperBound,
            range.HasUpperBound,
            range.IncludeUpperBound);

    private static int VisitTreeRange(
        AdaptiveRadixTree<TItem> tree,
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound,
        AdaptiveRadixTree<TItem>.ValueSink sink)
        => tree.VisitInRange(
            lowerBound,
            range.HasLowerBound,
            range.IncludeLowerBound,
            upperBound,
            range.HasUpperBound,
            range.IncludeUpperBound,
            sink);

    private void FilterRemovedValues(List<TItem> values, List<TItem> removals)
    {
        var removedCount = removals.Count;
        if (removedCount < 16)
        {
            foreach (var removed in removals)
            {
                TryRemoveFirstMatch(values, removed);
            }

            return;
        }

        var removalCounts = new RadixValueMultiset<TItem>(
            _itemEqualityComparer,
            removedCount);
        foreach (var removed in removals)
        {
            removalCounts.Add(removed);
        }

        var writeIndex = 0;
        for (var readIndex = 0; readIndex < values.Count; readIndex++)
        {
            var value = values[readIndex];
            if (removalCounts.TryTake(value))
            {
                continue;
            }

            if (writeIndex != readIndex)
            {
                values[writeIndex] = value;
            }

            writeIndex++;
        }

        if (writeIndex < values.Count)
        {
            values.RemoveRange(writeIndex, values.Count - writeIndex);
        }
    }

    private static ReadOnlySpan<byte> SlicePrefix(
        ReadOnlySpan<byte> encoded,
        int encodedPrefixLength)
    {
        ValidatePrefixLength(encoded.Length, encodedPrefixLength);
        return encoded[..encodedPrefixLength];
    }

    private void ThrowIfDisposed()
        => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private bool TryRemoveFirstMatch(List<TItem> values, TItem value)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (!_itemEqualityComparer.Equals(values[index], value))
            {
                continue;
            }

            values.RemoveAt(index);
            return true;
        }

        return false;
    }

    private static void ValidatePrefixLength(int encodedLength, int encodedPrefixLength)
    {
        if ((uint)encodedPrefixLength > (uint)encodedLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(encodedPrefixLength),
                encodedPrefixLength,
                "The encoded prefix length must be between zero and the encoded key length.");
        }
    }

    private static void ValidateEncodedRange(
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound)
    {
        if (range.HasLowerBound
            && range.HasUpperBound
            && lowerBound.SequenceCompareTo(upperBound) > 0)
        {
            throw new ArgumentException(
                "The encoded lower bound must not be greater than the encoded upper bound.",
                nameof(range));
        }
    }

    private int VisitVisible(
        ReadOnlySpan<byte> key,
        bool includeDescendants,
        Action<TItem> visitor)
    {
        IReadOnlyList<TItem>? snapshot = null;
        _lock.EnterReadLock();
        try
        {
            if (_mutationMode == RadixIndexMutationMode.Direct && _itemComparer is null)
            {
                return _mainTree.VisitMatching(key, includeDescendants, new(visitor));
            }

            snapshot = FindSnapshotCore(key, includeDescendants);
        }
        finally
        {
            _lock.ExitReadLock();
        }

        foreach (var item in snapshot)
        {
            visitor(item);
        }

        return snapshot.Count;
    }

    private int VisitVisibleRange(
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound,
        Action<TItem> visitor)
    {
        IReadOnlyList<TItem>? snapshot = null;
        _lock.EnterReadLock();
        try
        {
            if (_mutationMode == RadixIndexMutationMode.Direct && _itemComparer is null)
            {
                return VisitTreeRange(
                    _mainTree,
                    range,
                    lowerBound,
                    upperBound,
                    new(visitor));
            }

            snapshot = FindRangeSnapshotCore(range, lowerBound, upperBound);
        }
        finally
        {
            _lock.ExitReadLock();
        }

        foreach (var item in snapshot)
        {
            visitor(item);
        }

        return snapshot.Count;
    }
}
