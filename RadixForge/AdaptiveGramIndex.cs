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
/// semantics. Trigram postings only select candidates; every candidate is verified
/// with the runtime string implementation, so collisions and overlapping grams
/// cannot produce false results.
///
/// Committed data is immutable. Mutations are held in a small scanned overlay with
/// tombstones until automatic or explicit compaction builds a replacement segment.
/// The index stores strong references to both items and strings.
/// </remarks>
/// <typeparam name="TItem">The stable identifier or value returned by queries.</typeparam>
public sealed class AdaptiveGramIndex<TItem> : IDisposable
    where TItem : notnull
{
    /// <summary>The number of UTF-16 code units in each indexed gram.</summary>
    public const int IndexedGramLength = 3;

    private readonly int _automaticCompactionThreshold;
    private readonly Dictionary<TItem, string> _delta;
    private readonly IEqualityComparer<TItem> _itemEqualityComparer;
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly double _scanFallbackRatio;
    private readonly HashSet<TItem> _tombstones;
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

        _automaticCompactionThreshold = resolvedOptions.AutomaticCompactionThreshold;
        _scanFallbackRatio = resolvedOptions.ScanFallbackRatio;
        _itemEqualityComparer = itemEqualityComparer ?? EqualityComparer<TItem>.Default;
        _delta = new Dictionary<TItem, string>(_itemEqualityComparer);
        _tombstones = new HashSet<TItem>(_itemEqualityComparer);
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

        _lock.EnterWriteLock();
        try
        {
            _main = Segment.CreateEmpty(_itemEqualityComparer);
            _delta.Clear();
            _tombstones.Clear();
            _count = 0;
        }
        finally
        {
            _lock.ExitWriteLock();
            _lock.Dispose();
        }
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
            var initialCapacity = Math.Min(Math.Min(_count, maxResults), 256);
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

        _lock.EnterWriteLock();
        try
        {
            if (!ContainsVisibleCore(item))
            {
                return false;
            }

            _delta.Remove(item);
            if (_main.ContainsItem(item))
            {
                _tombstones.Add(item);
            }

            _count--;
            CompactIfNeeded();
            return true;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>Adds an item only when it is not currently visible.</summary>
    /// <returns><see langword="true" /> when the item was added.</returns>
    public bool TryAdd(TItem item, string text)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(text);

        _lock.EnterWriteLock();
        try
        {
            if (ContainsVisibleCore(item))
            {
                return false;
            }

            _delta.Add(item, text);
            _count++;
            CompactIfNeeded();
            return true;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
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

            if (_tombstones.Contains(item))
            {
                text = null;
                return false;
            }

            return _main.TryGetText(item, out text);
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

        _lock.EnterWriteLock();
        try
        {
            var added = UpsertCore(item, text);
            CompactIfNeeded();
            return added;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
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

        var addedCount = 0;
        var updatedCount = 0;
        foreach (var item in _delta.Keys)
        {
            if (_main.ContainsItem(item))
            {
                updatedCount++;
            }
            else
            {
                addedCount++;
            }
        }

        var removedCount = 0;
        foreach (var item in _tombstones)
        {
            if (!_delta.ContainsKey(item))
            {
                removedCount++;
            }
        }

        var visible = new List<KeyValuePair<TItem, string>>(_count);
        _main.CopyVisibleTo(visible, _tombstones);
        visible.AddRange(_delta);
        var replacement = Segment.Build(visible, _itemEqualityComparer);

        _main = replacement;
        _delta.Clear();
        _tombstones.Clear();
        return new AdaptiveGramIndexCompactionResult(
            addedCount,
            updatedCount,
            removedCount,
            _count);
    }

    private void CompactIfNeeded()
    {
        if (_automaticCompactionThreshold > 0
            && _delta.Count + _tombstones.Count >= _automaticCompactionThreshold)
        {
            CompactCore();
        }
    }

    private bool ContainsVisibleCore(TItem item) =>
        _delta.ContainsKey(item)
        || (!_tombstones.Contains(item) && _main.ContainsItem(item));

    private int SearchVisibleCore(
        string substring,
        int maxResults,
        List<TItem>? results,
        Action<TItem>? visitor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
        var added = !ContainsVisibleCore(item);
        if (_main.ContainsItem(item))
        {
            _tombstones.Add(item);
        }

        _delta[item] = text;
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

        _lock.EnterWriteLock();
        try
        {
            foreach (var (item, text) in materialized)
            {
                UpsertCore(item, text);
            }

            CompactIfNeeded();
            return materialized.Count;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private sealed class Posting
    {
        public required int Count { get; init; }

        public ulong[]? Dense { get; init; }

        public int[]? Sparse { get; init; }
    }

    private sealed class Segment
    {
        private readonly Dictionary<TItem, int> _itemSlots;
        private readonly TItem[] _items;
        private readonly Dictionary<ulong, Posting> _postings;
        private readonly string[] _texts;

        private Segment(
            TItem[] items,
            string[] texts,
            Dictionary<TItem, int> itemSlots,
            Dictionary<ulong, Posting> postings)
        {
            _items = items;
            _texts = texts;
            _itemSlots = itemSlots;
            _postings = postings;
        }

        public static Segment Build(
            List<KeyValuePair<TItem, string>> entries,
            IEqualityComparer<TItem> itemEqualityComparer)
        {
            var items = new TItem[entries.Count];
            var texts = new string[entries.Count];
            var itemSlots = new Dictionary<TItem, int>(entries.Count, itemEqualityComparer);
            var postingBuilders = new Dictionary<ulong, List<int>>();
            var uniqueGrams = new HashSet<ulong>();

            for (var slot = 0; slot < entries.Count; slot++)
            {
                var (item, text) = entries[slot];
                items[slot] = item;
                texts[slot] = text;
                itemSlots.Add(item, slot);

                uniqueGrams.Clear();
                var textSpan = text.AsSpan();
                for (var offset = 0; offset <= textSpan.Length - IndexedGramLength; offset++)
                {
                    uniqueGrams.Add(PackTrigram(textSpan, offset));
                }

                foreach (var gram in uniqueGrams)
                {
                    if (!postingBuilders.TryGetValue(gram, out var posting))
                    {
                        posting = [];
                        postingBuilders.Add(gram, posting);
                    }

                    posting.Add(slot);
                }
            }

            var postings = BuildPostings(postingBuilders, entries.Count);
            return new Segment(items, texts, itemSlots, postings);
        }

        public static Segment CreateEmpty(IEqualityComparer<TItem> itemEqualityComparer) =>
            new(
                [],
                [],
                new Dictionary<TItem, int>(itemEqualityComparer),
                []);

        public bool ContainsItem(TItem item) => _itemSlots.ContainsKey(item);

        public void CopyVisibleTo(
            List<KeyValuePair<TItem, string>> destination,
            HashSet<TItem> tombstones)
        {
            for (var slot = 0; slot < _items.Length; slot++)
            {
                if (!tombstones.Contains(_items[slot]))
                {
                    destination.Add(new KeyValuePair<TItem, string>(_items[slot], _texts[slot]));
                }
            }
        }

        public int Search(
            string substring,
            HashSet<TItem> tombstones,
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

        public bool TryGetText(TItem item, out string? text)
        {
            if (_itemSlots.TryGetValue(item, out var slot))
            {
                text = _texts[slot];
                return true;
            }

            text = null;
            return false;
        }

        private static Dictionary<ulong, Posting> BuildPostings(
            Dictionary<ulong, List<int>> postingBuilders,
            int documentCount)
        {
            var postings = new Dictionary<ulong, Posting>(postingBuilders.Count);
            var wordCount = checked((int)((documentCount + 63L) / 64L));
            var denseBytes = (long)wordCount * sizeof(ulong);
            foreach (var (gram, ids) in postingBuilders)
            {
                if ((long)ids.Count * sizeof(int) >= denseBytes)
                {
                    var bits = new ulong[wordCount];
                    foreach (var documentId in ids)
                    {
                        bits[documentId >> 6] |= 1UL << (documentId & 63);
                    }

                    postings.Add(gram, new Posting { Count = ids.Count, Dense = bits });
                }
                else
                {
                    postings.Add(gram, new Posting { Count = ids.Count, Sparse = ids.ToArray() });
                }
            }

            return postings;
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
            int[] posting)
        {
            var candidateIndex = 0;
            var postingIndex = 0;
            var writeIndex = 0;
            while (candidateIndex < candidateCount && postingIndex < posting.Length)
            {
                var candidate = candidates[candidateIndex];
                var posted = posting[postingIndex];
                if (candidate == posted)
                {
                    candidates[writeIndex++] = candidate;
                    candidateIndex++;
                    postingIndex++;
                }
                else if (candidate < posted)
                {
                    candidateIndex++;
                }
                else
                {
                    postingIndex++;
                }
            }

            return writeIndex;
        }

        private static ulong PackTrigram(ReadOnlySpan<char> value, int offset) =>
            ((ulong)value[offset] << 32)
            | ((ulong)value[offset + 1] << 16)
            | value[offset + 2];

        private bool EmitIfMatched(
            int slot,
            string substring,
            HashSet<TItem> tombstones,
            List<TItem>? results,
            Action<TItem>? visitor)
        {
            var item = _items[slot];
            if ((tombstones.Count != 0 && tombstones.Contains(item))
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
            HashSet<TItem> tombstones,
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
            HashSet<TItem> tombstones,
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

                if ((tombstones.Count == 0 || !tombstones.Contains(_items[slot]))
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
            HashSet<TItem> tombstones,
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
                    if (postingIndex == shortestIndex)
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
            HashSet<TItem> tombstones,
            int maxResults,
            List<TItem>? results,
            Action<TItem>? visitor,
            CancellationToken cancellationToken)
        {
            var shortest = postings[shortestIndex];
            var candidates = ArrayPool<int>.Shared.Rent(shortest.Count);
            try
            {
                shortest.Sparse!.CopyTo(candidates, 0);
                var candidateCount = shortest.Count;
                for (var postingIndex = 0;
                     postingIndex < postingCount && candidateCount > 0;
                     postingIndex++)
                {
                    if (postingIndex == shortestIndex)
                    {
                        continue;
                    }

                    var posting = postings[postingIndex];
                    candidateCount = posting.Sparse is not null
                        ? IntersectSortedInPlace(candidates, candidateCount, posting.Sparse)
                        : FilterDenseInPlace(candidates, candidateCount, posting.Dense!);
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
