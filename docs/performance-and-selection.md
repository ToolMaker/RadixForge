# Performance and collection selection

RadixForge provides focused exact/prefix/range and literal-substring indexes.
Neither should be presented as a universally faster collection.

## Choosing an index for your workload

Dictionary was fastest for exact hits and used the least memory.
PrefixLookup was fastest for both prefix sizes. Among the three prefix
indexes, RadixForge had the lowest median build time and retained the
least managed memory. It replaced 5,000 keys faster than KTrie. Its
iterators allocated 568 B for 50 paths and 872 B for 5,000 paths.
PrefixLookup recorded no allocation for either query.

The following measurements use the same 50,000 string keys and storage
paths, ordinal matching and a single caller. Exact queries retrieve one
path. Prefix queries enumerate every match. The comparison omits
operations with no equivalent. Lower is better.

| Operation | RadixForge 10.7.0 | PrefixLookup 0.1.17 | KTrie 3.0.1 | .NET Dictionary |
| --- | ---: | ---: | ---: | ---: |
| Retrieve one path (ns) | 275.5 | 207.3 | 359.9 | 42.30 |
| Enumerate 50 paths (µs) | 1.405 | 0.878 | 6.301 | — |
| Enumerate 5,000 paths (µs) | 116.9 | 69.35 | 929.9 | — |
| Build 50,000 pairs (ms) | 28.62 | 39.71 | 95.67 | 1.585 |
| Replace 5,000 keys (ms) | 3.307 | — | 6.012 | 1.140 |
| Retained bytes per pair | 171.2 | 234.6 | 925.0 | 29.3 |

Listed times are medians of three BenchmarkDotNet run means on .NET 10.0.14
x64 and Windows 10. Retention estimates exclude the pre-existing strings.
Short build and replacement iterations make those numbers directional.
Visitor and count-only APIs serve a different workload and receive no
cross-library score.

For repeated changes under the same key, the deletion order matters.
In 10.7.0, direct removal can skip the search for a unique final value.
Buffered replay handles large groups together. Deleting 16,384 IDs in
random order using buffered mutation took 18.99 ms versus 272.1 ms in
10.6.0 and used about 532 KiB more temporary memory for the batch.

Read the [full benchmark record](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/PRODUCTION-BENCHMARKS.md)
for allocation, variation, the changes since 10.6.0 and reproduction steps.

## Choose RadixForge when

- prefix lookup is a first-class operation;
- keys and indexed values change while the process is running;
- one key may map to multiple values;
- removal by key and value is required;
- count-only and low-allocation visitor APIs matter;
- typed numeric, byte, or custom key encodings are useful;
- one collection must support concurrent readers and writers.

Choose `AdaptiveGramIndex<TItem>` when:

- the query is literal ordinal `string.Contains`;
- the collection is large enough that repeated scans are material;
- one stable item identifier maps to one searchable string;
- mutations can be absorbed by a bounded overlay and periodic compaction;
- exact candidate verification, cancellation, and result limits matter.

## Choose another structure when

- **Exact-only, one value per key:** `Dictionary` or `FrozenDictionary`.
- **Immutable sorted data and range scans:** a sorted array or tree designed
  around range bounds.
- **Arbitrary numeric intervals:** a range/B-tree-oriented index.
- **Literal ordinal contains:** `AdaptiveGramIndex<TItem>`.
- **Fuzzy, tokenized, ranked, or linguistic queries:** a search engine.
- **Tiny datasets:** a list scan may be simpler and fast enough.

## Benchmark your workload

Result cardinality, common-prefix distribution, encoded key length, duplicate
frequency, codec cost, mutation rate, query API, CPU, and runtime version all
affect the result. Use the included `RadixForge.Benchmarks` project as a
starting point, but add representative application data before making a final
architecture decision.

Substring performance additionally depends on string length, trigram entropy,
needle length, candidate density, and pending-overlay size. See the
[substring benchmark record](https://github.com/ToolMaker/RadixForge/blob/v10.7.0/SUBSTRING-INDEX-BENCHMARKS.md).
