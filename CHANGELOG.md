# Changelog

All notable changes to this package are documented here.

## 10.8.0 - 2027-01-01

- **Breaking .NET 10 release.** All snapshot queries now require an explicit
  collection type or factory. Rebuild code that called the former list methods.
- Use lists for repeated values, sets for distinct values or a custom writable
  collection. Counts, visitors and lazy enumeration remain available.
- C# diagnostics RF0001 and RF0002 flag immediate list copies and visitors
  whose sole purpose is to fill a new collection and return it.
- Removed application-specific range benchmarks and their package dependencies.

See the [migration guide](docs/result-collections.md).

## 10.7.0 - 2027-01-01

- Direct removal can take the last ID immediately when its frequency proves
  that it is unique. Other removals still take the first equal occurrence.
- Buffered compaction groups large sets of removals at one key. It preserves
  the order of the surviving values and updates subtree counts once per group.
- Dense substring searches requesting one result check a bounded set of
  candidates before preparing a full bitmap. Every hit still passes ordinal
  verification. Searches skip an empty pending dictionary and reuse its
  storage after a large drain.
- Ordinal-ignore-case encoding reuses verified mappings for non-ASCII BMP
  characters in a bounded, shared table. Supplementary characters and
  unpaired surrogates keep their original handling.
- Refreshed the [performance comparisons](PRODUCTION-BENCHMARKS.md). The
  unchanged substring corpus has 9,000 matches for the query formerly
  labelled 10%, because every hundredth row uses a different token.
  Cross-library reads now consume the same string paths. Validation compares
  every matching path, including duplicates. The comparison omits methods
  without equivalent results or operations.
- No changes to the public API, dependencies or [License 2.5](LICENSE.txt).

## 10.6.0 - 2027-01-01

- [License 2.5, section 4A](LICENSE.txt) allows a single readable credit
  on the offering's main landing page, including its footer. A graphical
  desktop or mobile offering without a public website can use an About
  or Credits screen. Each applicable public listing still needs credit.
