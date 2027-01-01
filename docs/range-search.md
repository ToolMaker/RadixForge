# Ordered range search

RadixForge can count, snapshot, or visit values whose encoded keys fall inside
an ordered interval. Range ordering is not inferred from `IComparable<TKey>`:
it is the lexicographic byte order produced by the index's key codec.

The built-in signed and unsigned integer codecs are order-preserving, so their
encoded order matches normal numeric order:

```csharp
using RadixForge;

using var byAge = new RadixIndex<int, string>(RadixKeyCodecs.Int32);
byAge.Add(18, "person-1");
byAge.Add(42, "person-2");
byAge.Add(65, "person-3");

var workingAge = RadixKeyRange.Between(
    lowerBound: 18,
    upperBound: 65,
    includeLowerBound: true,
    includeUpperBound: false);

int count = byAge.CountInRange(workingAge);       // 2
IReadOnlyList<string> people = byAge.FindInRange<List<string>>(workingAge);
byAge.VisitInRange(workingAge, Console.WriteLine);
```

## Range factories

Use the inferred factories to describe the interval:

```csharp
RadixKeyRange.All<int>();
RadixKeyRange.Between(10, 20);
RadixKeyRange.Between(10, 20, includeLowerBound: false, includeUpperBound: false);
RadixKeyRange.GreaterThan(10);
RadixKeyRange.GreaterThanOrEqual(10);
RadixKeyRange.LessThan(20);
RadixKeyRange.LessThanOrEqual(20);
```

An inverted encoded range throws `ArgumentException`. Equal exclusive bounds
describe an empty interval.

## Choose the query shape

- `CountInRange` is the query-planner path. It uses maintained subtree counts
  and does not build a result collection.
- `VisitInRange` avoids a result list in direct mode when no item comparer was
  supplied. The callback runs under the read lock in that configuration, so it
  should be short and must not mutate the same index.
- `FindInRange` returns a stable snapshot and is the simplest API when the
  caller needs to retain the result.

Materializing or visiting `k` matching values necessarily costs at least
`O(k)`. The index primarily removes the need to scan unrelated key space and
makes range counts cheap enough for candidate planning.

## Codec ordering is the contract

For custom key types, equal keys must encode identically and encoded byte order
must match the range order your application expects. A codec that is suitable
for exact lookup may still be unsuitable for ranges.

Fixed-width ordered values normally need a most-significant-byte-first
encoding. Signed integers also need their sign bit flipped so negative values
sort before non-negative values. The built-in integer codecs already apply
those transformations.

`Utf16Ordinal` also supports ranges, using ordinal UTF-16 ordering. Do not use
it when culture-sensitive collation is required.

## Collection selection

Radix range queries fit mutable, high-cardinality indexes particularly well.
For low-cardinality values with many records per value, a
`SortedList<T, HashSet<TItem>>` bucket index may be simpler and faster to
mutate. For immutable data, a packed sorted array can use less memory and can
be faster to scan. RadixForge supplies the general concurrent mutable radix
option; it does not claim to replace those workload-specific structures.
