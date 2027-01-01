# RadixForge

**Concurrent, mutable, performance-oriented secondary indexes for .NET 10.**

[RadixForge](https://github.com/ToolMaker/RadixForge) was originally developed by Ernie Gunning.

**Breaking change in 10.8.0.** Choose the result collection on each snapshot
query. Use `index.FindByPrefix<List<int>>(prefix)` to keep duplicates or
`index.FindByPrefix<HashSet<int>>(prefix)` for distinct IDs. Rebuild all
callers together. [Migration and custom collections](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/result-collections.md).

**Before installing RadixForge 10.8.0**, read the
[RadixForge Source-Available License 2.5](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/LICENSE.txt).

**Compiled binaries.** Section 3A prohibits reverse engineering,
decompiling or disassembling compiled RadixForge binaries, including
modified or embedded copies, and attempts to recover source from them.
Mandatory legal rights remain protected. You may still read, modify,
build and test lawfully obtained source, use the public API and run
ordinary functional and performance tests.

**Visible credit.** Section 4A covers public forks and public offerings
of RadixForge itself, including renamed or repackaged builds. Private forks
and applications that only use the library as a component need no public
RadixForge credit.

One readable credit on the offering's main landing page covers the
website. A footer works. Give credit in each public package or marketplace
listing you control. If the offering uses another product owned by Ernie
Gunning that incorporates RadixForge, a visible credit for that product
also satisfies the RadixForge branding requirement in the same location.
See the [placement guide](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/attribution.md#where-to-display-it).

Required written credits in repository READMEs, distributions and
documentation still name RadixForge and Ernie Gunning. Preserve the
copyright notice and full license. Section 4B allows additional branding
exemptions only by separate written agreement with Ernie Gunning.
Neither credit nor an exemption grants hosting permission.

RadixForge 10.5.0 retains [License 2.4](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/LICENSE.txt).
Earlier releases keep their original terms.

Where the law allows, RadixForge comes without warranties and you cannot
recover damages for failures, including data loss, recovery costs or
downtime. Test with your workload, keep independent backups and verify
recovery. Non-consumer businesses may have to reimburse Ernie Gunning for
certain third-party claims they cause. Sections 5 to 9 explain the limits,
your rights and South African law.

You can embed RadixForge in commercial software, databases and SaaS on
any infrastructure. Offering RadixForge itself as a hosted or managed
indexing service requires a separate written license from Ernie Gunning.

RadixForge provides two complementary in-memory index families:

- `RadixIndex<TKey,TItem>` for exact, starts-with, and ordered range lookup;
- `AdaptiveGramIndex<TItem>` for exact ordinal contains/substring lookup.

The name combines *radix*—the branching alphabet behind the original index—with
*forge*—the focus on practical, production-engineered collections.

The radix index turns strings, integers, bytes, and domain keys into a compact
byte-oriented search tree. The substring index packs each UTF-16 trigram into
a 64-bit word and uses a sorted array or a managed bitmap for its posting.
Together they provide production features that lightweight lookup maps usually
omit:

- multiple values and duplicate values under one key;
- concurrent readers and writers;
- explicit removal by key and value;
- constant-time subtree counts after locating a prefix;
- allocation-free visitor queries in direct mode;
- inclusive, exclusive, bounded, and unbounded ordered ranges;
- stable snapshot results and lock-held lazy enumeration;
- direct and compactable buffered mutation modes;
- canonical codecs for ordinal strings and fixed-width integers;
- a public codec contract for application-specific keys;
- verified ordinal substring search without tokenization or external dependencies;
- result limits, cancellation, and broad-query scan fallback;
- mutable substring overlays with optional background compaction.

The package is an in-memory secondary-index library, not a ranked or linguistic
full-text engine and not a replacement for every .NET collection.

## Quick start

```csharp
using RadixForge;

using var names = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16Ordinal);

names.Add("Ernie", new Person(1, "Ernie"));
names.Add("Ernest", new Person(2, "Ernest"));
names.Add("Ernie", new Person(3, "Ernie"));

IReadOnlyList<Person> exact = names.FindExact<List<Person>>("Ernie"); // two values
IReadOnlyList<Person> prefix = names.FindByPrefix<List<Person>>("Er"); // three values
int count = names.CountByPrefix("Er");                  // no result list

var totalIds = 0;
names.VisitByPrefix("Er", person => totalIds += person.Id);

public sealed record Person(int Id, string Name);
```

Literal substring search uses stable item identifiers and one searchable string
per item:

```csharp
using var descriptions = new AdaptiveGramIndex<int>();

descriptions.Upsert(101, "High-performance in-memory indexes");
descriptions.Upsert(102, "A compact radix tree");
descriptions.Compact();

IReadOnlyList<int> matches = descriptions.FindContaining<List<int>>("memory"); // [101]
int count = descriptions.CountContaining("index");

descriptions.Upsert(101, "Updated searchable text");
descriptions.Remove(102);
```

RadixForge 10.8.0 targets .NET 10 (`net10.0`). The major version
matches the .NET target. Recompile every consumer when upgrading to 10.8.0.

```powershell
dotnet add package RadixForge --version 10.8.0
```

## Credit on public forks and offerings

Where [section 4A](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/LICENSE.txt) requires branding, you can use either line.

- Powered by [RadixForge](https://github.com/ToolMaker/RadixForge)
- Powered by [RadixForge](https://github.com/ToolMaker/RadixForge), originally developed by Ernie Gunning.

An offering using a [qualifying product](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/attribution.md#one-credit-for-a-qualifying-product)
can use that product's credit in the same place without a fee or written
exemption. For example, an offering using InterfaceDB with its RadixForge
integration can display “Powered by [InterfaceDB](https://github.com/ToolMaker/InterfaceDB)”.
A separately offered RadixForge fork still needs its own credit.

For a graphical desktop or mobile offering with no public website,
a readily accessible About or Credits screen is sufficient. Link to the
project where possible. See the [examples](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/attribution.md#examples)
for the written notices that stay with the software.

## Using RadixForge in the cloud

| Example | Default under License 2.5 |
|---|---|
| Run a private index on your own servers or any cloud provider | Permitted |
| Search a product catalog inside a paid SaaS application | Permitted |
| Embed the index in a database or distribute it with a proprietary application | Permitted with the copyright notice and license |
| Offer a hosted RadixForge index API to customers, including under another name | Requires a separate written license from Ernie Gunning. A public offering also needs credit. |

If you distribute copies or substantial portions, include the copyright
notice and full license from `LICENSE.txt` in the package. You can keep
your application's source private. Releases 10.0.0 to 10.5.0 retain
their original terms. Versions through 1.2.0 retain their
[MIT license](https://github.com/ToolMaker/RadixForge/blob/v1.2.0/LICENSE).

## Documentation

Start with the guide that matches what you are building:

| Perspective | Guide |
|---|---|
| New user | [Installation, first index, and core concepts](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/getting-started.md) |
| Application developer | [String prefixes, autocomplete, commands, and routes](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/string-search.md) |
| Literal text-search developer | [Ordinal contains and substring indexing](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/substring-search.md) |
| Database or domain developer | [Mutable multi-value secondary indexes](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/secondary-indexes.md) |
| Systems developer | [Integer partitions, bytes, and binary key spaces](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/numeric-and-binary-keys.md) |
| Query/index developer | [Ordered range counts, snapshots, and visitors](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/range-search.md) |
| Library integrator | [Custom codecs for domain-specific keys](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/custom-codecs.md) |
| State owner | [Direct/buffered mutation, compaction, and lifetime](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/mutation-and-lifecycle.md) |
| Concurrent or low-allocation caller | [Snapshots, visitors, lazy enumeration, and locks](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/concurrency-and-query-shapes.md) |
| Performance engineer | [Choosing RadixForge and interpreting the benchmarks](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/performance-and-selection.md) |
| API user | [Public API cheat sheet](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/api-cheat-sheet.md) |

The [documentation index](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/README.md) also provides a task-oriented route
through all examples.

## Why use it?

Use `RadixIndex<TKey,TItem>` when an application needs to maintain a live
starts-with index rather than repeatedly scan a collection:

```csharp
nameIndex.Remove(oldName, person);
nameIndex.Add(person.Name, person);
```

The index is particularly suited to database-like secondary indexes, command
or route lookup, symbol tables, autocomplete candidate retrieval, hierarchical
byte keys, and high-byte numeric partitions.

Use `AdaptiveGramIndex<TItem>` when a collection is large enough that repeated
ordinal `string.Contains` scans dominate query time. It is designed for literal
property values, filenames, identifiers, descriptions, logs, and other text
where ranking and linguistic analysis are not required.

Choose a different structure when:

- lookup is exact-only and one value belongs to each key: use `Dictionary` or
  `FrozenDictionary`;
- data is immutable and range scans dominate: a packed sorted representation
  can provide lower memory and faster read-only traversal;
- queries require fuzzy matching, tokenization, stemming, ranking, wildcards,
  or linguistic collation: use a search engine;
- the codec cannot encode keys so lexicographic byte order matches the desired
  application order: use another ordered structure or write an order-preserving codec.

## Measured performance on 10.7.0

The comparisons below describe 10.7.0. They predate the generic result API in 10.8.0.

### Equal work across libraries

Each library indexed the same 50,000 ordinal string keys and storage paths.
An exact hit retrieves one path. A prefix query enumerates every matching
path. Before timing, the validator checked every exact value and the full
contents of each of 101 prefix queries, including multiplicity. No adapter
filtered its output.

| Operation | RadixForge 10.7.0 | PrefixLookup 0.1.17 | KTrie 3.0.1 | .NET Dictionary |
| --- | ---: | ---: | ---: | ---: |
| Retrieve one path (ns) | 275.5 | 207.3 | 359.9 | 42.30 |
| Enumerate 50 paths (µs) | 1.405 | 0.878 | 6.301 | — |
| Enumerate 5,000 paths (µs) | 116.9 | 69.35 | 929.9 | — |
| Build 50,000 pairs (ms) | 28.62 | 39.71 | 95.67 | 1.585 |
| Replace 5,000 keys (ms) | 3.307 | — | 6.012 | 1.140 |
| Retained bytes per pair | 171.2 | 234.6 | 925.0 | 29.3 |

A dash means there is no comparable operation. Dictionary has no native
prefix query. PrefixLookup 0.1.17 has no equivalent removal operation.
This comparison excludes count-only methods, visitor callbacks and
pre-encoded keys. The integer prototype also stays out because one adapter
returned extra default values on that fixture.

Dictionary was fastest for exact hits and used the least memory.
PrefixLookup was fastest for both prefix sizes. Among the three prefix
indexes, RadixForge had the lowest median build time and retained the
least managed memory. It replaced 5,000 keys faster than KTrie. Its
iterators allocated 568 B for 50 paths and 872 B for 5,000 paths.
PrefixLookup recorded no allocation for either query.

### Ordinal substring counts

Each query counts matches in the same 100,000 strings. The index is already
built. The scan uses `string.Contains` with `StringComparison.Ordinal`.

| Ordinal count | Matches | RadixForge (µs) | Direct scan (µs) |
| --- | ---: | ---: | ---: |
| Rare literal | 1 | 1.859 | 1,052 |
| 1% of rows | 1,000 | 24.55 | 843.3 |
| 9% of rows | 9,000 | 120.5 | 873.3 |
| Broad literal | 100,000 | 1,136 | 1,135 |
| Two code units | 100,000 | 805.8 | 658.6 |

Short needles and matches spread across most records can favor scanning.
The 9% query matches exactly 9,000 strings. The previous report labelled
this same query 10%.

### Changes since 10.6.0

These measurements compare the same RadixForge operations in both versions.
The removal workload starts with 16,384 different string IDs under one key.
Each drain includes all automatic replay work. The dense substring tests use
262,145 strings. They measure one-result searches and a missing trigram
after 4,095 pending additions have been removed. The key-hit tests rotate
through 16,384 keys with ordinal case-insensitive matching. B denotes
managed bytes allocated per measured operation.

| Workload | 10.6.0 | 10.7.0 | Time change | Previous B | Current B |
| --- | ---: | ---: | ---: | ---: | ---: |
| Direct, newest first (ms) | 431.0 | 9.699 | -97.7% | 0 | 0 |
| Direct, oldest first (ms) | 35.03 | 32.88 | -6.1% | 0 | 0 |
| Direct, random order (ms) | 261.7 | 222.8 | -14.9% | 0 | 0 |
| Buffered, newest first (ms) | 467.2 | 19.52 | -95.8% | 2,069,016 | 2,068,736 |
| Buffered, oldest first (ms) | 40.76 | 15.46 | -62.1% | 2,069,016 | 2,068,736 |
| Buffered, random order (ms) | 272.1 | 18.99 | -93.0% | 2,069,016 | 2,613,888 |
| Replace one random ID (µs) | 47.90 | 37.14 | -22.5% | 0 | 0 |
| Match at the start (ns) | 6,262 | 83.52 | -98.7% | 1 | 0 |
| Match at the end (µs) | 5.636 | 5.579 | -1.0% | 1 | 0 |
| Candidates but no match (ms) | 1.875 | 1.930 | +3.0% | 128 | 0 |
| Missing gram after drain (ns) | 2,877 | 14.03 | -99.5% | 0 | 0 |
| ASCII key hit (ns) | 180.2 | 188.9 | +4.9% | 0 | 0 |
| Multilingual key hit (ns) | 354.6 | 185.9 | -47.6% | 0 | 0 |

A buffered drain in random order used about 532 KiB more temporary
memory for the 16,384-ID batch. Direct removal can still shift many
values. Early hits and missing trigrams after a drain saw the biggest
time reductions. The median time increased for ASCII hits and for a
substring with candidates but no match. The run ranges overlap for
both, so neither is a demonstrated improvement.

### How to read the numbers

Lower is better. Times are medians of the mean times from three independent
BenchmarkDotNet passes on a Windows 10 workstation with a Ryzen 9 3950X
and .NET 10.0.14. Each operation ran on a single client. Build, replacement
and removal batches have short iterations and are directional. Retained
bytes estimate the extra live managed memory with the input already held.
Results depend on the key distribution, result count and query API.

See the [methods, allocation costs and variation](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/PRODUCTION-BENCHMARKS.md),
[per-run data](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/benchmarks/10.7.0/timings.csv),
[retained-memory samples](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/benchmarks/10.7.0/retained.csv) and
[substring measurements](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/SUBSTRING-INDEX-BENCHMARKS.md).
The [range guide](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/range-search.md) covers ordered queries.

## Architecture

`RadixIndex` and `AdaptiveGramIndex` share lifecycle goals but use different
structures for different query shapes.

Keys are encoded into canonical bytes and stored in one path-compressed
adaptive radix tree. A node stores a shared byte segment instead of one object
per character. As a node grows, its child count determines when it moves
to a larger layout.

```text
0 children -> no child allocation
1..4       -> Node4
5..16      -> Node16
17..48     -> Node48
49..256    -> Node256
```

Shrinking follows different thresholds. Node256 shrinks at 36 children,
Node48 at 12, and Node16 at 3. This reduces repeated allocations when
keys come and go near a boundary. A recently shrunken branch can retain
more capacity than a newly built branch with the same child count.

A one-value terminal stores its value inline. It allocates a value list only
when a second value is added. Every node maintains its visible subtree value
count, making `CountExact` and `CountByPrefix` independent of the number of
returned values after the key path is found.

Path splitting, pruning, and merging are iterative. Very long keys and deeply
shared paths do not rely on recursive mutation or compaction. Prefix visitors
use pooled traversal storage and do not box per-node enumerators.

Typical costs are:

| Operation | Cost |
|---|---|
| Exact lookup/count | proportional to encoded key length |
| Prefix count | encoded prefix length |
| Prefix visit/snapshot | prefix length plus visited values/nodes |
| Add/remove | encoded key length plus local child/value maintenance |

The substring index builds immutable trigram posting segments. Sparse
grams use sorted local document slots and dense grams use managed bitmap words.
For longer queries it selects up to 64 trigrams and verifies candidates
against the full text. The window budget keeps planning memory bounded
without limiting query length.
Upserts and tombstones are immediately visible. Compaction chooses between
patching affected postings and rebuilding the segment. The default is
synchronous. Set `AdaptiveGramIndexOptions.CompactInBackground` to enable
automatic background work or call `await index.CompactAsync()` explicitly.
See [background compaction](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/substring-search.md#background-compaction)
for write limits, failure handling and memory requirements.

## Built-in key codecs

`RadixKeyCodecs` supplies reusable, thread-safe codecs for:

- ordinal and ordinal-ignore-case .NET strings;
- `byte[]` and `ReadOnlyMemory<byte>`;
- `byte`, `sbyte`, and `char`;
- signed and unsigned 16-, 32-, and 64-bit integers.

```csharp
using var ids = new RadixIndex<int, Customer>(RadixKeyCodecs.Int32);

ids.Add(-20, minusTwenty);
ids.Add(42, fortyTwo);

Customer result = ids.FindExact<List<Customer>>(42).Single();
```

Integer codecs flip the sign bit where required and write most-significant
bytes first. Lexicographic encoded order therefore matches natural integer
order. A numeric prefix is a high-byte partition, not a decimal-text prefix:

```csharp
// Match values sharing the first encoded byte with zero.
int partitionCount = ids.CountByPrefix(0, encodedPrefixLength: 1);

// A zero-byte prefix visits the whole numeric index in encoded key order.
IReadOnlyList<Customer> all = ids.FindByPrefix<List<Customer>>(0, encodedPrefixLength: 0);
```

## String correctness

`RadixKeyCodecs.Utf16Ordinal` writes each UTF-16 code unit big-endian. This is
intentional:

- every possible .NET string, including unpaired surrogates, is preserved;
- byte equality equals `StringComparison.Ordinal` equality;
- byte ordering equals .NET ordinal UTF-16 ordering;
- a string prefix remains an encoded-byte prefix.

UTF-8 is not the default because strict UTF-8 cannot represent unpaired
surrogates and its scalar ordering differs from UTF-16 ordinal ordering around
the BMP/supplementary boundary.

`Utf16OrdinalIgnoreCase` follows the active runtime's ordinal comparison.
Case equivalence for final sigma and supplementary-plane letters can differ
between .NET globalization modes. A 16 KiB table
shared by the indexes remembers verified non-ASCII character mappings.
It retains no keys. Collisions trigger a fresh comparison. Supplementary
pairs and unpaired surrogates bypass the table.

## Custom key types

Implement `IRadixKeyCodec<TKey>` when a domain key has a stable binary form:

```csharp
using System.Buffers.Binary;

public sealed class TenantDocumentCodec : IRadixKeyCodec<TenantDocumentKey>
{
    public int GetEncodedLength(TenantDocumentKey key) => 8;

    public int Encode(TenantDocumentKey key, Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt32BigEndian(destination, key.TenantId);
        BinaryPrimitives.WriteUInt32BigEndian(destination[4..], key.DocumentId);
        return 8;
    }
}

public readonly record struct TenantDocumentKey(uint TenantId, uint DocumentId);
```

A codec must be deterministic and thread-safe, report its exact output length,
and write exactly that many bytes. Equal application keys must have identical
encodings. Prefix and ordering operations are meaningful only when the codec's
byte layout preserves the relationship required by the application.

## Multi-value and duplicate behavior

`Add` always adds one value. The same key/value pair may be added more than
once. `Remove(key, value)` removes one visible match according to the supplied
item equality comparer:

```csharp
using var byEmail = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16OrdinalIgnoreCase,
    itemEqualityComparer: PersonIdComparer.Instance);
```

The optional item comparer globally sorts snapshot results. Without one,
terminal values preserve insertion order and prefix traversal follows encoded
key order. Equality and ordering comparers must remain stable while values are
indexed.

The index stores strong references to values. Index stable IDs instead of full
objects when another store should own object lifetime.

## Query APIs

Snapshots copy matching references under a read lock and remain valid after
later mutation:

```csharp
TCollection FindExact<TCollection>(TKey key);
TCollection FindByPrefix<TCollection>(TKey prefix);
TCollection FindByPrefix<TCollection>(TKey key, int encodedPrefixLength);
```

Counts do not materialize results:

```csharp
int CountExact(TKey key);
int CountByPrefix(TKey prefix);
int CountByPrefix(TKey key, int encodedPrefixLength);
```

Visitors avoid a result collection on the direct-mode fast path:

```csharp
int VisitExact(TKey key, Action<TItem> visitor);
int VisitByPrefix(TKey prefix, Action<TItem> visitor);
```

With no item comparer, direct-mode visitors allocate no managed memory in the
measured workloads. On that fast path, the callback runs under the read lock
and must not mutate the same index. Buffered mode and a configured item comparer
take a visible snapshot first, then invoke the callback after releasing the lock.

Lazy enumeration also holds a read lock until completion or disposal:

```csharp
IEnumerable<TItem> EnumerateExact(TKey key);
IEnumerable<TItem> EnumerateByPrefix(TKey prefix);
```

Prefer snapshots for ordinary application code. Use visitors for hot aggregate
paths and lazy enumeration only when the caller tightly controls enumerator
lifetime.

## Mutation modes

Direct mode is the `RadixIndex` default and applies writes immediately:

```csharp
using var index = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16Ordinal,
    new RadixIndexOptions { MutationMode = RadixIndexMutationMode.Direct });
```

Buffered mode maintains a main tree, addition overlay, and removal tombstones:

```text
visible = main - removals + additions
```

```csharp
using var buffered = new RadixIndex<string, Person>(
    RadixKeyCodecs.Utf16Ordinal,
    new RadixIndexOptions
    {
        MutationMode = RadixIndexMutationMode.Buffered,
        AutomaticCompactionThreshold = 20_000 // zero means explicit only
    });

RadixIndexCompactionResult compacted = buffered.Compact();
```

Buffered mode is useful when overlay behavior is desirable, but direct mode
has lower steady-state complexity and does not retain tombstones. The default
automatic threshold is 4,096 pending operations.

`AddRange` encodes its complete input before taking the write lock. An exception
from source enumeration or encoding therefore does not leave a partial batch.

## Concurrency and lifetime

One `ReaderWriterLockSlim` protects each index.

- Counts, snapshots, visitors, and lazy queries take a read lock.
- Mutations take a write lock. The substring index allows readers during
  [compaction](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/substring-search.md#concurrency-and-lifetime) and takes
  the write lock to publish the replacement.
- The caller is responsible for the thread safety of returned values.
- Codecs and comparers must be safe for the calling pattern.

`Dispose` is idempotent, clears strong references, and causes later operations
to throw `ObjectDisposedException`. Do not dispose an index while a lazy
enumerator is active.

## Validation

The release gate covers the following areas.

- correctness, differential, stress, Unicode, long-key, codec, adaptive
  child-shape, substring, mutation, snapshot, disposal, and concurrency tests;
- full .NET 10 analyzers with warnings treated as errors;
- tracked public API, XML documentation, deterministic builds, symbols, and
  package validation;
- isolated BenchmarkDotNet comparisons and fresh-process retained-memory
  probes;
- local package inspection and clean-consumer smoke testing.

Source and CI are hosted in the public
[ToolMaker/RadixForge](https://github.com/ToolMaker/RadixForge) repository.
For a local change, run `./eng/Test-Changed.ps1` in PowerShell 7.4 or later.
Add `-Watch` to rerun affected tests after each save. See the
[testing guide](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/CONTRIBUTING.md).
CI runs affected tests on pull requests and pushes to `main`. A matching GitHub release
starts validation, a separate library-only package build and a protected
NuGet.org publishing job. Only the validated package and matching symbols
can pass the final file checks. See the
[release checklist](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/RELEASE-CHECKLIST.md).