- An offering using another product owned by Ernie Gunning that incorporates
  RadixForge may use that product's visible credit in the same location.
  See the [examples](docs/attribution.md#examples).
- Existing component exemptions, written notices, hosting restrictions,
  compiled software terms and written branding waivers remain in place.
  Earlier releases retain their own terms.
- No public API or indexing changes.

## 10.5.0 - 2026-12-31

- [License 2.4, section 3A](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/LICENSE.txt) prohibits reverse engineering,
  decompilation, disassembly and attempts to recover source code from
  compiled RadixForge binaries, subject to mandatory legal rights.
- Reading, modifying, building and testing lawfully obtained source,
  using the public API and running ordinary functional and performance
  tests remain permitted. The credit options, branding exemptions,
  hosting terms, API and indexing behavior are unchanged.
- Earlier releases keep their original terms.

## 10.4.0 - 2026-12-31

- [License 2.3, section 4A](https://github.com/ToolMaker/RadixForge/blob/v10.4.0/LICENSE.txt) makes Ernie Gunning's name
  optional in required UI and marketing credits. Both [credit options](https://github.com/ToolMaker/RadixForge/blob/v10.4.0/docs/attribution.md#what-to-display)
  identify RadixForge and link to the project or give its full URL.
- READMEs, documentation and written distribution credits still identify
  Ernie Gunning. Notices, hosting restrictions and section 4B exemptions
  remain unchanged. Earlier releases keep their terms.
- All 81 C# files now carry Ernie Gunning's copyright notice and a link
  to RadixForge. CI checks the headers. The API and indexing behavior
  are unchanged.

## 10.3.0 - 2026-12-31

- [License 2.2, section 4B](https://github.com/ToolMaker/RadixForge/blob/v10.3.0/LICENSE.txt) allows a limited branding exemption
  for a particular public offering only by separate written agreement with
  Ernie Gunning. Section 4A remains the default. See the
  [product-page example](https://github.com/ToolMaker/RadixForge/blob/v10.3.0/docs/attribution.md#example-of-an-approved-product-page-exemption).
- Public fork and public source repository README credit, distribution
  notices and credits, copyright and license preservation, and section 3
  hosting requirements remain in force. Earlier releases keep their terms.

## 10.2.0 - 2026-12-31

- [License 2.1, section 4A](https://github.com/ToolMaker/RadixForge/blob/v10.2.0/LICENSE.txt) requires visible credit on
  public forks and public offerings of RadixForge itself, including renamed
  distributions and separately authorized hosted services.
- Private forks and ordinary applications that only use RadixForge need no
  public marketing credit. Existing notices and hosting restrictions remain.
  See the [examples](https://github.com/ToolMaker/RadixForge/blob/v10.2.0/docs/attribution.md). Earlier releases keep their terms.

## 10.1.0 - 2026-12-31

- Read [License 2.0](https://github.com/ToolMaker/RadixForge/blob/v10.1.0/LICENSE.txt) before upgrading. Sections 5 to 9 cover
  mandatory rights, warranty and liability exclusions, testing and backups,
  a limited business indemnity, South African law and jurisdiction.
- Commercial embedding and cloud use remain permitted. A hosted or managed
  RadixForge indexing service still requires a separate written license.
- No change to existing releases, the .NET 10 target, public API or index
  behavior.

## 10.0.1 - 2026-12-31

- Corrected the copyright holder, licensor and NuGet author to Ernie Gunning.
  Version 10.0.0 used a namespace in place of the author's name.
- The permissions, hosted service restriction, public API and indexing
  behavior are unchanged.

## 10.0.0 - 2026-12-31

- The major version now follows the .NET target. The jump from 1.2.0
  to 10.0.0 keeps the same `net10.0` target, index behavior and public API.
- The [RadixForge Source-Available License 1.0](https://github.com/ToolMaker/RadixForge/blob/v10.0.0/LICENSE.txt) permits commercial
  software, SaaS and cloud deployments. Providing RadixForge itself as a
  hosted or managed indexing service requires a separate written license
  from the licensor. Releases through 1.2.0 retain their MIT terms.
- The NuGet package includes the full license as `LICENSE.txt` and
  requests license acceptance.

## 1.2.0 - 2026-12-21

### Added

- `AdaptiveGramIndex<TItem>.CompactAsync()` and optional automatic background
  compaction with bounded concurrent edits, shared work and error reporting.
- Regression tests for snapshot publication, recovery, concurrent edits,
  sparse and bitmap postings, range boundaries and compaction planning.

### Changed

- Substring compaction now estimates the cost of patching changed postings
  compared with rebuilding the segment. Consecutive replacements and appends
  can share immutable sections of a sparse posting. Single-gram counts use
  the affected span of rows when checking hidden matches.
- Readers can search during synchronous substring builds. The automatic
  threshold remains 4,096 pending entries.
- Faster single-gram and short-candidate searches, fewer allocations in
  ordinal key encoding and more efficient range traversal.
- Long ordinal searches plan at most 64 sampled trigrams and verify complete
  matches. Sparse postings can share singleton storage. Incremental compaction
  can reuse unchanged `int`, `long` and `Guid` identifiers with default equality.
- Case-insensitive UTF-16 encoding uses the caller's buffer. Buffered radix
  compaction reuses its traversal path, and batch encoding uses bounded blocks.
  Child storage shrinks below its growth thresholds.

### Fixed

- Replacement writes reserve mask and journal capacity before changing
  visibility. Capacity checks account for replacements and removed rows.
- Oversized batches waiting on a background build can proceed before a
  queued follow-up. Blocked writers distinguish shutdown from build errors.
- Trigram keys use process-randomized hashing throughout the segment lifecycle.
  Long searches poll for cancellation during intersections and verification.
- Release jobs isolate solution validation, package creation and publishing.
  The publishing job checks the exact release tag and both file hashes before
  requesting NuGet credentials.

## 1.1.0 - 2026-08-23

### Added

- `AdaptiveGramIndex<TItem>` for concurrent mutable literal ordinal substring
  search over one string per stable item.
- Packed 48-bit UTF-16 trigram keys with adaptive sorted-array and managed
  bitmap postings.
- Candidate verification with `StringComparison.Ordinal`, preserving nulls,
  combining characters, surrogate pairs, and unpaired surrogates.
- `FindContaining`, `CountContaining`, `AnyContaining`, and low-allocation
  `VisitContaining` query shapes with result limits and cancellation.
- `TryAdd`, `Upsert`, batch upsert, removal, text lookup, pending-state
  counters, explicit compaction, and bounded automatic compaction.
- Direct scan fallback for sub-trigram needles and dense candidate sets.
- Randomized differential, Unicode, mutation, compaction, capacity,
  cancellation, disposal, and concurrent reader/writer tests.
- Production BenchmarkDotNet comparison and an independent benchmark adapter
  validator in the CI and publication gates.

### Changed

- Package documentation now distinguishes radix exact/prefix/range lookup from
  adaptive literal substring lookup.
- Package metadata and clean-consumer validation cover the new index family.

## 1.0.0 - 2026-08-23

### Added

- `RadixKeyRange<TKey>` and inferred range factories for inclusive, exclusive,
  bounded, and unbounded ordered key intervals.
- `CountInRange`, `FindInRange`, and `VisitInRange` APIs.
- Allocation-free direct-mode range visitors and subtree-count-assisted range
  estimates.
- Differential range tests covering boundaries, duplicate values, buffered
  overlays, custom ordered codecs, and randomized mutations.
- Production-shaped InterfaceDB range-manager benchmarks against sorted
  buckets, packed snapshots, C5, Kaos, DevAM, LargeCollections, and Akade.

### Changed

- The codec contract now explicitly states that lexicographic encoded order
  defines range order.
- Package documentation and clean-consumer validation now include ordered
  range queries.
- The package is now released under a stable semantic-versioning contract.

## 0.1.0-preview.1 - 2026-08-22

### Added

- The RadixForge package, assembly, namespace, solution, project, test, and
  benchmark identity.
- Audience-oriented guides for string search, secondary indexes, numeric and
  binary keys, custom codecs, mutation, concurrency, and collection selection.
- A production `RadixIndex<TKey,TItem>` API over one codec-driven adaptive
  byte-radix engine.
- `IRadixKeyCodec<TKey>` and built-in codecs for ordinal/ordinal-ignore-case
  strings, byte sequences, characters, and signed/unsigned fixed-width
  integers.
- Encoded-prefix-length overloads for numeric and composite high-byte
  partitions.
- Allocation-free direct-mode `VisitExact` and `VisitByPrefix` queries in the
  measured no-item-comparer workloads.
- Concurrent multi-value exact and prefix queries.
- Buffered and direct mutation modes.
- Bounded automatic compaction with observable pending counts.
- Ordinal and ordinal-ignore-case key comparison.
- Snapshot, lazy enumeration, and allocation-free count APIs.
- Iterative path splitting, removal, path merging, and compaction for very deep
  shared keys.
- .NET 10 package assets, XML documentation, symbols, package
  validation, and public API tracking.
- Benchmark-only path-compressed character, adaptive byte-radix, and
  Patricia/crit-bit prototypes with canonical UTF-16, UTF-8, and integer
  codecs, differential validation, retained-memory probes, and JIT inspection.
- Final production benchmarks against PrefixLookup 0.1.17, KTrie 3.0.1,
  dictionary, and the minimal architecture prototypes.

### Fixed

- Replaced the character-per-node production tree with path-compressed
  Node4/16/48/256 adaptive byte storage.
- Inlined one-value terminals and removed boxed per-node value enumeration,
  reducing retained memory and eliminating result-count-proportional visitor
  allocation.
- Case-insensitive add, remove, exact, and prefix operations now use one
  consistent ordinal-ignore-case equivalence model.
- Greek sigma variants and supplementary-plane case pairs match correctly,
  while non-ASCII lookalikes do not fold into ASCII.
- Compaction no longer risks process-terminating recursion on deep keys.
- Repeated disposal is safe and post-disposal operations fail consistently.
- Failed terminal insertion rolls back the inserted list value and any newly
  created branch.

### Removed

- The pre-release string-only compatibility façade and its historical naming;
  `RadixIndex<TKey,TItem>` is the single public collection API.
