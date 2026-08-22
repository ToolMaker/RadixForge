# InterfaceDB range-index package comparison

Status: benchmark-only research on `codex/interface-range-manager-poc`. The
production RadixForge API, package, and InterfaceDB routing were not changed.

## Decision

Do not add an external range-collection dependency to InterfaceDB. No package
won across count estimation, range materialization, mutation, construction,
and retained memory.

Use three implementations behind one typed InterfaceDB range-index contract:

1. `SortedList<TValue, HashSet<string>>` buckets for at most 1,024 distinct
   values.
2. RadixForge direct mode for mutable indexes with at least 4,096 distinct
   values.
3. A packed sorted snapshot with a bounded mutation delta for explicitly
   read-mostly indexes with at least 4,096 distinct values.

Treat 1,025 through 4,095 distinct values as a hysteresis band: retain an
existing manager until a controlled rebuild, and use the declared workload
when first building an index in that band: RadixForge for `Mutable`, packed for
`ReadMostly`, or sorted buckets for a known bucketed field such as an enum. This
avoids migration thrashing and does not claim an exact crossover that the
measurements cannot establish.

Keep equality lookups in InterfaceDB's dictionary. Range indexing is not a
replacement for the exact index.

## Packages investigated

The production-shaped adapters benchmarked these packages:

