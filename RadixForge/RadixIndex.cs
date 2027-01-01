// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Buffers;
using System.Runtime.CompilerServices;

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

    /// <summary>Collects values matching an encoded key prefix in a new collection of the requested type.</summary>
    /// <remarks>A list retains duplicates. A set applies its own equality rules. Collection code runs under the read lock and must not reenter this index.</remarks>
    public TCollection FindByPrefix<TCollection>(TKey prefix)
        where TCollection : class, ICollection<TItem>, new()
        => FindByPrefix(prefix, ResultCollection<TItem>.Create<TCollection>);

    /// <summary>Collects values matching an encoded key prefix in the collection returned by the factory.</summary>
    /// <remarks>
    /// The factory receives the visible match count before deduplication and must return a fresh, empty,
    /// writable collection. The factory and collection run under the read lock and must not reenter this index.
    /// </remarks>
    public TCollection FindByPrefix<TCollection>(
        TKey prefix,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(collectionFactory);
        ArgumentNullException.ThrowIfNull(prefix);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, prefix, stackBuffer);
        return FindSnapshot(encoded.Bytes, includeDescendants: true, collectionFactory);
    }

    /// <summary>Collects values matching a byte-length prefix of an encoded key in a new collection of the requested type.</summary>
    /// <remarks>A list retains duplicates. A set applies its own equality rules. Collection code runs under the read lock and must not reenter this index.</remarks>
    public TCollection FindByPrefix<TCollection>(TKey key, int encodedPrefixLength)
        where TCollection : class, ICollection<TItem>, new()
        => FindByPrefix(key, encodedPrefixLength, ResultCollection<TItem>.Create<TCollection>);

    /// <summary>Collects values matching a byte-length prefix of an encoded key in the collection returned by the factory.</summary>
    /// <remarks>
    /// The factory receives the visible match count before deduplication and must return a fresh, empty,
    /// writable collection. The factory and collection run under the read lock and must not reenter this index.
    /// </remarks>
    public TCollection FindByPrefix<TCollection>(
        TKey key,
        int encodedPrefixLength,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(collectionFactory);
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return FindSnapshot(
            SlicePrefix(encoded.Bytes, encodedPrefixLength),
            includeDescendants: true,
            collectionFactory);
    }

    /// <summary>Collects values matching the supplied key exactly in a new collection of the requested type.</summary>
    /// <remarks>A list retains duplicates. A set applies its own equality rules. Collection code runs under the read lock and must not reenter this index.</remarks>
    public TCollection FindExact<TCollection>(TKey key)
        where TCollection : class, ICollection<TItem>, new()
        => FindExact(key, ResultCollection<TItem>.Create<TCollection>);

    /// <summary>Collects values matching the supplied key exactly in the collection returned by the factory.</summary>
    /// <remarks>
    /// The factory receives the visible match count before deduplication and must return a fresh, empty,
    /// writable collection. The factory and collection run under the read lock and must not reenter this index.
    /// </remarks>
    public TCollection FindExact<TCollection>(
        TKey key,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(collectionFactory);
        ArgumentNullException.ThrowIfNull(key);
        Span<byte> stackBuffer = stackalloc byte[StackKeyBufferSize];
        using var encoded = new RadixEncodedKeyBuffer<TKey>(_keyCodec, key, stackBuffer);
        return FindSnapshot(encoded.Bytes, includeDescendants: false, collectionFactory);
    }

    /// <summary>Collects values in the supplied range in a new collection of the requested type.</summary>
    /// <remarks>A list retains duplicates. A set applies its own equality rules. Collection code runs under the read lock and must not reenter this index.</remarks>
    public TCollection FindInRange<TCollection>(RadixKeyRange<TKey> range)
        where TCollection : class, ICollection<TItem>, new()
        => FindInRange(range, ResultCollection<TItem>.Create<TCollection>);

    /// <summary>Collects values in the supplied range in the collection returned by the factory.</summary>
    /// <remarks>
    /// The factory receives the visible match count before deduplication and must return a fresh, empty,
    /// writable collection. The factory and collection run under the read lock and must not reenter this index.
    /// </remarks>
    public TCollection FindInRange<TCollection>(
        RadixKeyRange<TKey> range,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(collectionFactory);
        Span<byte> lowerStackBuffer = stackalloc byte[StackKeyBufferSize];
        Span<byte> upperStackBuffer = stackalloc byte[StackKeyBufferSize];
        using var lowerEncoded = range.HasLowerBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.LowerBound, lowerStackBuffer)
            : default;
        using var upperEncoded = range.HasUpperBound
            ? new RadixEncodedKeyBuffer<TKey>(_keyCodec, range.UpperBound, upperStackBuffer)
            : default;
        ValidateEncodedRange(range, lowerEncoded.Bytes, upperEncoded.Bytes);
        return FindRangeSnapshot(range, lowerEncoded.Bytes, upperEncoded.Bytes, collectionFactory);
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

    private TCollection FindSnapshot<TCollection>(
        ReadOnlySpan<byte> key,
        bool includeDescendants,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        _lock.EnterReadLock();
        try
        {
            return FindSnapshotCore(key, includeDescendants, collectionFactory);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private TCollection FindSnapshotCore<TCollection>(
        ReadOnlySpan<byte> key,
        bool includeDescendants,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        var main = _mainTree.Select(key, includeDescendants);
        var buffered = _mutationMode == RadixIndexMutationMode.Buffered;
        return Collect(
            main,
            buffered ? _addTree.Select(key, includeDescendants) : default,
            buffered ? _removeTree.Select(key, includeDescendants) : default,
            collectionFactory,
            orderedExact: !buffered && !includeDescendants);
    }

    private TCollection FindRangeSnapshot<TCollection>(
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        _lock.EnterReadLock();
        try
        {
            return FindRangeSnapshotCore(range, lowerBound, upperBound, collectionFactory);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private TCollection FindRangeSnapshotCore<TCollection>(
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lowerBound,
        ReadOnlySpan<byte> upperBound,
        Func<int, TCollection> collectionFactory)
        where TCollection : class, ICollection<TItem>
    {
        var buffered = _mutationMode == RadixIndexMutationMode.Buffered;
        return Collect(
            new RangeSelection(_mainTree, range, lowerBound, upperBound),
            buffered ? new RangeSelection(_addTree, range, lowerBound, upperBound) : default,
            buffered ? new RangeSelection(_removeTree, range, lowerBound, upperBound) : default,
            collectionFactory,
            orderedExact: false);
    }

    private readonly ref struct RangeSelection(
        AdaptiveRadixTree<TItem> tree,
        RadixKeyRange<TKey> range,
        ReadOnlySpan<byte> lower,
        ReadOnlySpan<byte> upper) : AdaptiveRadixTree<TItem>.ISelection
    {
        private readonly ReadOnlySpan<byte> _lower = lower;
        private readonly ReadOnlySpan<byte> _upper = upper;

        public int Count { get; } = GetRangeCount(tree, range, lower, upper);

        public void CopyTo(AdaptiveRadixTree<TItem>.ValueSink sink)
            => VisitTreeRange(tree, range, _lower, _upper, sink);
    }

    private TCollection Collect<TSelection, TCollection>(
        TSelection main,
        TSelection additions,
        TSelection removals,
        Func<int, TCollection> collectionFactory,
        bool orderedExact)
        where TSelection : struct, AdaptiveRadixTree<TItem>.ISelection, allows ref struct
        where TCollection : class, ICollection<TItem>
    {
        var count = VisibleCount(main.Count, additions.Count, removals.Count);
        var results = ResultCollection<TItem>.GetEmpty(collectionFactory, count);
        if (count == 0)
        {
            return results;
        }

        if (_itemComparer is not null && count > 1 && results.GetType() != typeof(List<TItem>))
        {
            CopySorted(main, additions, removals, count, results);
            return results;
        }

        CopyVisible(main, additions, removals, new(results));
        if (_itemComparer is not null && results is List<TItem> list
            && (!orderedExact || !StrictlyOrdered(list, _itemComparer)))
        {
            list.Sort(_itemComparer);
        }

        return results;
    }

    private void CopyVisible<TSelection>(
        TSelection main,
        TSelection additions,
        TSelection removals,
        AdaptiveRadixTree<TItem>.ValueSink sink)
        where TSelection : struct, AdaptiveRadixTree<TItem>.ISelection, allows ref struct
    {
        if (removals.Count == 0)
        {
            main.CopyTo(sink);
        }
        else
        {
            // A set can collapse duplicate values. Resolve the index's removal
            // multiplicities before the destination applies its own equality.
            CopySurvivors(main, removals, sink);
        }

        if (additions.Count > 0)
        {
            additions.CopyTo(sink);
        }
    }

    private void CopySurvivors<TSelection>(
        TSelection main,
        TSelection removals,
        AdaptiveRadixTree<TItem>.ValueSink sink)
        where TSelection : struct, AdaptiveRadixTree<TItem>.ISelection, allows ref struct
    {
        var removed = new RadixValueMultiset<TItem>(_itemEqualityComparer, removals.Count);
        removals.CopyTo(new(removed.Add));
        main.CopyTo(new(value =>
        {
            if (!removed.TryTake(value))
            {
                sink.Add(value);
            }
        }));
    }

    // Arbitrary collections cannot be sorted in place. With an explicit
    // item comparer, supply values in the same order as the list snapshot.
    private void CopySorted<TSelection>(
        TSelection main,
        TSelection additions,
        TSelection removals,
        int count,
        ICollection<TItem> results)
        where TSelection : struct, AdaptiveRadixTree<TItem>.ISelection, allows ref struct
    {
        var buffer = ArrayPool<TItem>.Shared.Rent(count);
        try
        {
            var written = 0;
            CopyVisible(main, additions, removals, new(value => buffer[written++] = value));
            var sorted = buffer.AsSpan(0, written);
            sorted.Sort(_itemComparer);
            foreach (var value in sorted)
            {
                results.Add(value);
            }
        }
        finally
        {
            ArrayPool<TItem>.Shared.Return(buffer, RuntimeHelpers.IsReferenceOrContainsReferences<TItem>());
        }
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

    private static ReadOnlySpan<byte> SlicePrefix(
        ReadOnlySpan<byte> encoded,
        int encodedPrefixLength)
    {
        ValidatePrefixLength(encoded.Length, encodedPrefixLength);
        return encoded[..encodedPrefixLength];
    }

    private void ThrowIfDisposed()
        => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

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
        List<TItem> snapshot;
        _lock.EnterReadLock();
        try
        {
            if (_mutationMode == RadixIndexMutationMode.Direct && _itemComparer is null)
            {
                return _mainTree.VisitMatching(key, includeDescendants, new(visitor));
            }

            snapshot = FindSnapshotCore(key, includeDescendants, ResultCollection<TItem>.Create<List<TItem>>);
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
        List<TItem> snapshot;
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

            snapshot = FindRangeSnapshotCore(range, lowerBound, upperBound, ResultCollection<TItem>.Create<List<TItem>>);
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
