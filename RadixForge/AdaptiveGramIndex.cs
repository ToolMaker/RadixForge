using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;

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

    private readonly int _automaticCompactionThreshold;
    private Dictionary<TItem, string> _delta;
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
                return _delta.Count + _tombstones.Count;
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
            _delta.Clear();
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
            _main = Segment.CreateEmpty(_itemEqualityComparer);
            _delta.Clear();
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

    /// <summary>Returns a snapshot of items whose strings contain the substring.</summary>
    /// <remarks>Result order is unspecified.</remarks>
    public IReadOnlyList<TItem> FindContaining(
        string substring,
        int maxResults = int.MaxValue,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(substring);
        ArgumentOutOfRangeException.ThrowIfNegative(maxResults);
        if (maxResults == 0)
        {
            return Array.Empty<TItem>();
        }

        _lock.EnterReadLock();
        try
        {
            var initialCapacity = substring.Length == IndexedGramLength && _tombstones.Count == 0
                ? 0
                : Math.Min(Math.Min(_count, maxResults), 256);
            var results = new List<TItem>(initialCapacity);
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
            if (!_delta.Remove(item) && (!committed || _tombstones.Contains(slot)))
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
        var materialized = new List<KeyValuePair<TItem, string>>();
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

    private void ResetOverlay()
    {
        // Drop a one-off bulk allocation without walking all its entries under
        // the publication lock. Ordinary writes reuse the existing allocation.
        var usual = Math.Max(_automaticCompactionThreshold, AdaptiveGramIndexOptions.DefaultAutomaticCompactionThreshold);
        if (_delta.Count > 2L * usual)
        {
            _delta = new Dictionary<TItem, string>(usual, _itemEqualityComparer);
        }
        else
        {
            _delta.Clear();
        }

        _tombstones.Clear();
    }

    private WriterReservation EnterMutation(int items = 1)
    {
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

            // Never block a publishing worker, nor split a range into partial writes.
            _lock.ExitWriteLock();
            writer.Dispose();
            pass.Completion.Task.GetAwaiter().GetResult();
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

    private bool ContainsVisibleCore(TItem item) =>
        _delta.ContainsKey(item)
        || (_main.TryGetSlot(item, out var slot) && !_tombstones.Contains(slot));

    private int SearchVisibleCore(
        string substring,
        int maxResults,
        List<TItem>? results,
        Action<TItem>? visitor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (substring.Length == 0 && results is null && visitor is null)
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

        if (matched >= maxResults)
        {
            return matched;
        }

        var inspected = 0;
        foreach (var (item, text) in _delta)
        {
            if ((inspected++ & 255) == 0)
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

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed != 0, this);

    private bool UpsertCore(TItem item, string text)
    {
        var committed = _main.TryGetSlot(item, out var slot);
        var added = (!committed || _tombstones.Contains(slot)) && !_delta.ContainsKey(item);
        if (committed)
        {
            _tombstones.Add(slot, _main.Count);
        }

        _delta[item] = text;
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

        using var writer = EnterMutation(materialized.Count);
        try
        {
            foreach (var (item, text) in materialized)
            {
                UpsertCore(item, text);
            }

            ScheduleIfNeeded();
        }
        finally
        {
            _lock.ExitWriteLock();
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

        public void Add(int slot, int capacity)
        {
            _words ??= new ulong[(capacity + 63L) / 64L];
            ref var word = ref _words[slot >> 6];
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
            var ids = Sparse;
            if (ids is null)
            {
                Sparse = [slot];
                Count = 1;
                return;
            }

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

    private sealed partial class Segment
    {
        private readonly Dictionary<TItem, int> _itemSlots;
        private readonly TItem[] _items;
        private readonly Dictionary<ulong, Posting> _postings;
        private readonly string[] _texts;
        private readonly long _windowCount;

        private Segment(
            TItem[] items,
            string[] texts,
            Dictionary<TItem, int> itemSlots,
            Dictionary<ulong, Posting> postings,
            long windowCount)
        {
            _items = items;
            _texts = texts;
            _itemSlots = itemSlots;
            _postings = postings;
            _windowCount = windowCount;
        }

        public static Segment Build(
            List<KeyValuePair<TItem, string>> entries,
            IEqualityComparer<TItem> itemEqualityComparer)
        {
            var items = new TItem[entries.Count];
            var texts = new string[entries.Count];
            var itemSlots = new Dictionary<TItem, int>(entries.Count, itemEqualityComparer);
            var postings = new Dictionary<ulong, Posting>();
            var wordCount = (int)((entries.Count + 63L) / 64L);
            long windowCount = 0;
            for (var slot = 0; slot < entries.Count; slot++)
            {
                var (item, text) = entries[slot];
                items[slot] = item;
                texts[slot] = text;
                itemSlots.Add(item, slot);

                windowCount += Windows(text);
                var textSpan = text.AsSpan();
                for (var offset = 0; offset <= textSpan.Length - IndexedGramLength; offset++)
                {
                    var gram = PackTrigram(textSpan, offset);
                    if (!postings.TryGetValue(gram, out var posting))
                    {
                        posting = new Posting();
                        postings.Add(gram, posting);
                    }

                    posting.Add(slot, wordCount);
                }
            }

            postings.TrimExcess();
            foreach (var posting in postings.Values)
            {
                posting.TrimExcess();
            }

            return new Segment(items, texts, itemSlots, postings, windowCount);
        }

        public static Segment CreateEmpty(IEqualityComparer<TItem> itemEqualityComparer) =>
            new(
                [],
                [],
                new Dictionary<TItem, int>(itemEqualityComparer),
                [],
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
            List<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            if (_texts.Length == 0 || maxResults == 0)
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
                return _postings.TryGetValue(PackTrigram(substring, 0), out var exact)
                    ? SearchTrigram(exact, tombstones, maxResults, results, visitor, cancellationToken)
                    : 0;
            }

            var grams = GetDistinctGrams(substring, out var distinctCount);
            var postings = ArrayPool<Posting>.Shared.Rent(distinctCount);
            try
            {
                var shortestIndex = 0;
                for (var index = 0; index < distinctCount; index++)
                {
                    if (!_postings.TryGetValue(grams[index], out var posting))
                    {
                        return 0;
                    }

                    postings[index] = posting;
                    if (index == 0 || posting.Count < postings[shortestIndex].Count)
                    {
                        shortestIndex = index;
                    }
                }

                var shortest = postings[shortestIndex];
                return shortest.Sparse is not null
                    ? SearchSparse(
                        substring,
                        postings,
                        distinctCount,
                        shortestIndex,
                        scanFallbackRatio,
                        tombstones,
                        maxResults,
                        results,
                        visitor,
                        cancellationToken)
                    : SearchDense(
                        substring,
                        postings,
                        distinctCount,
                        shortestIndex,
                        scanFallbackRatio,
                        tombstones,
                        maxResults,
                        results,
                        visitor,
                        cancellationToken);
            }
            finally
            {
                Array.Clear(postings, 0, distinctCount);
                ArrayPool<Posting>.Shared.Return(postings);
                ArrayPool<ulong>.Shared.Return(grams);
            }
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
            List<TItem>? results,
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

                results?.EnsureCapacity(size);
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
            ulong[] dense)
        {
            var writeIndex = 0;
            for (var readIndex = 0; readIndex < candidateCount; readIndex++)
            {
                var documentId = candidates[readIndex];
                if ((dense[documentId >> 6] & (1UL << (documentId & 63))) != 0)
                {
                    candidates[writeIndex++] = documentId;
                }
            }

            return writeIndex;
        }

        private static ulong[] GetDistinctGrams(string substring, out int distinctCount)
        {
            var gramCount = substring.Length - (IndexedGramLength - 1);
            var grams = ArrayPool<ulong>.Shared.Rent(gramCount);
            var gramSpan = grams.AsSpan(0, gramCount);
            for (var offset = 0; offset < gramCount; offset++)
            {
                gramSpan[offset] = PackTrigram(substring, offset);
            }

            gramSpan.Sort();
            distinctCount = CompactDistinct(gramSpan);
            return grams;
        }

        private static int IntersectSortedInPlace(
            int[] candidates,
            int candidateCount,
            Posting posting)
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
                if (run.Length <= candidateCount - read && candidates.AsSpan(read, run.Length).SequenceEqual(run))
                {
                    if (written != read)
                        run.CopyTo(candidates.AsSpan(written));

                    read += run.Length;
                    written += run.Length;
                    continue;
                }

                var pos = 0;
                while (read < candidateCount && pos < run.Length)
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

            return written;
        }

        // Keep the three low bytes separate when UInt64 folds its halves for dictionary lookup.
        // Every UTF-16 code unit still occupies a distinct 16-bit field.
        private static ulong PackTrigram(ReadOnlySpan<char> value, int offset) =>
            ((ulong)value[offset] << 40)
            | ((ulong)value[offset + 1] << 16)
            | value[offset + 2];

        private bool EmitIfMatched(
            int slot,
            string substring,
            HiddenSlots tombstones,
            List<TItem>? results,
            Action<TItem>? visitor)
        {
            var item = _items[slot];
            if (tombstones.Contains(slot)
                || !_texts[slot].Contains(substring, StringComparison.Ordinal))
            {
                return false;
            }

            results?.Add(item);
            visitor?.Invoke(item);
            return true;
        }

        private int Scan(
            string substring,
            HiddenSlots tombstones,
            int maxResults,
            List<TItem>? results,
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
                if ((slot & 255) == 0)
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
                    if (_texts[slot].Contains(substring, StringComparison.Ordinal))
                    {
                        matched++;
                    }
                }

                return matched;
            }

            for (var slot = 0; slot < _texts.Length; slot++)
            {
                if ((slot & 255) == 0)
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

        private int SearchDense(
            string substring,
            Posting[] postings,
            int postingCount,
            int shortestIndex,
            double scanFallbackRatio,
            HiddenSlots tombstones,
            int maxResults,
            List<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            var shortest = postings[shortestIndex];
            var wordCount = shortest.Dense!.Length;
            var candidateWords = ArrayPool<ulong>.Shared.Rent(wordCount);
            try
            {
                shortest.Dense.CopyTo(candidateWords, 0);
                for (var postingIndex = 0; postingIndex < postingCount; postingIndex++)
                {
                    if (postingIndex == shortestIndex || postings[postingIndex].Count == _texts.Length)
                    {
                        continue;
                    }

                    var dense = postings[postingIndex].Dense!;
                    for (var wordIndex = 0; wordIndex < wordCount; wordIndex++)
                    {
                        candidateWords[wordIndex] &= dense[wordIndex];
                    }
                }

                if (shortest.Count >= _texts.Length * scanFallbackRatio)
                {
                    var candidateCount = 0;
                    for (var wordIndex = 0; wordIndex < wordCount; wordIndex++)
                    {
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
            Posting[] postings,
            int postingCount,
            int shortestIndex,
            double scanFallbackRatio,
            HiddenSlots tombstones,
            int maxResults,
            List<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            var shortest = postings[shortestIndex];
            var candidates = ArrayPool<int>.Shared.Rent(shortest.Count);
            try
            {
                shortest.CopySparse(candidates);
                var candidateCount = shortest.Count;
                const int verifyDirectly = 8;
                const int smallCandidateSet = 48;
                const int sparseWorkRatio = 8;

                // Intersect the two rarest grams first. This avoids scanning
                // large postings for rows that a second rare gram rules out.
                if (candidateCount > verifyDirectly && postingCount > 2)
                {
                    var first = shortestIndex == 0 ? 1 : 0;
                    var other = first;
                    for (var i = first + 1; i < postingCount; i++)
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
                     postingIndex < postingCount && candidateCount > verifyDirectly;
                     postingIndex++)
                {
                    var posting = postings[postingIndex];
                    if (postingIndex == shortestIndex || posting.Count == _texts.Length)
                    {
                        continue;
                    }

                    if (posting.Dense is { } bitmap)
                    {
                        candidateCount = FilterDenseInPlace(candidates, candidateCount, bitmap);
                    }
                    else if (candidateCount > smallCandidateSet || posting.Count <= sparseWorkRatio * candidateCount)
                    {
                        candidateCount = IntersectSortedInPlace(candidates, candidateCount, posting);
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
                    if ((index & 255) == 0)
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
