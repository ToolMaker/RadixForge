# RadixForge performance harness

This project provides repeatable production, competitor, and architecture
prototype measurements for `RadixIndex<TKey,TItem>`.

It also contains the production `AdaptiveGramIndex<TItem>` contains-query
comparison and correctness validator.

Use the [10.7.0 comparison](../PRODUCTION-BENCHMARKS.md) for release
results and the exact set of timed methods. The broader harness below
also contains development experiments with different contracts.

## Correctness Gate

Run the complete Release gate before recording performance:

```powershell
dotnet build RadixForge.sln -c Release
dotnet test RadixForge.sln `
  -c Release --no-build
```

The suite covers ordinary exact/prefix behavior, overlays and compaction,
duplicate values, comparers, case-insensitive branches, snapshots and lazy
enumeration, randomized reference-model comparison, high fan-in, source
failure atomicity, UTF-16 surrogate paths, deep shared paths, adaptive child
promotion/demotion, and deterministic concurrent mutation/read workloads.

## BenchmarkDotNet

Run every benchmark:

```powershell
$env:RADIX_FORGE_BENCHMARK_ARTIFACTS = `
  "$PWD\BenchmarkDotNet.Artifacts\baseline-original"
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*"
```

Run one benchmark group:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*QueryBenchmarks*"
```

The harness covers:

- 10,000 and 50,000-entry build and compaction;
- exact hits and misses;
- prefixes returning 50, 5,000, and 50,000 items;
- pending additions, compacted additions, and removals;
- complete property-value replacement;
- 10,000 physical keys sharing one property value;
- reverse-ordered tombstone removal and compaction.

## Adaptive substring index

Validate production contains semantics before timing:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --validate-grams
```

Compare compacted `CountContaining` queries with direct ordinal scans over
100,000 strings:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*AdaptiveGramIndexBenchmarks*"
```

The matrix includes a rare literal, 1% and 9% cardinality, a universal broad
literal, and a two-code-unit scan fallback. Results are recorded in
[`SUBSTRING-INDEX-BENCHMARKS.md`](../SUBSTRING-INDEX-BENCHMARKS.md).

The experimental range groups compare RadixForge order-statistic counts and
bounded visitors with the current full `SortedDictionary` scan, a
binary-bounded `SortedList`, `SortedSet.GetViewBetween`, and a packed sorted
array. Validate adapters before timing:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --validate-ranges

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*Range*Benchmarks*"
```

For retained memory, run each range implementation in a fresh process:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --range-memory radix-forge-direct
```

Other accepted names are `sorted-dictionary`, `sorted-list`, `sorted-set`,
and `packed-array`.

## Competitive Validation

The release uses 50,000 unique ordinal string keys. Each maps to a string
storage path. The validator checks all keys, the complete set of paths for
each prefix and every mapping after replacement. It runs outside the timed
iterations. The exact methods read a path for every hit. The prefix methods
enumerate paths and consume the same two ID digits from each. No filter
changes the output of any adapter.

The original integer prototype is a different workload. PrefixLookup
0.1.17 returned extra default values when enumerating the positive integer
IDs. A sum alone missed them. The validator reports that observation, and
the harness omits the affected integer prefix timings. Visitor, count-only
and pre-encoded experiments are also outside the release comparison.

These commands run the wider groups, including controls and other settings.

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*CompetitiveReadBenchmarks*"

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*CompetitiveBuildBenchmarks*"

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*CompetitiveMutationBenchmarks*"
```

Validate that every adapter returns the expected exact/prefix results before
timing it:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --validate-competitors
```

The competitors are KTrie 3.0.1 and PrefixLookup 0.1.17. Dictionary, sorted
array, and list scan controls show when a trie is not the appropriate data
structure. KTrie's ignore-case adapter is ASCII-only and is used only with the
ASCII benchmark dataset. PrefixLookup has no removal benchmark because its
public API does not expose removal.

## Retained Managed Memory

BenchmarkDotNet reports allocation throughput, not retained graph size. Run
the deterministic retained-memory probes separately:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --retained-memory all
```

Run each scenario in a fresh process when recording a release baseline:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --retained-memory build

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --retained-memory churn
```

Competitive retained-memory implementations are also run in separate fresh
processes:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --competitive-memory radix-forge-direct

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --competitive-memory ktrie

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --competitive-memory prefix-lookup
```

Other accepted implementation names are `radix-forge-buffered`,
`dictionary`, and `sorted-array`.

## Architecture Prototypes

The isolated prototypes compare a path-compressed character radix, a
path-compressed adaptive byte radix, and a compressed Patricia/crit-bit tree.
They remain benchmark-only references. The adaptive-byte design has now been
productionized; the minimal prototype is retained to quantify the cost of
thread safety, generic/multi-value terminals, public codecs, and lifecycle
semantics.

Validate exact, prefix, replacement, removal, ordering, codec edge cases, and
all benchmark checksums:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --validate-prototypes
```

Run the string comparison groups:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*PrototypeStringReadBenchmarks*"

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*PrototypeBuildBenchmarks*"

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*PrototypeMutationBenchmarks*"
```

Run numeric and JIT/disassembly groups:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*PrototypeNumeric*"

dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --filter "*PrototypeHotPathBenchmarks*"
```

Record retained managed memory in a fresh process per implementation:

```powershell
dotnet run -c Release --project `
  RadixForge.Benchmarks -- `
  --prototype-memory byte-radix-utf16
```

Accepted names are `radix-forge`, `path-compressed-char`,
`byte-radix-utf8`, `byte-radix-utf16`, `patricia-utf8`, `prefix-lookup`,
`ktrie`, and `dictionary`. Results and the architecture decision are in
`..\PROTOTYPE-ARCHITECTURE-RESULTS.md`.

## Baseline Rules

1. Run the Release test suite first.
2. Record the production source SHA-256.
3. Use the same machine, runtime, power plan, and benchmark arguments.
4. Save baseline and optimized artifacts in different directories.
5. Never add timing assertions to correctness tests.
6. Compare latency, allocation, retained memory, and correctness together.

The frozen original and accepted optimized measurements are recorded in
`..\PERFORMANCE-BASELINE.md`; remaining work is tracked in
`..\PERFORMANCE-ROADMAP.md`.
