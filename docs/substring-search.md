# Literal substring search

`AdaptiveGramIndex<TItem>` accelerates exact ordinal `string.Contains` queries
over a mutable in-memory collection. It is the RadixForge index for contains;
`RadixIndex<TKey,TItem>` remains the index for exact, prefix, and ordered range
queries.

## Start with stable identifiers

The item is the identity of one searchable string. Dense integers are ideal for
database secondary indexes, but any non-null type with stable equality works:

```csharp
using RadixForge;

using var index = new AdaptiveGramIndex<int>();

index.Upsert(10, "The quick brown fox");
index.Upsert(11, "A compact adaptive index");
index.Upsert(12, "Literal ordinal substring search");

IReadOnlyList<int> matches = index.FindContaining("adaptive"); // item 11
bool any = index.AnyContaining("brown");                       // true
int count = index.CountContaining("index");                   // 1
```

`Upsert` returns `true` when the item is new and `false` when it replaces an
existing string. `TryAdd` leaves an existing item unchanged. `Remove` removes
the item regardless of its previous string.

For object stores, index a compact record or physical-key ID and resolve full
objects only after candidate discovery:

```csharp
using var descriptions = new AdaptiveGramIndex<int>();

descriptions.Upsert(documentId, searchableDescription);

foreach (int id in descriptions.FindContaining("invoice", maxResults: 100))
{
    Document document = documentStore.Load(id);
    // Apply any remaining query predicates.
}
```

This keeps object materialization out of the posting-intersection hot path.

## Exact semantics

Search is equivalent to:

```csharp
text.Contains(substring, StringComparison.Ordinal)
```

The index operates on UTF-16 code units. It preserves null characters,
combining characters, surrogate pairs, and unpaired surrogates. Case is
significant. Every posting result is only a candidate and is verified with the
runtime method, so repeated or overlapping grams cannot create false matches.

For case-insensitive or domain-normalized search, keep the original value in
your data store and index a separately normalized string. Apply the same
normalization to the query. RadixForge does not silently apply culture rules.

## Query shapes

Snapshots are convenient and remain valid after mutation:

```csharp
IReadOnlyList<int> firstPage = index.FindContaining(
    "error",
    maxResults: 100,
    cancellationToken);
```

Counts and existence checks do not create result lists:

```csharp
int matchingCount = index.CountContaining("error", cancellationToken);
bool exists = index.AnyContaining("error", cancellationToken);
```

Visitors avoid a result list. The callback runs under the index read lock and
must not mutate or dispose that index:

```csharp
long checksum = 0;
index.VisitContaining("error", id => checksum += id, maxResults: 1_000);
```

Result order is unspecified. Sort the returned identifiers when an application
requires deterministic presentation order.

`DoesNotContain` does not need a second index. A database query planner should
subtract the matching IDs from its current candidate set. Negative contains
queries commonly return most records, so output and object-loading cost usually
dominates; apply other selective predicates before taking that complement.

## How candidate discovery works

Each three-code-unit window is packed into the low 48 bits of a `ulong`:

```text
UTF-16 code unit 0    UTF-16 code unit 1    UTF-16 code unit 2
       16 bits               16 bits               16 bits
                 -> one allocation-free 48-bit key
```

For each distinct trigram, the immutable segment stores either:

- an ascending `int[]` for sparse document slots; or
- a managed `ulong[]` bitmap when that uses no more memory than sparse IDs.

A query deduplicates its grams, selects the lowest-cardinality posting,
intersects the remaining postings, and verifies the surviving strings. Query
scratch comes from `ArrayPool<T>`.

Needles shorter than three UTF-16 code units cannot use a trigram and therefore
scan. When the intersected candidate set is still too dense, the query planner
also scans; this avoids verifying candidates through a nearly universal
bitmap. The default density crossover is 65% and can be tuned from measured
application data:

```csharp
using var tuned = new AdaptiveGramIndex<int>(
    new AdaptiveGramIndexOptions
    {
        ScanFallbackRatio = 0.70,
        AutomaticCompactionThreshold = 8_192
    });
```

## Mutation and compaction

Committed strings live in an immutable segment. New strings and replacements
are immediately visible in a mutable overlay; removals hide committed values
with tombstones:

```text
visible = committed segment - tombstones + pending values
```

The overlay is scanned during queries and should remain small. Automatic
compaction rebuilds a segment when the combined pending-value and tombstone
count reaches the configured threshold. `Compact()` performs the same operation
explicitly and reports additions, updates, removals, and final indexed count.

The default threshold is 4,096. It is not a bucket count or capacity limit.
An index can contain far more than 4,096 items. Set the threshold to zero when
the owner schedules explicit compaction:

```csharp
using var explicitlyCompacted = new AdaptiveGramIndex<int>(
    new AdaptiveGramIndexOptions { AutomaticCompactionThreshold = 0 });

explicitlyCompacted.UpsertRange(records.Select(record =>
    new KeyValuePair<int, string>(record.Id, record.Description)));

AdaptiveGramIndexCompactionResult result = explicitlyCompacted.Compact();
```

`UpsertRange` fully enumerates and validates its input before taking the write
lock, then applies the batch atomically with respect to readers.

## Complexity guide

Let `N` be committed item count, `D` pending overlay count, `G` distinct query
grams, `P` the selected posting size, and `C` the intersected candidate count.

| Operation | Typical work |
|---|---|
| Pending `TryAdd` / `Upsert` / `Remove` | amortized O(1) item lookup |
| Indexed contains query | O(G + posting intersections + C verification + D scan) |
| Needle shorter than three | O(N + D) runtime substring scan |
| Very dense candidate query | O(N + D) runtime substring scan |
| Compaction/build | O(total UTF-16 input plus generated postings) |

Candidate verification cost depends on text and needle lengths. These bounds do
not imply constant-time output: returning `R` items necessarily costs O(R).

## Concurrency and lifetime

One `ReaderWriterLockSlim` protects the index. Concurrent readers can query the
immutable segment. Upserts, removal, clearing, and compaction take the write
lock. Compaction currently builds under that lock; schedule large explicit
compactions where a write pause is acceptable.

The index retains strong references to items and strings. Dispose it to release
those references and the lock. Disposal is idempotent, and later operations
throw `ObjectDisposedException`.

## Boundaries

The index intentionally provides:

- literal ordinal contains queries;
- one visible string per stable item;
- in-memory concurrent mutation;
- exact verification, limits, and cancellation.

It does not provide tokenization, ranking, stemming, fuzzy distance, wildcard
syntax, culture-sensitive matching, persistence, or crash-safe segment files.
Use a search engine for linguistic/full-text behavior. Let the owning database
persist source values and rebuild or separately persist its index lifecycle.

The benchmarked default is most valuable for needles of at least three UTF-16
code units and selective to moderately broad matches. Always replay real field
values and query distributions before choosing compaction and density settings.
