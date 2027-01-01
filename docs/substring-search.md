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

IReadOnlyList<int> matches = index.FindContaining<List<int>>("adaptive"); // item 11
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

foreach (int id in descriptions.FindContaining<List<int>>("invoice", maxResults: 100))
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
IReadOnlyList<int> firstPage = index.FindContaining<List<int>>(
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
Equality uses all three fields. The key hashes both halves separately with
the runtime's randomized seed. The same key type is used when a segment is
built, cleared, copied or patched.

```text
UTF-16 code unit 0    UTF-16 code unit 1    UTF-16 code unit 2
       16 bits               16 bits               16 bits
      bits 40–55            bits 16–31             bits 0–15
```

A posting lists the document slots that contain a trigram. Sparse postings
use sorted arrays. Dense postings use a bitmap once it takes no more space.
Trigrams unique to the same document can share one immutable posting. The
builder separates them as soon as a second document contains one of them.

A three-unit query can use a posting directly. For longer queries the planner
selects up to 64 windows, including both ends. Beyond 64 windows it samples
evenly across the needle. It deduplicates these windows in fixed local storage
and starts with the smallest posting. It can skip ahead in a much longer
sparse list or stop when a bitmap intersection becomes empty.

Every exact match must contain all sampled windows. Sampling can leave extra
candidates, so the index checks the **entire** needle against the original
text with ordinal comparison. This applies even if all samples are identical.
There is no 64-character limit. If the needle exceeds the committed segment's
length bound, the index can skip that segment and still search pending edits.

An empty needle matches every visible value. One or two UTF-16 code units
require a scan. For longer queries with a dense intersection, the query planner
can scan the text directly. The default density crossover is 65%. Tune it
using measurements from your application.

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

A patch copies the text table and updates affected postings. With unchanged
membership it can reuse the item table when each updated key is the same
object. It can also reuse tables of `int`, `long` or `Guid` identifiers with
the default equality comparer. Deletion can move surviving tail rows into holes.
A bitmap length change requires checking posting sizes. For a contiguous edit,
append or suffix replacement, a sparse posting can retain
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
lock. Readers cannot see a batch in progress. A replacement reserves mask and
journal space and writes the new value before hiding the old one. A failed
replacement leaves its previous value visible. If a caller's comparer throws
mid-batch, earlier successful writes can remain applied.

## Complexity guide

Let `N` be the committed item count, `D` the pending overlay count, `G` the number
of selected windows (at most 64), `P` the selected posting size, and `C` the
intersected candidate count.

| Operation | Typical work |
|---|---|
| Pending `TryAdd` / `Upsert` / `Remove` | amortized O(1) item lookup |
| Indexed contains query | O(G log G) planning plus posting intersections, verification of up to C candidates and a scan of D pending values |
| Count an empty needle | O(1) from the visible count |
| Count a single gram without hidden rows | O(1) posting lookup plus O(D) overlay scan |
| Count a sparse gram with one interval of hidden rows | O(log P + D) with at most three sorted runs |
| Count a bitmap gram with hidden rows | O(words between first and last hidden slots + D) |
| One or two UTF-16 code units | O(N + D) runtime substring scan |
| Very dense candidate query | O(N + D) runtime substring scan |
| Small-batch compaction | O(N + distinct indexed grams + changed and moved text + work on affected postings) |
| Full compaction or build | O(total UTF-16 input plus generated postings) |

The candidate buffers still scale with the selected postings. Verification
cost depends on text and needle lengths. Returning `R` items costs at least
O(R). Cancellation is cooperative during intersections and scans. One
ordinal comparison or a visitor already in progress can delay cancellation.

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
the index lock. Ranges larger than the limit wait as a unit. On a successful
pass, those already waiting get a chance to write before the next background
capture, including an explicitly queued one. Requests for that follow-up still
share a task. The limit bounds the change journal. An individual import and
its heap usage can be larger. Allow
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
cancels unfinished requests and releases the references. A writer blocked on
a pass canceled by disposal receives `ObjectDisposedException`. A faulted
build still reports its own error. Repeated disposal is safe and later
operations throw `ObjectDisposedException`.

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

For a longer literal with dense postings, `AnyContaining` and queries limited
to one result can stop before building a full candidate bitmap. They inspect
at most four 64-bit words and verify up to four candidates against the
original text first. If that finds no visible match, the complete search
still runs. The shortcut preserves hidden rows, cancellation and ordinal
matching. It does not speed up counting or returning every match.

Search skips the pending dictionary when it is empty. Once at least 256
pending entries drain to zero, the last removal clears the previously used
slots while retaining capacity for the next fill. A sparse overlay that
never drains may still be worth compacting.