- [C5 3.0.0](https://www.nuget.org/packages/C5/3.0.0), using `TreeSet<T>` and
  its logarithmic rank/count operations;
- [Kaos.Collections 4.1.0](https://www.nuget.org/packages/Kaos.Collections/4.1.0),
  using the order-statistic B+ tree-backed `RankedSet<T>`;
- [DevAM.BTree 4.0.0](https://www.nuget.org/packages/DevAM.BTree/4.0.0), using
  an in-memory B+ tree;
- [DevAM.LargeCollections 9.0.0](https://www.nuget.org/packages/DevAM.LargeCollections),
  using its .NET 10, struct-comparer `LargeBPlusTree`;
- [Akade.IndexedSet 1.5.0](https://www.nuget.org/packages/Akade.IndexedSet/1.5.0),
  using its range index.

The controls were the proposed sorted buckets, RadixForge direct mode, and the
packed snapshot/delta prototype. Every implementation stored the same 50,000
`(numeric value, physical record ID)` relationships and returned the same
`HashSet<string>` candidate set.

Disk-backed engines such as BPlusTree.Core and BTreePlus were screened out.
They solve persistent storage and transaction problems rather than the hot
in-memory secondary-index layer being selected here. C# `Index` and `Range`
also describe collection slices; they do not maintain a searchable index.

## High-cardinality results

The table uses 50,000 records with 50,000 distinct values. Read and memory
figures are for a compacted index. Mutation replaces 1,000 existing records.
Lower is better.

| Manager | Selective estimate | Broad estimate | Selective search | Broad search | Replace 1,000 | Retained bytes/record |
|---|---:|---:|---:|---:|---:|---:|
| Sorted buckets | 152.49 ns | 18.20 us | 1.468 us | 359.54 us | 6.517 ms | 191.73 B |
| RadixForge direct | 197.07 ns | 329.03 ns | 3.584 us | 188.21 us | **0.445 ms** | 112.82 B |
| Packed snapshot | **29.29 ns** | **27.79 ns** | **0.690 us** | **112.38 us** | 0.675 ms | **16.01 B** |
| C5 | 65.28 ns | 66.06 ns | 1.631 us | 246.33 us | 0.533 ms | 72.03 B |
| Kaos ranked set | 89.55 ns | 184.22 ns | 1.693 us | 195.25 us | 0.715 ms | 22.18 B |
| DevAM B+ tree | 454.25 ns | 34.63 us | 1.423 us | 251.77 us | 0.767 ms | 35.51 B |
| DevAM LargeBPlusTree | 108.35 ns | 5.706 us | 1.406 us | 217.70 us | 2.101 ms | 32.99 B |
| Akade IndexedSet | 355.59 ns | 25.30 us | 1.590 us | 280.52 us | 19.87 ms | 124.79 B |

The result set dominates search allocation, but iterator behavior still
matters. RadixForge, packed, C5, and Kaos allocated about 117 KB for the broad
result. Both DevAM adapters and Akade allocated about 323 KB. The newer DevAM
tree built in 18.08 ms and retained only 33 B/record, but its output-sensitive
count and 2.10 ms mutation batch prevent it from displacing the finalists.

## Cardinality crossover

The finalist sweep used 50,000 records at 64, 256, 1,024, 4,096, 16,384, and
50,000 distinct values. The key mutation crossover was:

| Distinct values | Sorted buckets, replace 1,000 | RadixForge, replace 1,000 | Packed, replace 1,000 |
|---:|---:|---:|---:|
| 64 | **0.286 ms** | 1.608 ms | 1.120 ms |
| 256 | **0.184 ms** | 0.885 ms | 0.665 ms |
| 1,024 | **0.190 ms** | 0.493 ms | 0.736 ms |
| 4,096 | 0.250 ms | **0.219 ms** | 0.627 ms |
| 16,384 | 0.417 ms | **0.290 ms** | 1.001 ms |
| 50,000 | 6.517 ms | **0.445 ms** | 0.675 ms |

At 1,024 distinct values, sorted buckets also estimated a selective range in
49.75 ns and materialized it in 8.12 us, compared with RadixForge's 207.69 ns
and 8.78 us. At 4,096, RadixForge's broad range was 1.65 ms versus 2.13 ms for
sorted buckets, and its broad estimate was 59.41 ns versus 8.61 us. This is why
1,024 and 4,096 are sound hysteresis boundaries rather than one brittle magic
threshold.

Compacted packed snapshots were the read leader throughout the sweep. At
16,384 distinct values, broad search was 360.59 us versus RadixForge's
558.14 us and sorted buckets' 711.84 us. That advantage only applies when the
write overlay is kept small.

## Pending-delta cost

A 1,000-replacement packed delta changed the 1,024-distinct selective estimate
from 27.29 ns to 2.267 us and selective search from 7.70 us to 13.90 us. At
16,384 distinct values, the estimate changed from 28.97 ns to 2.327 us while
broad search changed from 360.59 us to 404.52 us.

For the first InterfaceDB implementation, compact a packed index at a safe
point when its delta reaches `Clamp(Ceiling(recordCount * 0.005), 16, 256)`.
That is an engineering starting limit, not a final tuning constant; production
telemetry should determine the eventual policy.

## Package conclusions

- C5 is the best external dependency if logarithmic count estimation is the
  only priority. It loses to RadixForge on high-cardinality writes and broad
  traversal and to packed snapshots on read speed and memory.
- Kaos demonstrates that an order-statistic B+ tree is architecturally useful,
  but version 4.1.0 targets .NET Standard 1.0, was last updated in 2018, and
  allocated 416 KB during the 1,000-update high-cardinality batch. It is a
  design reference, not a suitable new production dependency.
- Both DevAM trees provide efficient selective traversal, but range counting is
  output-sensitive. The newer tree is memory-efficient but 4.7x slower than
  RadixForge for the measured update batch.
- Akade is a broad indexing library rather than a focused secondary range
  structure. Its native range call also required an adapter guard when both
  bounds were outside the indexed domain to match InterfaceDB's empty-result
  semantics.

If a future single mutable structure must improve on RadixForge's memory while
preserving constant-time range counts, the next useful experiment is an owned,
.NET 10-specific rank-augmented B+ tree. That is not required for the first
InterfaceDB range manager.

## Recommended implementation order

1. Add a typed `IRangeIndex<TValue>` boundary to InterfaceDB with `Add`,
   `Remove`, `Estimate`, `Search`, and optional `Compact` operations.
2. Implement sorted buckets and route known low-cardinality fields to them.
3. Add a RadixForge adapter for mutable high-cardinality fields.
4. Add the packed snapshot/delta manager behind a `ReadMostly` workload option.
5. Add rebuild-only strategy migration with the 1,024/4,096 hysteresis band.
6. Benchmark the complete InterfaceDB query planner and transaction path before
   changing the thresholds or making packed mode automatic.

## Validation and reproduction

Environment: AMD Ryzen 9 3950X, .NET SDK 10.0.301, .NET runtime 10.0.9,
BenchmarkDotNet 0.15.8, x64 RyuJIT AVX2.

The correctness gate covers inclusive, exclusive, unbounded, empty, and
out-of-domain ranges; duplicate values; duplicate mutation; three data
cardinalities; 3,000 randomized updates; and randomized reference-model
comparisons.

```powershell
dotnet build RadixForge.sln -c Release
dotnet test RadixForge.sln -c Release --no-build
dotnet run -c Release --project RadixForge.Benchmarks -- `
  --validate-nuget-ranges

dotnet run -c Release --project RadixForge.Benchmarks -- `
  --filter "*InterfaceDbNuGetRange*"
dotnet run -c Release --project RadixForge.Benchmarks -- `
  --filter "*InterfaceDbRangeFinalist*"
dotnet run -c Release --project RadixForge.Benchmarks -- `
  --filter "*InterfaceDbLargeCollectionsRange*"

dotnet run -c Release --project RadixForge.Benchmarks -- `
  --nuget-range-memory large-collections 50000 1000
```
