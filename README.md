# RadixForge

**Concurrent, mutable, performance-oriented secondary indexes for .NET 10.**

[RadixForge](https://github.com/ToolMaker/RadixForge) was originally developed by Ernie Gunning.

**Before installing RadixForge 10.5.0**, read the
[RadixForge Source-Available License 2.4](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/LICENSE.txt).

**Compiled binaries.** Section 3A prohibits reverse engineering,
decompiling or disassembling compiled RadixForge binaries, including
modified or embedded copies, and attempts to recover source from them.
Mandatory legal rights remain protected. You may still read, modify,
build and test lawfully obtained source, use the public API and run
ordinary functional and performance tests.

Section 4A requires visible credit for public forks and public offerings
of the library itself, including modified, renamed and repackaged versions.
Private forks and products that only use the library as a component
require no public credit.

For required UI and marketing credits, you may use “Powered by
[RadixForge](https://github.com/ToolMaker/RadixForge)” with or without naming Ernie Gunning.
Required credits in READMEs, documentation and written distribution
notices still name Ernie Gunning. See [both options](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/docs/attribution.md#what-to-display).

Section 4B permits exemptions for specific branding placements only by
separate written agreement with Ernie Gunning. Public fork and public
source repository README credits, distribution credits and notices,
and the copyright notice and full license remain required. The exemption
grants no hosting permission. See the
[product-page example](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/docs/attribution.md#example-of-an-approved-product-page-exemption).
RadixForge 10.4.0 retains [License 2.3](https://github.com/ToolMaker/RadixForge/blob/v10.4.0/LICENSE.txt).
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

IReadOnlyList<Person> exact = names.FindExact("Ernie"); // two values
IReadOnlyList<Person> prefix = names.FindByPrefix("Er"); // three values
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

IReadOnlyList<int> matches = descriptions.FindContaining("memory"); // [101]
int count = descriptions.CountContaining("index");

descriptions.Upsert(101, "Updated searchable text");
descriptions.Remove(102);
```

RadixForge 10.5.0 targets .NET 10 (`net10.0`). The major version
matches the .NET target. The public API is unchanged from 1.2.0.

```powershell
dotnet add package RadixForge --version 10.5.0
```

## Credit on public forks and offerings

Under [section 4A](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/LICENSE.txt), use either line for required
UI and marketing credits, including product pages and listings.

- Powered by [RadixForge](https://github.com/ToolMaker/RadixForge)
- Powered by [RadixForge](https://github.com/ToolMaker/RadixForge), originally developed by Ernie Gunning.

Use the full credit in public fork and source repository READMEs,
documentation and written distribution credits. Link the project name
where possible and include the full URL elsewhere. Preserve the copyright
notice and full license. Private forks and ordinary apps using RadixForge
as a component need no public credit.

Choosing the shorter line needs no exemption. Omitting required branding
under section 4B still requires a separate written agreement. Neither
credit nor an exemption grants hosting permission. See the
[examples](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/docs/attribution.md). For 10.3.0 follow the
[License 2.2 examples](https://github.com/ToolMaker/RadixForge/blob/v10.3.0/docs/attribution.md).

## Using RadixForge in the cloud

| Example | Default under License 2.4 |
|---|---|
| Run a private index on your own servers or any cloud provider | Permitted |
| Search a product catalog inside a paid SaaS application | Permitted |
| Embed the index in a database or distribute it with a proprietary application | Permitted with the copyright notice and license |
| Offer a hosted RadixForge index API to customers, including under another name | Requires a separate written license from Ernie Gunning. A public offering also needs credit. |

If you distribute copies or substantial portions, include the copyright
notice and full license from `LICENSE.txt` in the package. You can keep
your application's source private. Releases 10.0.0 to 10.4.0 retain
their original terms. Versions through 1.2.0 retain their
[MIT license](https://github.com/ToolMaker/RadixForge/blob/v1.2.0/LICENSE).

## Documentation

Start with the guide that matches what you are building:

| Perspective | Guide |
|---|---|
| New user | [Installation, first index, and core concepts](docs/getting-started.md) |
| Application developer | [String prefixes, autocomplete, commands, and routes](docs/string-search.md) |
| Literal text-search developer | [Ordinal contains and substring indexing](docs/substring-search.md) |
| Database or domain developer | [Mutable multi-value secondary indexes](docs/secondary-indexes.md) |
| Systems developer | [Integer partitions, bytes, and binary key spaces](docs/numeric-and-binary-keys.md) |
| Query/index developer | [Ordered range counts, snapshots, and visitors](docs/range-search.md) |
| Library integrator | [Custom codecs for domain-specific keys](docs/custom-codecs.md) |
| State owner | [Direct/buffered mutation, compaction, and lifetime](docs/mutation-and-lifecycle.md) |
| Concurrent or low-allocation caller | [Snapshots, visitors, lazy enumeration, and locks](docs/concurrency-and-query-shapes.md) |
| Performance engineer | [Choosing RadixForge and interpreting the benchmarks](docs/performance-and-selection.md) |
| API user | [Public API cheat sheet](docs/api-cheat-sheet.md) |

The [documentation index](docs/README.md) also provides a task-oriented route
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

## Measured performance

### Radix exact and prefix index

The following results use 50,000 distinct ordinal string keys with one `int`
per key on .NET 10.0.9. They compare the production `RadixIndex` API with the
pinned NuGet packages PrefixLookup 0.1.17 and KTrie 3.0.1. Lower is better.

| Operation | Production radix | PrefixLookup | KTrie |
|---|---:|---:|---:|
| Exact count hit | 304.6 ns | 241.7 ns | 389.1 ns |
| Visit prefix, 50 values | **672.5 ns** | 843.1 ns | 5,437 ns |
| Visit prefix, 5,000 values | **55.72 µs** | 64.93 µs | 880.05 µs |
| Build 50,000 values | **12.23 ms** | 28.67 ms | 110.65 ms |
| Build allocation | **9.0 MB** | 16.73 MB | 47.08 MB |
| Retained memory per value | **171.2 B** | 225.6 B | 925.0 B |
| Replace 5,000 values | **2.91 ms** | no removal API tested | 20.09 ms |
| Replacement allocation | **1.21 MB** | n/a | 10.07 MB |

The radix visitor allocated no managed memory in either measured prefix
workload. PrefixLookup remains about 21% faster for this exact one-value hit;
`Dictionary<string,int>` measured 17.8 ns and remains the correct exact-only
control. The production feature layers also make the radix slower than the
minimal architecture prototype, which is why both sets of numbers remain in
the repository.

### Adaptive ordinal substring index

On a separate 100,000-string .NET 10.0.9 workload, the production
`CountContaining` path measured:

| Query shape | Adaptive grams | Direct ordinal scan | Relative time |
|---|---:|---:|---:|
| Rare literal | **4.21 µs** | 953.27 µs | **0.4%** |
| 1% matches | **27.25 µs** | 678.56 µs | **4.0%** |
| 10% matches | **98.83 µs** | 735.55 µs | **13%** |
| Two UTF-16 code units | 600.3 µs | **592.2 µs** | 101% |

These measurements describe the 1.1.0 release. The current implementation
uses the posting directly for a three-code-unit needle. Longer needles can
fall back to a scan when the candidate set is dense. All searches preserve
`StringComparison.Ordinal` semantics.
See [the complete substring benchmark record](SUBSTRING-INDEX-BENCHMARKS.md).

These measurements are not universal promises. Key distribution, result size,
codec cost, value multiplicity, mutation pattern, CPU, runtime, and query API
all matter. See [PRODUCTION-BENCHMARKS.md](PRODUCTION-BENCHMARKS.md) for the
methodology and reproduction commands.

Ordered range queries are part of the production API; see
[the range guide](docs/range-search.md). The supporting architecture research
is documented in [RANGE-INDEX-POC.md](RANGE-INDEX-POC.md), and the
production-shaped InterfaceDB selection work is in
[INTERFACEDB-RANGE-MANAGER-POC.md](INTERFACEDB-RANGE-MANAGER-POC.md).
The contains-index architecture and package benchmark are documented in
[SUBSTRING-INDEX-BENCHMARKS.md](SUBSTRING-INDEX-BENCHMARKS.md).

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
See [background compaction](docs/substring-search.md#background-compaction)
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

Customer result = ids.FindExact(42).Single();
```

Integer codecs flip the sign bit where required and write most-significant
bytes first. Lexicographic encoded order therefore matches natural integer
order. A numeric prefix is a high-byte partition, not a decimal-text prefix:

```csharp
// Match values sharing the first encoded byte with zero.
int partitionCount = ids.CountByPrefix(0, encodedPrefixLength: 1);

// A zero-byte prefix visits the whole numeric index in encoded key order.
IReadOnlyList<Customer> all = ids.FindByPrefix(0, encodedPrefixLength: 0);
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

`Utf16OrdinalIgnoreCase` uses the runtime-compatible ordinal equivalence model,
including Greek sigma and supplementary-plane case pairs. It is not
culture-sensitive search.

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
IReadOnlyList<TItem> FindExact(TKey key);
IReadOnlyList<TItem> FindByPrefix(TKey prefix);
IReadOnlyList<TItem> FindByPrefix(TKey key, int encodedPrefixLength);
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
  [compaction](docs/substring-search.md#concurrency-and-lifetime) and takes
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
- same-process BenchmarkDotNet comparisons and fresh-process retained-memory
  probes;
- local package inspection and clean-consumer smoke testing.

Source and CI are hosted in the public
[ToolMaker/RadixForge](https://github.com/ToolMaker/RadixForge) repository.
For a local change, run `./eng/Test-Changed.ps1` in PowerShell 7.4 or later.
Add `-Watch` to rerun affected tests after each save. See the
[testing guide](https://github.com/ToolMaker/RadixForge/blob/main/CONTRIBUTING.md).
CI runs affected tests on pull requests and pushes to `main`. A matching GitHub release
starts validation, a separate library-only package build and a protected
NuGet.org publishing job. Only the validated package and matching symbols
can pass the final file checks. See the
[release checklist](https://github.com/ToolMaker/RadixForge/blob/main/RELEASE-CHECKLIST.md).
