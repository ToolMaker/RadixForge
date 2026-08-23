# Performance and collection selection

RadixForge provides focused exact/prefix/range and literal-substring indexes.
Neither should be presented as a universally faster collection.

## Measured position

On the recorded 50,000-key .NET 10 workload:

| Operation | RadixForge | PrefixLookup 0.1.17 | KTrie 3.0.1 |
|---|---:|---:|---:|
| Exact count hit | 304.6 ns | 241.7 ns | 389.1 ns |
| Visit prefix, 50 values | **672.5 ns** | 843.1 ns | 5,437 ns |
| Visit prefix, 5,000 values | **55.72 µs** | 64.93 µs | 880.05 µs |
| Build 50,000 | **12.23 ms** | 28.67 ms | 110.65 ms |
| Retained bytes/value | **171.2 B** | 225.6 B | 925.0 B |

`Dictionary<string,int>` measured 17.8 ns for exact lookup and remains the
right exact-only control. See
[the full benchmark record](../PRODUCTION-BENCHMARKS.md) for environment,
mutation results, methodology, and caveats.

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
[substring benchmark record](../SUBSTRING-INDEX-BENCHMARKS.md).
