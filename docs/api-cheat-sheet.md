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
