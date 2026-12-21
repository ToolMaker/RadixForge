# Public API cheat sheet

## Construct

```csharp
new RadixIndex<TKey, TItem>(
    IRadixKeyCodec<TKey> keyCodec,
    RadixIndexOptions? options = null,
    IComparer<TItem>? itemComparer = null,
    IEqualityComparer<TItem>? itemEqualityComparer = null);
```

## Mutate

```csharp
void Add(TKey key, TItem item);
int AddRange(IEnumerable<(TKey Key, TItem Item)> entries);
int AddRange(IEnumerable<KeyValuePair<TKey, TItem>> entries);
bool Remove(TKey key, TItem item);
void Clear();
RadixIndexCompactionResult Compact();
```

## Snapshot queries

```csharp
IReadOnlyList<TItem> FindExact(TKey key);
IReadOnlyList<TItem> FindByPrefix(TKey prefix);
IReadOnlyList<TItem> FindByPrefix(TKey key, int encodedPrefixLength);
IReadOnlyList<TItem> FindInRange(RadixKeyRange<TKey> range);
```

## Count queries

```csharp
int CountExact(TKey key);
int CountByPrefix(TKey prefix);
int CountByPrefix(TKey key, int encodedPrefixLength);
int CountInRange(RadixKeyRange<TKey> range);
```

## Visitor queries

```csharp
int VisitExact(TKey key, Action<TItem> visitor);
int VisitByPrefix(TKey prefix, Action<TItem> visitor);
int VisitByPrefix(TKey key, int encodedPrefixLength, Action<TItem> visitor);
int VisitInRange(RadixKeyRange<TKey> range, Action<TItem> visitor);
```

## Lazy queries

```csharp
IEnumerable<TItem> EnumerateExact(TKey key);
IEnumerable<TItem> EnumerateByPrefix(TKey prefix);
IEnumerable<TItem> EnumerateByPrefix(TKey key, int encodedPrefixLength);
```

## State

```csharp
int Count { get; }
int PendingAdditionCount { get; }
int PendingRemovalCount { get; }
int AutomaticCompactionThreshold { get; }
RadixIndexMutationMode MutationMode { get; }
IRadixKeyCodec<TKey> KeyCodec { get; }
```

## Ordered ranges

```csharp
RadixKeyRange.All<TKey>();
RadixKeyRange.Between(lower, upper, includeLowerBound, includeUpperBound);
RadixKeyRange.GreaterThan(lower);
RadixKeyRange.GreaterThanOrEqual(lower);
RadixKeyRange.LessThan(upper);
RadixKeyRange.LessThanOrEqual(upper);
```

## Built-in codecs

```text
Utf16Ordinal             Utf16OrdinalIgnoreCase
ByteArray                ByteMemory
Byte                     SByte
Char                     Int16 / UInt16
Int32 / UInt32           Int64 / UInt64
```

See the XML documentation in the package for method-level contracts and the
other guides in this directory for complete scenarios.

## Adaptive substring index

```csharp
new AdaptiveGramIndex<TItem>(
    AdaptiveGramIndexOptions? options = null,
    IEqualityComparer<TItem>? itemEqualityComparer = null);

bool TryAdd(TItem item, string text);
bool Upsert(TItem item, string text);
int UpsertRange(IEnumerable<(TItem Item, string Text)> entries);
bool Remove(TItem item);
bool TryGetText(TItem item, out string? text);

IReadOnlyList<TItem> FindContaining(
    string substring,
    int maxResults = int.MaxValue,
    CancellationToken cancellationToken = default);
int CountContaining(string substring, CancellationToken cancellationToken = default);
bool AnyContaining(string substring, CancellationToken cancellationToken = default);
int VisitContaining(
    string substring,
    Action<TItem> visitor,
    int maxResults = int.MaxValue,
    CancellationToken cancellationToken = default);

AdaptiveGramIndexCompactionResult Compact();
Task CompactAsync();
Exception? LastBackgroundCompactionError { get; }
void Clear();
```

The substring index uses `StringComparison.Ordinal`, indexes three UTF-16 code
units per gram and uses the posting directly for a single gram. It scans
one- and two-unit needles and verifies candidates for longer needles.

Automatic compaction is synchronous by default. Set
`AdaptiveGramIndexOptions.CompactInBackground` to enable background builds.
`BackgroundMutationLimit` defaults to 8,192 and bounds additional edits per
pass. See [background compaction](substring-search.md#background-compaction)
for visibility, cancellation and failure behavior.
