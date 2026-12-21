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
significant. A single trigram matches exactly. For longer needles the runtime
method checks surviving candidates so that repeated or overlapping grams
cannot create false matches.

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

Each three-code-unit window uses three disjoint 16-bit fields in a `ulong`.
Leaving a gap between the first two fields helps distribute common ASCII keys
when a dictionary combines the two halves of the word.

```text
UTF-16 code unit 0    UTF-16 code unit 1    UTF-16 code unit 2
       16 bits               16 bits               16 bits
      bits 40–55            bits 16–31             bits 0–15
```

For each distinct trigram, the immutable segment stores either:

- an ascending `int[]` for sparse document slots; or
- a managed `ulong[]` bitmap when that uses no more memory than sparse IDs.

A three-unit query can use the posting directly. A longer query deduplicates
its grams and starts with the smallest posting. For sparse intersections it
checks the two rarest grams first and can skip long posting lists when only
a few candidates remain. The final ordinal text check still runs.
Temporary arrays come from `ArrayPool<T>`.

An empty needle matches every visible value. One or two UTF-16 code units
require a scan. For longer queries with a dense intersection, the query planner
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
become visible in a mutable overlay immediately. Removals hide committed
values with tombstones. Queries use the following view.

```text
visible = committed segment - tombstones + pending values
```

The first edit that hides a committed item allocates a bitmap with one bit
per committed slot, rounded up to a 64-bit word. Compaction discards that
bitmap. A bulk load larger than twice the ordinary batch size releases excess
dictionary capacity after compaction. For this sizing decision the batch
size is the larger of the configured threshold and 4,096.

The overlay is scanned during queries and should remain small. Automatic
compaction rebuilds a segment when the combined pending-value and tombstone
count reaches the configured threshold. `Compact()` performs the same operation
explicitly and reports additions, updates, removals, and final indexed count.

A replacement contributes one pending value and one hidden row. Once the
old and new segments both contain at least 64 rows, the builder compares
the text windows and slots affected by edits and moves with the cost of
indexing the target segment. It also considers posting diversity, key reuse
and the runtime's most recent memory load estimate. This heuristic chooses
between patching and rebuilding. It does not change when a build starts.

A patch copies the text table and updates affected postings. It can reuse
the item table when every key is the same reference. Deletion can move
surviving tail rows into holes. A bitmap length change requires checking
posting sizes. For a contiguous edit, append or suffix replacement, a sparse posting can retain
unchanged slices of an immutable slot array and store only the new run.
It never links a chain of previous versions. Other edits can flatten it or
convert it into a bitmap.

The default threshold is 4,096 pending entries. An index can contain far
more than 4,096 items. Set the threshold to zero when the owner schedules
explicit compaction.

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
| Count an empty needle | O(1) from the visible count |
| Count a single gram without hidden rows | O(1) posting lookup plus O(D) overlay scan |
| Count a sparse gram with one interval of hidden rows | O(log P + D) with at most three sorted runs |
| Count a bitmap gram with hidden rows | O(words between first and last hidden slots + D) |
| One or two UTF-16 code units | O(N + D) runtime substring scan |
| Very dense candidate query | O(N + D) runtime substring scan |
| Small-batch compaction | O(N + distinct indexed grams + changed and moved text + work on affected postings) |
| Full compaction or build | O(total UTF-16 input plus generated postings) |

Candidate verification cost depends on text and needle lengths. These bounds do
not imply constant-time output: returning `R` items necessarily costs O(R).

## Concurrency and lifetime

Writers update the live overlay under an exclusive lock. By default the
triggering writer builds the replacement synchronously. During that build a
writer reservation allows readers to continue searching the committed segment
and live overlay. Other writers wait. `Compact()` always uses this path.

### Background compaction

```csharp
using var messages = new AdaptiveGramIndex<long>(new AdaptiveGramIndexOptions
{
    CompactInBackground = true,
    AutomaticCompactionThreshold = 4096,
    BackgroundMutationLimit = 8192
});

messages.Upsert(12, "ready to search");
bool visible = messages.AnyContaining("ready");  // true immediately
await messages.CompactAsync();                    // covers writes made so far
```

`CompactAsync()` also works with automatic compaction disabled. The worker
captures the overlay and hidden slots under a writer reservation. It builds
outside the lock, so new writes remain visible alongside the captured ones.
At publication it rebases any intervening edits on the new slot numbers.
A brief exclusive lock swaps the segment and overlay together. A clear or a
newer synchronous compaction supersedes an obsolete snapshot.

There is at most one active pass and one coalesced follow-up per index.
A request covers changes visible at the call. Newer changes may still be
pending when the task completes. Cancel an individual wait with
`await messages.CompactAsync().WaitAsync(cancellationToken)`. Other callers
and the worker continue.

The positive `BackgroundMutationLimit` bounds extra point mutations admitted
per outstanding pass. A writer that would exceed the allowance waits outside
the index lock. An oversized range waits as a unit. This limit bounds the
change journal. An individual import and its heap usage can be larger. Allow
memory for both segments, the captured overlay, temporary postings and
subsequent edits. Scanning a growing live overlay can cost more during a build.
Long visitors can delay publication and outer application locks can still
block readers.

A failed build leaves committed data and pending edits searchable. The task
faults, and automatic builds expose the error through
`LastBackgroundCompactionError`. A writer waiting for that pass may also
receive its exception before applying any change. Retry with `CompactAsync()`
or `Compact()` after fixing the cause. Successful publication or `Clear()`
resets the error. Comparers must be thread-safe and keys must retain stable
equality. Avoid callbacks that depend on the requesting thread.

The index retains references to keys and strings. Stop issuing operations
before disposal. `Dispose()` waits for in-flight work outside the lock,
cancels unfinished requests and releases the references. Repeated disposal
is safe and later operations throw `ObjectDisposedException`.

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
