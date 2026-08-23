# Production substring-index benchmark

## Decision

RadixForge 1.1.0 productionizes the managed adaptive trigram design as
`AdaptiveGramIndex<TItem>`. It uses packed 48-bit UTF-16 trigram keys, sparse
sorted postings, managed dense bitmaps, exact ordinal verification, a mutable
overlay, tombstones, compaction, and direct-scan fallback.

The earlier architecture matrix compared Lucene.Net, LIFTI, native and managed
suffix arrays, FM indexes, bit-sliced signatures, Roaring, Aho-Corasick, and
multiple trigram layouts. The adaptive managed trigram was selected because it
gave the best overall balance for mutable literal property search without a
native or full-text dependency.

## Production query results

BenchmarkDotNet measured `CountContaining` against a direct loop using
`string.Contains(needle, StringComparison.Ordinal)`. The corpus contains
100,000 deterministic strings. The production index was compacted before each
benchmark. Lower is better.

| Query | Production adaptive index | Direct scan | Index / scan |
|---|---:|---:|---:|
| Rare literal | **4.213 µs** | 953.265 µs | **0.004** |
| 1% matches | **27.248 µs** | 678.556 µs | **0.04** |
| 10% matches | **98.831 µs** | 735.549 µs | **0.13** |
| Two UTF-16 code units | 600.3 µs | **592.2 µs** | 1.01 |
| Universal/broad gram | 1,133.6 µs | **798.5 µs** | 1.43 |

The rare, 1%, and 10% rows came from the complete ten-method run. The short and
broad rows were re-recorded after extracting the optimized count-scan path.
The broad scan row was noisy, but the result still documents an important
boundary: planning and locking are not free when every string matches quickly.

The count queries had no meaningful steady-state result allocation. Pooled
scratch can appear as a few amortized bytes during process-level measurements.
`FindContaining` intentionally allocates its returned snapshot.

## Environment

- Windows 10 22H2
- AMD Ryzen 9 3950X, 16 physical / 32 logical cores
- .NET SDK 10.0.301
- .NET runtime 10.0.9, x64 RyuJIT x86-64-v3
- AVX2 available
- BenchmarkDotNet 0.15.8
- one launch, three warmups, eight measured iterations

Timing is not a universal promise. String length, entropy, result cardinality,
needle position, pending overlay size, CPU, runtime, and GC mode all matter.

## Reproduce

Validate semantics first:

```powershell
dotnet run -c Release --project RadixForge.Benchmarks -- --validate-grams
```

Run the full production comparison:

```powershell
dotnet run -c Release --project RadixForge.Benchmarks -- `
  --filter "*AdaptiveGramIndexBenchmarks*"
```

## Interpretation

- Selective literals are the target workload and remain hundreds of times
  faster than scanning in this corpus.
- Moderate cardinality remains strongly favorable because postings reduce the
  number of strings sent to runtime verification.
- One- and two-code-unit needles scan by design; indexing bigrams would
  substantially increase memory for a workload that has not justified it.
- Dense candidates switch to scanning. The fallback avoids a worse posting
  intersection but cannot remove the index's lock and planning overhead.
- A query planner above RadixForge can bypass this index entirely when it
  already knows a predicate will match nearly every record.

The benchmark source is
`RadixForge.Benchmarks/AdaptiveGramIndexBenchmarks.cs`; its independent oracle
is `AdaptiveGramIndexBenchmarkValidator.cs`.
