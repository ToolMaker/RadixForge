// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RadixForge;

/// <summary>
/// A concurrent, mutable substring index using packed UTF-16 trigrams and
/// adaptive sparse or bitmap postings.
/// </summary>
/// <remarks>
/// Each item identifies one indexed string and can be inserted or replaced with
/// <see cref="Upsert" />. Queries use exact <see cref="StringComparison.Ordinal" />
/// semantics. Each posting identifies exact matches of one UTF-16 trigram.
/// For longer substrings the runtime string implementation verifies candidates
/// so overlapping or out-of-order grams cannot produce false results.
///
/// Committed data is immutable. Mutations are held in a small scanned overlay with
/// tombstones until automatic or explicit compaction builds a replacement segment.
/// The index stores strong references to both items and strings.
/// </remarks>
/// <typeparam name="TItem">The stable identifier or value returned by queries.</typeparam>
public sealed partial class AdaptiveGramIndex<TItem> : IDisposable
    where TItem : notnull
{
    /// <summary>The number of UTF-16 code units in each indexed gram.</summary>
    public const int IndexedGramLength = 3;

    private const int DeltaResetThreshold = 256;
    private readonly int _automaticCompactionThreshold;
    private Dictionary<TItem, string> _delta;
    private bool _clearDeltaWhenEmpty;
    private readonly IEqualityComparer<TItem> _itemEqualityComparer;
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly double _scanFallbackRatio;
    private HiddenSlots _tombstones = new();
    private int _count;
    private int _disposed;
    private Segment _main;

    /// <summary>Initializes an empty adaptive gram index.</summary>
    /// <param name="options">Compaction and query-planning options, or <see langword="null" />.</param>
    /// <param name="itemEqualityComparer">The comparer defining item identity.</param>
    public AdaptiveGramIndex(
        AdaptiveGramIndexOptions? options = null,
        IEqualityComparer<TItem>? itemEqualityComparer = null)
    {
        var resolvedOptions = options ?? AdaptiveGramIndexOptions.Default;
        if (resolvedOptions.AutomaticCompactionThreshold < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                resolvedOptions.AutomaticCompactionThreshold,
                "The automatic compaction threshold cannot be negative.");
        }

        if (!double.IsFinite(resolvedOptions.ScanFallbackRatio)
            || resolvedOptions.ScanFallbackRatio <= 0d
            || resolvedOptions.ScanFallbackRatio > 1d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                resolvedOptions.ScanFallbackRatio,
                "The scan fallback ratio must be greater than zero and at most one.");
        }

        if (resolvedOptions.BackgroundMutationLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), resolvedOptions.BackgroundMutationLimit, "Background mutation limit must be positive.");
        }

        _automaticBackground = resolvedOptions.CompactInBackground;
        _backgroundMutationLimit = resolvedOptions.BackgroundMutationLimit;
        _automaticCompactionThreshold = resolvedOptions.AutomaticCompactionThreshold;
        _scanFallbackRatio = resolvedOptions.ScanFallbackRatio;
        _itemEqualityComparer = itemEqualityComparer ?? EqualityComparer<TItem>.Default;
        _delta = new Dictionary<TItem, string>(_itemEqualityComparer);
        _main = Segment.CreateEmpty(_itemEqualityComparer);
    }

    /// <summary>Gets the configured automatic-compaction threshold.</summary>
    public int AutomaticCompactionThreshold => _automaticCompactionThreshold;

    /// <summary>Gets the number of currently visible item/string pairs.</summary>
    public int Count
    {
        get
        {
            ThrowIfDisposed();
            _lock.EnterReadLock();
            try
            {
                return _count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the comparer defining item identity.</summary>
    public IEqualityComparer<TItem> ItemEqualityComparer => _itemEqualityComparer;

    /// <summary>Gets the number of new or replacement values waiting for compaction.</summary>
    public int PendingAdditionCount
    {
        get
        {
            ThrowIfDisposed();
            _lock.EnterReadLock();
            try
            {
                return _delta.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the combined overlay-entry count used by automatic compaction.</summary>
    public int PendingMutationCount
    {
        get
        {
            ThrowIfDisposed();
            _lock.EnterReadLock();
            try
            {
                return checked(_delta.Count + _tombstones.Count);
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the number of committed items hidden by tombstones.</summary>
    public int PendingRemovalCount
    {
        get
        {
            ThrowIfDisposed();
            _lock.EnterReadLock();
            try
            {
                return _tombstones.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the configured broad-candidate scan fallback ratio.</summary>
    public double ScanFallbackRatio => _scanFallbackRatio;

    /// <summary>
    /// Returns whether at least one visible string contains the supplied substring.
    /// </summary>
    public bool AnyContaining(
        string substring,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(substring);

        _lock.EnterReadLock();
        try
        {
            return SearchVisibleCore(
                substring,
                maxResults: 1,
                results: null,
                visitor: null,
                cancellationToken) != 0;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>Removes every indexed pair and releases its references.</summary>
    public void Clear()
    {
        ThrowIfDisposed();
        _lock.EnterWriteLock();
        try
        {
            _main = Segment.CreateEmpty(_itemEqualityComparer);
            ClearDelta();
            _tombstones.Clear();
            _count = 0;
            Volatile.Write(ref _lastBackgroundError, null);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>Folds the pending overlay and tombstones into an immutable segment.</summary>
    public AdaptiveGramIndexCompactionResult Compact()
    {
        ThrowIfDisposed();
        using var writer = new WriterReservation(_lock);
        return CompactCore();
    }

    /// <summary>Counts visible strings containing the supplied substring.</summary>
    public int CountContaining(
        string substring,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(substring);

        _lock.EnterReadLock();
        try
        {
            return SearchVisibleCore(
                substring,
                int.MaxValue,
                results: null,
                visitor: null,
                cancellationToken);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>Releases locks and strong references. Repeated calls are safe.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Task? active;
        _lock.EnterWriteLock();
        try
        {
            active = _background?.Completion.Task;
            _admitting?.Next?.Completion.TrySetCanceled();
            _admitting = null;
            _main = Segment.CreateEmpty(_itemEqualityComparer);
            ClearDelta();
            _tombstones.Clear();
            _count = 0;
            Volatile.Write(ref _lastBackgroundError, null);
        }
        finally
        {
            _lock.ExitWriteLock();
        }

        if (active is not null)
        {
            // Publication needs this lock. Drain outside it, then rendezvous with
            // the worker after it has retired the completion under the lock.
            active.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            _lock.EnterWriteLock();
            _lock.ExitWriteLock();
        }

        _lock.Dispose();
    }

    /// <summary>Collects all substring matches in a new collection. Result order is unspecified.</summary>
    public TCollection FindContaining<TCollection>(string substring)
        where TCollection : class, ICollection<TItem>, new()
        => FindContaining<TCollection>(substring, int.MaxValue, default);

    /// <summary>Collects up to the indicated number of matches before any deduplication by the destination.</summary>
    public TCollection FindContaining<TCollection>(string substring, int maxResults)
        where TCollection : class, ICollection<TItem>, new()
        => FindContaining<TCollection>(substring, maxResults, default);

    /// <summary>Collects all substring matches, observing cancellation during the search.</summary>
    public TCollection FindContaining<TCollection>(string substring, CancellationToken cancellationToken)
        where TCollection : class, ICollection<TItem>, new()
        => FindContaining<TCollection>(substring, int.MaxValue, cancellationToken);

    /// <summary>Collects substring matches in a new collection of the requested type.</summary>
    /// <remarks>Order is unspecified. The limit counts matches before any deduplication by the destination.</remarks>
    public TCollection FindContaining<TCollection>(string substring, int maxResults, CancellationToken cancellationToken)
        where TCollection : class, ICollection<TItem>, new()
        => FindContaining(substring, ResultCollection<TItem>.Create<TCollection>, maxResults, cancellationToken);

    /// <summary>Collects substring matches in the collection returned by the factory.</summary>
    /// <remarks>
    /// The factory receives a capacity hint and must return a fresh, empty, writable collection.
    /// The factory and collection can run under a read lock and must not reenter this index.
    /// The limit counts matches before any deduplication by the destination.
    /// </remarks>
    public TCollection FindContaining<TCollection>(
        string substring,
        Func<int, TCollection> collectionFactory,
        int maxResults = int.MaxValue,
        CancellationToken cancellationToken = default)
        where TCollection : class, ICollection<TItem>
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(substring);
        ArgumentNullException.ThrowIfNull(collectionFactory);
        ArgumentOutOfRangeException.ThrowIfNegative(maxResults);
        if (maxResults == 0)
        {
            return ResultCollection<TItem>.GetEmpty(collectionFactory, 0);
        }

        _lock.EnterReadLock();
        try
        {
            var initialCapacity = substring.Length == IndexedGramLength && _tombstones.Count == 0
                ? 0
                : Math.Min(Math.Min(_count, maxResults), 256);
            var results = ResultCollection<TItem>.GetEmpty(collectionFactory, initialCapacity);
            SearchVisibleCore(
                substring,
                maxResults,
                results,
                visitor: null,
                cancellationToken);
            return results;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>Removes the visible string associated with an item.</summary>
    /// <returns><see langword="true" /> when an item was removed.</returns>
    public bool Remove(TItem item)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(item);

        using var writer = EnterMutation();
        try
        {
            var committed = _main.TryGetSlot(item, out var slot);
            ReserveChanges(1);
            if (committed)
            {
                _tombstones.EnsureCapacity(_main.Count);
            }

            if (!RemovePending(item) && (!committed || _tombstones.Contains(slot)))
            {
                return false;
            }

            if (committed)
            {
                _tombstones.Add(slot, _main.Count);
            }

            _count--;
            RecordChange(item);
            ScheduleIfNeeded();
        }
        finally
        {
            _lock.ExitWriteLock();
        }

        writer.CompactIfNeeded(this);
        return true;
    }

    /// <summary>Adds an item only when it is not currently visible.</summary>
    /// <returns><see langword="true" /> when the item was added.</returns>
    public bool TryAdd(TItem item, string text)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(text);

        using var writer = EnterMutation();
        try
        {
            if (ContainsVisibleCore(item))
            {
                return false;
            }

            EnsureCanAdd(1);
            ReserveChanges(1);
            _delta.Add(item, text);
            _count++;
            RecordChange(item);
            ScheduleIfNeeded();
        }
        finally
        {
            _lock.ExitWriteLock();
        }

        writer.CompactIfNeeded(this);
        return true;
    }

    /// <summary>Gets the currently visible string associated with an item.</summary>
    public bool TryGetText(TItem item, out string? text)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(item);

        _lock.EnterReadLock();
        try
        {
            if (_delta.TryGetValue(item, out text))
            {
                return true;
            }

            return _main.TryGetText(item, _tombstones, out text);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>Adds a new item or replaces the string associated with an existing item.</summary>
    /// <returns><see langword="true" /> for a new item; <see langword="false" /> for a replacement.</returns>
    public bool Upsert(TItem item, string text)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(text);

        using var writer = EnterMutation();
        bool added;
        try
        {
            ReserveChanges(1);
            added = UpsertCore(item, text);
            ScheduleIfNeeded();
        }
        finally
        {
            _lock.ExitWriteLock();
        }

        writer.CompactIfNeeded(this);
        return added;
    }

    /// <summary>Upserts a sequence atomically with respect to readers.</summary>
    /// <returns>The number of supplied entries.</returns>
    public int UpsertRange(IEnumerable<(TItem Item, string Text)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return UpsertRangeCore(entries.Select(static entry =>
            new KeyValuePair<TItem, string>(entry.Item, entry.Text)));
    }

    /// <summary>Upserts a sequence atomically with respect to readers.</summary>
    /// <returns>The number of supplied entries.</returns>
    public int UpsertRange(IEnumerable<KeyValuePair<TItem, string>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return UpsertRangeCore(entries);
    }

    /// <summary>
    /// Visits matching items under a read lock without constructing a result list.
    /// The callback must not mutate or dispose this index.
    /// </summary>
    /// <returns>The number of visited items.</returns>
    public int VisitContaining(
        string substring,
        Action<TItem> visitor,
        int maxResults = int.MaxValue,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(substring);
        ArgumentNullException.ThrowIfNull(visitor);
        ArgumentOutOfRangeException.ThrowIfNegative(maxResults);
        if (maxResults == 0)
        {
            return 0;
        }

        _lock.EnterReadLock();
        try
        {
            return SearchVisibleCore(
                substring,
                maxResults,
                results: null,
                visitor,
                cancellationToken);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private static List<KeyValuePair<TItem, string>> MaterializeEntries(
        IEnumerable<KeyValuePair<TItem, string>> entries)
    {
        var capacity = entries.TryGetNonEnumeratedCount(out var count) ? Math.Clamp(count, 0, 4096) : 0;
        var materialized = new List<KeyValuePair<TItem, string>>(capacity);
        foreach (var entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry.Key);
            ArgumentNullException.ThrowIfNull(entry.Value);
            materialized.Add(entry);
        }

        return materialized;
    }

    private AdaptiveGramIndexCompactionResult CompactCore()
    {
        if (_delta.Count == 0 && _tombstones.Count == 0)
        {
            return new AdaptiveGramIndexCompactionResult(0, 0, 0, _count);
        }

        var (replacement, result) = _main.Rebuild(_delta, _tombstones, _count);

        // The published segment and overlay are still valid for readers during
        // construction. Only the handoff invalidates the current slot numbers.
        _lock.EnterWriteLock();
        try
        {
            ResetOverlay();
            _main = replacement;
            Volatile.Write(ref _lastBackgroundError, null);
        }
        finally
        {
            _lock.ExitWriteLock();
        }

        return result;
    }

    private bool RemovePending(TItem item)
    {
        if (!_delta.Remove(item))
        {
            return false;
        }

        // A dictionary enumerator walks previously occupied slots after a
        // drain and refill. Clear them once after a large drain, keeping the
        // allocation without clearing a large buffer on every single edit.
        if (_delta.Count == DeltaResetThreshold - 1)
        {
            _clearDeltaWhenEmpty = true;
        }
        else if (_delta.Count == 0 && _clearDeltaWhenEmpty)
        {
            ClearDelta();
        }

        return true;
    }

    private void ClearDelta()
    {
        _delta.Clear();
        _clearDeltaWhenEmpty = false;
    }

    private void ResetOverlay()
    {
        // Drop a one-off bulk allocation without walking all its entries under
        // the publication lock. Ordinary writes reuse the existing allocation.
        var usual = Math.Max(_automaticCompactionThreshold, AdaptiveGramIndexOptions.DefaultAutomaticCompactionThreshold);
        if (_delta.Count > 2L * usual)
        {
            _delta = new Dictionary<TItem, string>(usual, _itemEqualityComparer);
            _clearDeltaWhenEmpty = false;
        }
        else
        {
            ClearDelta();
        }

        _tombstones.Clear();
    }

    private WriterReservation EnterMutation() => EnterMutation(1, out _);

    private WriterReservation EnterMutation(int items, out BackgroundPass? reservation)
    {
        reservation = null;
        while (true)
        {
            var writer = AcquireWriter(items);
            if (_disposed != 0)
            {
                _lock.ExitWriteLock();
                writer.Dispose();
                ThrowIfDisposed();
            }

            if (_background is not { } pass || items <= _backgroundMutationLimit - pass.Admitted)
            {
                return writer;
            }

            if (items > _backgroundMutationLimit)
            {
                pass.WaitingBatches++;
                reservation = pass;
            }

            // Never wait under the index lock or split a range into partial writes.
            _lock.ExitWriteLock();
            writer.Dispose();
            var completion = pass.Completion.Task;
            try
            {
                completion.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (completion.IsCanceled && Volatile.Read(ref _disposed) != 0)
            {
                // Only shutdown cancels a pass. A fault, even a comparer throwing
                // OperationCanceledException, must still reach a waiting writer.
                ThrowIfDisposed();
                throw;
            }

            ThrowIfDisposed();
        }
    }

    private WriterReservation AcquireWriter(int items)
    {
        // One item can contribute at most one pending value and one tombstone.
        // Keep the uncontended path to a single write lock when compaction is
        // impossible. Check the bound under the lock, before any mutation.
        if (_lock.TryEnterWriteLock(0))
        {
            if (_automaticBackground || _automaticCompactionThreshold == 0
                || _delta.Count + (long)_tombstones.Count + 2L * items < _automaticCompactionThreshold)
            {
                return default;
            }

            _lock.ExitWriteLock();
        }

        // A queued upgradeable reader waits behind a rebuild without preventing
        // other readers from searching the still-valid segment and overlay.
        var writer = new WriterReservation(_lock);
        try
        {
            _lock.EnterWriteLock();
            return writer;
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    private readonly ref struct WriterReservation
    {
        private readonly ReaderWriterLockSlim? _gate;

        public WriterReservation(ReaderWriterLockSlim gate)
        {
            _gate = gate;
            _gate.EnterUpgradeableReadLock();
        }

        public void CompactIfNeeded(AdaptiveGramIndex<TItem> index)
        {
            if (_gate is not null && !index._automaticBackground && index._automaticCompactionThreshold > 0
                && index._delta.Count + (long)index._tombstones.Count >= index._automaticCompactionThreshold)
            {
                index.CompactCore();
            }
        }

        public void Dispose() => _gate?.ExitUpgradeableReadLock();
    }

    private static void CopyInBlocks<T>(ReadOnlySpan<T> source, Span<T> destination, CancellationToken cancellationToken)
    {
        const int block = 4096;
        if (cancellationToken.CanBeCanceled)
        {
            while (source.Length > block)
            {
                cancellationToken.ThrowIfCancellationRequested();
                source[..block].CopyTo(destination);
                source = source[block..];
                destination = destination[block..];
            }
        }

        source.CopyTo(destination);
    }

    private bool ContainsVisibleCore(TItem item) =>
        _delta.ContainsKey(item)
        || (_main.TryGetSlot(item, out var slot) && !_tombstones.Contains(slot));

    private int SearchVisibleCore(
        string substring,
        int maxResults,
        ICollection<TItem>? results,
        Action<TItem>? visitor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_count == 0 || (substring.Length == 0 && results is null && visitor is null))
        {
            return Math.Min(_count, maxResults);
        }

        var matched = _main.Search(
            substring,
            _tombstones,
            _scanFallbackRatio,
            maxResults,
            results,
            visitor,
            cancellationToken);

        if (matched >= maxResults || _delta.Count == 0)
        {
            return matched;
        }

        var inspected = 0;
        foreach (var (item, text) in _delta)
        {
            if (cancellationToken.CanBeCanceled && ((inspected++ & 255) == 0 || text.Length >= 4096))
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!text.Contains(substring, StringComparison.Ordinal))
            {
                continue;
            }

            results?.Add(item);
            visitor?.Invoke(item);
            matched++;
            if (matched >= maxResults)
            {
                break;
            }
        }

        return matched;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private void EnsureCanAdd(int additions)
    {
        if (additions > int.MaxValue - _count)
        {
            throw new InvalidOperationException("The substring index cannot contain more than Int32.MaxValue items.");
        }
    }

    private void CheckBatchCapacity(List<KeyValuePair<TItem, string>> entries)
    {
        // Only a nearly full index needs a distinct-identity pass. A replacement
        // or a repeated key does not consume an additional visible slot.
        if (entries.Count <= int.MaxValue - _count)
        {
            return;
        }

        var additions = new HashSet<TItem>(_itemEqualityComparer);
        foreach (var (item, _) in entries)
        {
            if (!ContainsVisibleCore(item) && additions.Add(item))
            {
                EnsureCanAdd(additions.Count);
            }
        }
    }

    private bool UpsertCore(TItem item, string text)
    {
        var committed = _main.TryGetSlot(item, out var slot);
        var added = (!committed || _tombstones.Contains(slot)) && !_delta.ContainsKey(item);
        if (added)
        {
            EnsureCanAdd(1);
        }

        if (committed)
        {
            _tombstones.EnsureCapacity(_main.Count);
        }

        // The dictionary write can invoke a caller's comparer. Until it succeeds,
        // keep the old slot visible. Mask and journal storage are already reserved.
        _delta[item] = text;
        if (committed)
        {
            _tombstones.Add(slot, _main.Count);
        }

        RecordChange(item);
        if (added)
        {
            _count++;
        }

        return added;
    }

    private int UpsertRangeCore(IEnumerable<KeyValuePair<TItem, string>> entries)
    {
        ThrowIfDisposed();
        var materialized = MaterializeEntries(entries);
        if (materialized.Count == 0)
        {
            return 0;
        }

        using var writer = EnterRange(materialized.Count, out var reservation);
        try
        {
            CheckBatchCapacity(materialized);
            ReserveChanges(materialized.Count);
            foreach (var (item, text) in materialized)
            {
                UpsertCore(item, text);
            }

            ScheduleIfNeeded();
        }
        finally
        {
            ExitRange(reservation);
        }

        writer.CompactIfNeeded(this);
        return materialized.Count;
    }

    // Slot numbers remain stable until the next compaction. A lazily allocated bit
    // per committed row avoids hashing every item key on scans after a single edit.
    private sealed class HiddenSlots
    {
        private ulong[]? _words;

        public int Count { get; private set; }
        public int First { get; private set; } = int.MaxValue;
        public int End { get; private set; }
        public bool IsInterval => Count > 0 && End - First == Count;

        public void EnsureCapacity(int capacity) => _words ??= new ulong[(capacity + 63L) / 64L];

        public void Add(int slot, int capacity)
        {
            EnsureCapacity(capacity);
            ref var word = ref _words![slot >> 6];
            var mask = 1UL << (slot & 63);
            if ((word & mask) == 0)
            {
                word |= mask;
                First = Math.Min(First, slot);
                End = Math.Max(End, slot + 1);
                Count++;
            }
        }

        public void Clear()
        {
            _words = null;
            Count = 0;
            First = int.MaxValue;
            End = 0;
        }

        public HiddenSlots Snapshot() => new()
        {
            _words = _words?.ToArray(),
            Count = Count,
            First = First,
            End = End
        };

        public bool Contains(int slot) =>
            _words is not null && (_words[slot >> 6] & (1UL << (slot & 63))) != 0;

        public ulong Word(int index) => _words?[index] ?? 0;

        // The common prefix retains its unmasked slots in both segments.
        // Outside it we must remove the whole old tail or populate the new one.
        public IEnumerable<int> ChangedSlots(int common, int length)
        {
            var limit = Math.Min(End, common);
            for (var i = First >> 6; i <= (limit - 1) >> 6; i++)
            {
                var bits = Word(i);
                while (bits != 0)
                {
                    var slot = (i << 6) + BitOperations.TrailingZeroCount(bits);
                    if (slot >= limit)
                    {
                        break;
                    }

                    yield return slot;
                    bits &= bits - 1;
                }
            }

            for (var i = common; i < length; i++)
            {
                yield return i;
            }
        }
    }

    // Private to the builder until the entire segment is published. Convert a growing
    // list to a bitmap as soon as the bitmap would take no more space.
    private partial class Posting
    {
        public int Count { get; private set; }

        public ulong[]? Dense { get; private set; }

        public int[]? Sparse { get; private set; }

        // Builders process every slot exactly once. All grams first seen in a
        // row can share one immutable singleton until a second row contains one.
        public static void Append(ref Posting? posting, ref Posting? singleton, int slot, int wordCount)
        {
            if (posting is null)
            {
                posting = singleton ??= new Posting([slot], 1);
                return;
            }

            if (posting.Count == 1)
            {
                if (ReferenceEquals(posting, singleton))
                {
                    return;
                }

                // The array is full. Add either copies it or promotes to a bitmap.
                posting = new Posting(posting.Sparse!, 1);
            }

            posting.Add(slot, wordCount);
        }

        public void Add(int slot, int wordCount)
        {
            if (Dense is { } words)
            {
                ref var word = ref words[slot >> 6];
                var mask = 1UL << (slot & 63);
                if ((word & mask) == 0)
                {
                    word |= mask;
                    Count++;
                }

                return;
            }

            // Documents arrive in slot order. Only the last entry can be a duplicate.
            var ids = Sparse!;
            if (ids[Count - 1] == slot)
            {
                return;
            }

            if (Count + 1 >= wordCount * 2)
            {
                var bits = new ulong[wordCount];
                for (var i = 0; i < Count; i++)
                {
                    var id = ids[i];
                    bits[id >> 6] |= 1UL << (id & 63);
                }

                bits[slot >> 6] |= 1UL << (slot & 63);
                Dense = bits;
                Sparse = null;
            }
            else
            {
                if (Count == ids.Length)
                {
                    Array.Resize(ref ids, Math.Min(Count * 2, wordCount * 2));
                    Sparse = ids;
                }

                ids[Count] = slot;
            }

            Count++;
        }

        public void TrimExcess()
        {
            if (Sparse is { } ids && ids.Length > Count)
            {
                Sparse = ids.AsSpan(0, Count).ToArray();
            }
        }
    }

    // A dictionary cannot lose this hash when a segment is copied or patched.
    // Hash both halves with the runtime seed. Hashing one ulong would first
    // fold it to 32 bits and discard information before the seed is used.
    internal readonly record struct Trigram(ulong Value)
    {
        public override int GetHashCode() => HashCode.Combine((uint)(Value >> 32), unchecked((uint)Value));
    }

    private sealed partial class Segment
    {
        private readonly Dictionary<TItem, int> _itemSlots;
        private readonly TItem[] _items;
        private readonly Dictionary<Trigram, Posting> _postings;
        private readonly string[] _texts;
        private readonly long _windowCount;
        private readonly int _maxTextLength;

        private Segment(
            TItem[] items,
            string[] texts,
            Dictionary<TItem, int> itemSlots,
            Dictionary<Trigram, Posting> postings,
            long windowCount,
            int maxTextLength)
        {
            _items = items;
            _texts = texts;
            _itemSlots = itemSlots;
            _postings = postings;
            _windowCount = windowCount;
            _maxTextLength = maxTextLength;
        }

        // A build-local cache for frequent windows at any text offset. Each
        // slot holds one exact key. A collision only causes a dictionary lookup.
        private readonly ref struct BuildCache
        {
            private readonly (Trigram Key, Posting? Posting)[] _entries;
            private readonly int _mask;

            public BuildCache(int rowCount)
            {
                var length = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(rowCount, 256, 4096));
                _mask = length - 1;
                _entries = ArrayPool<(Trigram, Posting?)>.Shared.Rent(length);
                _entries.AsSpan(0, length).Clear();
            }

            public ref (Trigram Key, Posting? Posting) Slot(char first, char second, char third)
                => ref _entries[((first * 31 + second) * 31 + third) & _mask];

            public void Dispose() => ArrayPool<(Trigram, Posting?)>.Shared.Return(_entries, clearArray: true);
        }

        public static Segment Build(
            List<KeyValuePair<TItem, string>> entries,
            IEqualityComparer<TItem> itemEqualityComparer)
        {
            var items = new TItem[entries.Count];
            var texts = new string[entries.Count];
            var itemSlots = new Dictionary<TItem, int>(entries.Count, itemEqualityComparer);
            var postings = new Dictionary<Trigram, Posting>();
            using var recent = new BuildCache(entries.Count);
            var wordCount = (int)((entries.Count + 63L) / 64L);
            long windowCount = 0;
            var maxTextLength = 0;
            for (var slot = 0; slot < entries.Count; slot++)
            {
                var (item, text) = entries[slot];
                items[slot] = item;
                texts[slot] = text;
                itemSlots.Add(item, slot);

                maxTextLength = Math.Max(maxTextLength, text.Length);
                windowCount += Windows(text);
                var textSpan = text.AsSpan();
                Posting? singleton = null;
                for (var offset = 0; offset <= textSpan.Length - IndexedGramLength; offset++)
                {
                    var gram = new Trigram(PackTrigram(textSpan, offset));
                    // Cache only detached postings. Singletons can still split.
                    ref var entry = ref recent.Slot(textSpan[offset], textSpan[offset + 1], textSpan[offset + 2]);
                    if (entry.Key == gram && entry.Posting is { } hit)
                    {
                        hit.Add(slot, wordCount);
                        continue;
                    }

                    ref var posting = ref CollectionsMarshal.GetValueRefOrAddDefault(postings, gram, out _);
                    Posting.Append(ref posting, ref singleton, slot, wordCount);
                    if (posting is { Count: > 1 })
                    {
                        entry = (gram, posting);
                    }
                }
            }

            postings.TrimExcess();
            foreach (var posting in postings.Values)
            {
                posting.TrimExcess();
            }

            return new Segment(items, texts, itemSlots, postings, windowCount, maxTextLength);
        }

        public static Segment CreateEmpty(IEqualityComparer<TItem> itemEqualityComparer) =>
            new(
                [],
                [],
                new Dictionary<TItem, int>(itemEqualityComparer),
                new Dictionary<Trigram, Posting>(),
                0,
                0);

        public int Count => _items.Length;

        public bool TryGetSlot(TItem item, out int slot) => _itemSlots.TryGetValue(item, out slot);

        public void CopyVisibleTo(
            List<KeyValuePair<TItem, string>> destination,
            HiddenSlots tombstones)
        {
            for (var slot = 0; slot < _items.Length; slot++)
            {
                if (!tombstones.Contains(slot))
                {
                    destination.Add(new KeyValuePair<TItem, string>(_items[slot], _texts[slot]));
                }
            }
        }

        public int Search(
            string substring,
            HiddenSlots tombstones,
            double scanFallbackRatio,
            int maxResults,
            ICollection<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            // Only skip the immutable segment. A new or replaced pending row may be longer.
            if (_texts.Length == 0 || maxResults == 0 || substring.Length > _maxTextLength)
            {
                return 0;
            }

            if (substring.Length < IndexedGramLength)
            {
                return Scan(
                    substring,
                    tombstones,
                    maxResults,
                    results,
                    visitor,
                    cancellationToken);
            }

            // A trigram preserves all three UTF-16 units. Its posting contains
            // each committed row once. Longer literals still require ordinal verification.
            if (substring.Length == IndexedGramLength)
            {
                return _postings.TryGetValue(new Trigram(PackTrigram(substring, 0)), out var exact)
                    ? SearchTrigram(exact, tombstones, maxResults, results, visitor, cancellationToken)
                    : 0;
            }

            return SearchLonger(substring, tombstones, scanFallbackRatio, maxResults, results, visitor, cancellationToken);
        }

        // The planner needs at most 64 numeric keys and 64 GC-tracked references,
        // regardless of input length. Candidate storage still depends on the index.
        private const int SampleLimit = 64;

        [InlineArray(SampleLimit)]
        private struct QueryPostings
        {
            private Posting _element0;
        }

        private int SearchLonger(
            string substring,
            HiddenSlots tombstones,
            double scanFallbackRatio,
            int maxResults,
            ICollection<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            Span<ulong> grams = stackalloc ulong[Math.Min(Windows(substring), SampleLimit)];
            var distinctCount = GetDistinctGrams(substring, grams, cancellationToken);
            QueryPostings buffer = default;
            Span<Posting> postings = buffer[..distinctCount];
            var shortestIndex = 0;
            for (var index = 0; index < distinctCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_postings.TryGetValue(new Trigram(grams[index]), out var posting))
                {
                    return 0;
                }

                postings[index] = posting;
                if (index == 0 || posting.Count < postings[shortestIndex].Count)
                {
                    shortestIndex = index;
                }
            }

            // A longer literal may have only one distinct gram. It still requires
            // verification against the original string, even in a count-only query.
            if (postings[shortestIndex].Sparse is not null)
            {
                return SearchSparse(substring, postings, shortestIndex, scanFallbackRatio, tombstones,
                    maxResults, results, visitor, cancellationToken);
            }

            if (maxResults == 1 && TryFirstDenseMatch(
                substring, postings, shortestIndex, tombstones, results, visitor, cancellationToken))
            {
                return 1;
            }

            return SearchDense(substring, postings, shortestIndex, scanFallbackRatio, tombstones,
                maxResults, results, visitor, cancellationToken);
        }

        public bool TryGetText(TItem item, HiddenSlots tombstones, out string? text)
        {
            if (_itemSlots.TryGetValue(item, out var slot) && !tombstones.Contains(slot))
            {
                text = _texts[slot];
                return true;
            }

            text = null;
            return false;
        }

        private int SearchTrigram(
            Posting posting,
            HiddenSlots tombstones,
            int limit,
            ICollection<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            var countOnly = results is null && visitor is null;
            if (tombstones.Count == 0)
            {
                var size = Math.Min(posting.Count, limit);
                if (countOnly)
                {
                    return size;
                }

                ResultCollection<TItem>.EnsureCapacity(results, size);
            }

            // A bounded count can finish from the worst possible overlap.
            // For a contiguous mask, binary search each sparse run. For a
            // bitmap, visit only the words that can contain hidden matches.
            if (countOnly)
            {
                if (posting.Count - tombstones.Count >= limit)
                    return limit;

                if (posting.Dense is { } bitmap)
                {
                    var visible = posting.Count;
                    for (var i = tombstones.First >> 6; i <= (tombstones.End - 1) >> 6; i++)
                    {
                        if ((i & 63) == 0)
                            cancellationToken.ThrowIfCancellationRequested();

                        visible -= BitOperations.PopCount(bitmap[i] & tombstones.Word(i));
                    }

                    return Math.Min(visible, limit);
                }

                if (tombstones.IsInterval)
                {
                    var hidden = posting.CountSparseInterval(tombstones.First, tombstones.End);
                    return Math.Min(posting.Count - hidden, limit);
                }
            }

            var matched = 0;
            if (posting.Dense is { } words)
            {
                for (var i = 0; i < words.Length; i++)
                {
                    if ((i & 63) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    var word = words[i] & ~tombstones.Word(i);
                    while (word != 0)
                    {
                        var slot = (i << 6) + BitOperations.TrailingZeroCount(word);
                        results?.Add(_items[slot]);
                        visitor?.Invoke(_items[slot]);
                        if (++matched == limit)
                        {
                            return matched;
                        }

                        word &= word - 1;
                    }
                }
            }
            else
            {
                for (var i = 0; i < posting.Count;)
                {
                    foreach (var slot in posting.SparseRun(i))
                    {
                        if ((i++ & 255) == 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        if (!tombstones.Contains(slot))
                        {
                            results?.Add(_items[slot]);
                            visitor?.Invoke(_items[slot]);
                            if (++matched == limit)
                            {
                                return matched;
                            }
                        }
                    }
                }
            }

            return matched;
        }

        private static int CompactDistinct(Span<ulong> sorted)
        {
            if (sorted.IsEmpty)
            {
                return 0;
            }

            var distinctCount = 1;
            for (var index = 1; index < sorted.Length; index++)
            {
                if (sorted[index] != sorted[distinctCount - 1])
                {
                    sorted[distinctCount++] = sorted[index];
                }
            }

            return distinctCount;
        }

        private static int FilterDenseInPlace(
            int[] candidates,
            int candidateCount,
            ulong[] dense,
            CancellationToken cancellationToken)
        {
            var writeIndex = 0;
            for (var readIndex = 0; readIndex < candidateCount; readIndex++)
            {
                if ((readIndex & 1023) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var documentId = candidates[readIndex];
                if ((dense[documentId >> 6] & (1UL << (documentId & 63))) != 0)
                {
                    candidates[writeIndex++] = documentId;
                }
            }

            return writeIndex;
        }

        private static int GetDistinctGrams(string substring, Span<ulong> grams, CancellationToken cancellationToken)
        {
            var windows = Windows(substring);
            if (windows <= SampleLimit)
            {
                for (var offset = 0; offset < grams.Length; offset++)
                {
                    grams[offset] = PackTrigram(substring, offset);
                }
            }
            else
            {
                // Every match contains every sampled window. Include both ends
                // and widen before multiplying so the last offset stays in range.
                for (var index = 0; index < SampleLimit; index++)
                {
                    var offset = (int)((long)index * (windows - 1) / (SampleLimit - 1));
                    grams[index] = PackTrigram(substring, offset);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (grams.Length == 2)
            {
                return grams[0] == grams[1] ? 1 : 2;
            }

            if (grams.Length == 3)
            {
                if (grams[0] == grams[1])
                {
                    grams[1] = grams[2];
                    return grams[0] == grams[1] ? 1 : 2;
                }

                return grams[2] == grams[0] || grams[2] == grams[1] ? 2 : 3;
            }

            grams.Sort();
            return CompactDistinct(grams);
        }

        private static int IntersectSortedInPlace(
            int[] candidates,
            int candidateCount,
            Posting posting,
            CancellationToken cancellationToken)
        {
            var read = 0;
            var written = 0;
            for (var offset = 0; offset < posting.Count && read < candidateCount;)
            {
                var run = posting.SparseRun(offset);
                offset += run.Length;
                if (run[^1] < candidates[read])
                    continue;
                if (run[0] > candidates[candidateCount - 1])
                    break;

                // Related grams often have identical runs. Keep the whole run
                // with one vectorized comparison instead of merging individual IDs.
                if (run.Length <= candidateCount - read
                    && (!cancellationToken.CanBeCanceled || run.Length <= 4096)
                    && candidates.AsSpan(read, run.Length).SequenceEqual(run))
                {
                    if (written != read)
                        run.CopyTo(candidates.AsSpan(written));

                    read += run.Length;
                    written += run.Length;
                    continue;
                }

                var pos = 0;
                if (run.Length > 16L * (candidateCount - read))
                {
                    // A short sorted list can skip most of a much longer run.
                    // Leave later candidates for the next run of a shared posting.
                    while (read < candidateCount && candidates[read] <= run[^1])
                    {
                        if ((read & 255) == 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        var candidate = candidates[read++];
                        var step = 1;
                        while (step < run.Length - pos && run[pos + step] < candidate)
                        {
                            pos += step;
                            step *= 2;
                        }

                        var window = run.Slice(pos, Math.Min(step + 1, run.Length - pos));
                        var index = window.BinarySearch(candidate);
                        if (index >= 0)
                        {
                            candidates[written++] = candidate;
                            pos += index + 1;
                        }
                        else
                        {
                            pos += ~index;
                        }
                    }

                    continue;
                }

                while (read < candidateCount && pos < run.Length)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var readEnd = cancellationToken.CanBeCanceled ? Math.Min(read + 1024, candidateCount) : candidateCount;
                    var runEnd = cancellationToken.CanBeCanceled ? Math.Min(pos + 1024, run.Length) : run.Length;
                    while (read < readEnd && pos < runEnd)
                    {
                        var candidate = candidates[read];
                        var posted = run[pos];
                        if (candidate == posted)
                        {
                            candidates[written++] = candidate;
                            read++;
                            pos++;
                        }
                        else if (candidate < posted)
                        {
                            read++;
                        }
                        else
                        {
                            pos++;
                        }
                    }
                }
            }

            return written;
        }

        // Every UTF-16 code unit occupies a distinct 16-bit field.
        private static ulong PackTrigram(ReadOnlySpan<char> value, int offset) =>
            ((ulong)value[offset] << 40)
            | ((ulong)value[offset + 1] << 16)
            | value[offset + 2];

        private bool EmitIfMatched(
            int slot,
            string substring,
            HiddenSlots tombstones,
            ICollection<TItem>? results,
            Action<TItem>? visitor)
        {
            if (tombstones.Contains(slot)
                || !_texts[slot].Contains(substring, StringComparison.Ordinal))
            {
                return false;
            }

            results?.Add(_items[slot]);
            visitor?.Invoke(_items[slot]);
            return true;
        }

        private int Scan(
            string substring,
            HiddenSlots tombstones,
            int maxResults,
            ICollection<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            if (results is null && visitor is null && maxResults == int.MaxValue)
            {
                return CountScan(substring, tombstones, cancellationToken);
            }

            var matched = 0;
            for (var slot = 0; slot < _texts.Length; slot++)
            {
                if (cancellationToken.CanBeCanceled && ((slot & 255) == 0 || _texts[slot].Length >= 4096))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (EmitIfMatched(slot, substring, tombstones, results, visitor)
                    && ++matched >= maxResults)
                {
                    break;
                }
            }

            return matched;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private int CountScan(
            string substring,
            HiddenSlots tombstones,
            CancellationToken cancellationToken)
        {
            var matched = 0;
            if (tombstones.Count == 0 && !cancellationToken.CanBeCanceled)
            {
                for (var slot = 0; slot < _texts.Length; slot++)
                {
                    if (substring.Length == 1
                        ? _texts[slot].Contains(substring[0], StringComparison.Ordinal)
                        : _texts[slot].Contains(substring, StringComparison.Ordinal))
                    {
                        matched++;
                    }
                }

                return matched;
            }

            for (var slot = 0; slot < _texts.Length; slot++)
            {
                if (cancellationToken.CanBeCanceled && ((slot & 255) == 0 || _texts[slot].Length >= 4096))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (!tombstones.Contains(slot)
                    && _texts[slot].Contains(substring, StringComparison.Ordinal))
                {
                    matched++;
                }
            }

            return matched;
        }

        // Check a bounded prefix of the intersection for a one-result query.
        // A failed probe emits nothing, so the normal search can start at zero.
        private bool TryFirstDenseMatch(
            string substring,
            ReadOnlySpan<Posting> postings,
            int shortestIndex,
            HiddenSlots tombstones,
            ICollection<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            const int wordLimit = 4;
            const int verificationLimit = 4;
            var words = postings[shortestIndex].Dense!;
            var verified = 0;
            for (var i = 0; i < Math.Min(wordLimit, words.Length); i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var candidates = words[i] & ~tombstones.Word(i);
                for (var p = 0; p < postings.Length && candidates != 0; p++)
                {
                    if (p != shortestIndex && postings[p].Count != _texts.Length)
                    {
                        candidates &= postings[p].Dense![i];
                    }
                }

                while (candidates != 0)
                {
                    var slot = (i << 6) + BitOperations.TrailingZeroCount(candidates);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (slot < _texts.Length && EmitIfMatched(slot, substring, tombstones, results, visitor))
                    {
                        return true;
                    }

                    if (++verified == verificationLimit)
                    {
                        return false;
                    }

                    candidates &= candidates - 1;
                }
            }

            return false;
        }

        private int SearchDense(
            string substring,
            Span<Posting> postings,
            int shortestIndex,
            double scanFallbackRatio,
            HiddenSlots tombstones,
            int maxResults,
            ICollection<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            var shortest = postings[shortestIndex];
            var wordCount = shortest.Dense!.Length;
            var candidateWords = ArrayPool<ulong>.Shared.Rent(wordCount);
            try
            {
                CopyInBlocks<ulong>(shortest.Dense, candidateWords, cancellationToken);
                for (var postingIndex = 0; postingIndex < postings.Length; postingIndex++)
                {
                    if (postingIndex == shortestIndex || postings[postingIndex].Count == _texts.Length)
                    {
                        continue;
                    }

                    var dense = postings[postingIndex].Dense!;
                    ulong any = 0;
                    for (var start = 0; start < wordCount; start += 1024)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var end = Math.Min(start + 1024, wordCount);
                        for (var wordIndex = start; wordIndex < end; wordIndex++)
                        {
                            any |= candidateWords[wordIndex] &= dense[wordIndex];
                        }
                    }

                    if (any == 0)
                    {
                        return 0;
                    }
                }

                if (shortest.Count >= _texts.Length * scanFallbackRatio)
                {
                    var candidateCount = 0;
                    for (var wordIndex = 0; wordIndex < wordCount; wordIndex++)
                    {
                        if ((wordIndex & 1023) == 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        candidateCount += BitOperations.PopCount(candidateWords[wordIndex]);
                    }

                    if (candidateCount >= _texts.Length * scanFallbackRatio)
                    {
                        return Scan(
                            substring,
                            tombstones,
                            maxResults,
                            results,
                            visitor,
                            cancellationToken);
                    }
                }

                var matched = 0;
                for (var wordIndex = 0; wordIndex < wordCount; wordIndex++)
                {
                    if ((wordIndex & 63) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    var word = candidateWords[wordIndex];
                    while (word != 0)
                    {
                        var bit = BitOperations.TrailingZeroCount(word);
                        var slot = (wordIndex << 6) + bit;
                        if (cancellationToken.CanBeCanceled && slot < _texts.Length && _texts[slot].Length >= 4096)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        if (slot < _texts.Length
                            && EmitIfMatched(slot, substring, tombstones, results, visitor)
                            && ++matched >= maxResults)
                        {
                            return matched;
                        }

                        word &= word - 1;
                    }
                }

                return matched;
            }
            finally
            {
                ArrayPool<ulong>.Shared.Return(candidateWords);
            }
        }

        private int SearchSparse(
            string substring,
            Span<Posting> postings,
            int shortestIndex,
            double scanFallbackRatio,
            HiddenSlots tombstones,
            int maxResults,
            ICollection<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            var shortest = postings[shortestIndex];
            var candidates = ArrayPool<int>.Shared.Rent(shortest.Count);
            try
            {
                shortest.CopySparse(candidates, cancellationToken);
                var candidateCount = shortest.Count;
                const int verifyDirectly = 8;
                const int smallCandidateSet = 48;
                const int sparseWorkRatio = 8;

                // Intersect the two rarest grams first. This avoids scanning
                // large postings for rows that a second rare gram rules out.
                if (candidateCount > verifyDirectly && postings.Length > 2)
                {
                    var first = shortestIndex == 0 ? 1 : 0;
                    var other = first;
                    for (var i = first + 1; i < postings.Length; i++)
                    {
                        if (i != shortestIndex && postings[i].Count < postings[other].Count)
                            other = i;
                    }

                    (postings[first], postings[other]) = (postings[other], postings[first]);
                }

                // Verify a short candidate list directly. A bitmap test is cheap,
                // but merging a much longer sparse posting can cost more than
                // verifying the few remaining strings.
                for (var postingIndex = 0;
                     postingIndex < postings.Length && candidateCount > verifyDirectly;
                     postingIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var posting = postings[postingIndex];
                    if (postingIndex == shortestIndex || posting.Count == _texts.Length)
                    {
                        continue;
                    }

                    if (posting.Dense is { } bitmap)
                    {
                        candidateCount = FilterDenseInPlace(candidates, candidateCount, bitmap, cancellationToken);
                    }
                    else if (candidateCount > smallCandidateSet || posting.Count <= sparseWorkRatio * candidateCount)
                    {
                        candidateCount = IntersectSortedInPlace(candidates, candidateCount, posting, cancellationToken);
                    }
                }

                if (candidateCount >= _texts.Length * scanFallbackRatio)
                {
                    return Scan(
                        substring,
                        tombstones,
                        maxResults,
                        results,
                        visitor,
                        cancellationToken);
                }

                var matched = 0;
                for (var index = 0; index < candidateCount; index++)
                {
                    if (cancellationToken.CanBeCanceled && ((index & 255) == 0 || _texts[candidates[index]].Length >= 4096))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    if (EmitIfMatched(
                            candidates[index],
                            substring,
                            tombstones,
                            results,
                            visitor)
                        && ++matched >= maxResults)
                    {
                        break;
                    }
                }

                return matched;
            }
            finally
            {
                ArrayPool<int>.Shared.Return(candidates);
            }
        }
    }
}
