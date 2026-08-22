# InterfaceDB range-manager proof of concept

Status: benchmark-only follow-up on `codex/interface-range-manager-poc`. No
InterfaceDB production routing or public RadixForge API was changed.

The package comparison and completed cardinality sweep are documented in
[`INTERFACEDB-RANGE-NUGET-BENCHMARKS.md`](INTERFACEDB-RANGE-NUGET-BENCHMARKS.md).

## Decision

Do not turn `RadixIndex<TKey,TItem>` into a universal range-index mode.
InterfaceDB has materially different range workloads, and one structure does
not win all of them.

Use a range-manager abstraction in InterfaceDB with these implementations:

1. `SortedList<TValue, HashSet<string>>` for low-cardinality, bucket-heavy
   values such as `Age`. It uses only .NET collections, is inexpensive to
   build and update when the set of distinct values is small, and gives binary
   range bounds.
2. RadixForge direct mode for mutable, high-cardinality values. It provides the
   best measured balance of build, mutation, bounded count, and bounded search
   when most records have distinct values.
3. A packed sorted snapshot with small add/remove deltas only for explicitly
   read-mostly or immutable indexes. It has the fastest compacted reads and the
   lowest retained memory, but pending deltas and compaction add write cost.

Keep exact lookup in the existing `Dictionary` path. Exact lookup is a separate
problem and should not be routed through any of these range structures.

The packed snapshot should remain an InterfaceDB/internal experiment for now.
If it later becomes a public collection, expose it as a separate type rather
than another `RadixIndex` mutation mode.

## What was measured

Every manager stored the same production-shaped relationship:

```text
numeric property value -> physical record IDs
```

The source contained 50,000 records and string physical keys. Two cardinality
shapes were measured:

- 42 distinct values, matching InterfaceDB's current benchmark age generator
  (`Random.Next(18, 60)`), with roughly 1,190 IDs per value;
- 50,000 distinct values, representing timestamps, sequence values, and other
  high-cardinality numeric properties.

The selective query returned about 2,381 records in the age shape and 50
records in the distinct-value shape. The broad query returned about 25,000 and
5,000 records respectively. The pending scenario moved 1,000 existing physical
keys to different values without changing the total record count.

The controls were:

- InterfaceDB's current full `SortedDictionary` bucket scan;
- a binary-bounded `SortedList` of `HashSet<string>` buckets;
- RadixForge direct and buffered modes;
- a sorted flat snapshot with dictionary-backed addition/removal deltas.

Proposed managers pre-size candidate sets from their count operation. The
current control deliberately mirrors InterfaceDB's existing result growth.
All controls use typed `int` values so the benchmark isolates index structure;
InterfaceDB's current production manager additionally dispatches comparisons
through boxed `object`/`IComparable`, so the measured current control is a
conservative baseline. The run is single-threaded. RadixForge retains its
production reader/writer lock, while the other controls match InterfaceDB's
externally synchronized index behavior and do not add a private lock.

## Read results

These are BenchmarkDotNet means per query. Lower is better.

### InterfaceDB age shape: 42 distinct values

| Operation | Current scan | SortedList | Radix direct | Packed snapshot |
|---|---:|---:|---:|---:|
| Selective count estimate, compacted | 232.03 ns | **17.10 ns** | 89.78 ns | 26.01 ns |
| Broad count estimate, compacted | 236.63 ns | 53.30 ns | 76.21 ns | **23.52 ns** |
| Selective candidate set, compacted | 67.16 us | 47.66 us | 41.20 us | **38.20 us** |
| Broad candidate set, compacted | 935.86 us | 698.09 us | 655.24 us | **614.91 us** |
| Selective set after 1,000 updates | 67.33 us | 48.09 us | **41.78 us** | 69.02 us |
| Broad set after 1,000 updates | 986.88 us | 725.36 us | **664.64 us** | 940.75 us |

Radix buffered mode with 1,000 pending additions and 1,000 tombstones measured
111.58 us selective and 1.519 ms broad. Packed-delta measured 69.02 us and
940.75 us. Both demonstrate that overlays need a bounded compaction policy.

The important practical result is the `SortedList`: it improves selective
count estimation by about 13.6x over the current scan while retaining cheap
bucket mutations and using only standard .NET collections. Radix and packed
are faster on compacted candidate materialization, but not enough to offset
their low-cardinality build/write complexity for this workload.

### High-cardinality shape: 50,000 distinct values

| Operation | Current scan | SortedList | Radix direct | Packed snapshot |
|---|---:|---:|---:|---:|
| Selective count estimate, compacted | 918.10 us | 141.55 ns | 190.36 ns | **27.67 ns** |
| Broad count estimate, compacted | 952.13 us | 17.00 us | 303.51 ns | **26.34 ns** |
| Selective candidate set, compacted | 857.91 us | 1.619 us | 3.620 us | **0.743 us** |
| Broad candidate set, compacted | 1.783 ms | 342.95 us | 191.16 us | **116.23 us** |
| Selective set after 1,000 updates | 809.94 us | **1.694 us** | 3.792 us | 4.233 us |
| Broad set after 1,000 updates | 1.679 ms | 336.97 us | 193.97 us | **136.78 us** |

For the pending scenario, Radix buffered measured 4.770 us selective and
366.32 us broad. Packed remains the broad-read leader, while its selective
query loses most of the compacted advantage because it scans the small delta.

The current full scan is not viable at high cardinality. Packed is the best
read-only representation; RadixForge is the better general mutable structure;
and `SortedList` is attractive for reads but has unacceptable high-cardinality
build and distinct-key removal costs.

## Mutation and compaction

Each row replaces 1,000 existing records.

| Operation | 42 distinct | 50,000 distinct |
|---|---:|---:|
| Current bucket dictionary | **215.6 us** | 1.555 ms |
| SortedList buckets | 282.5 us | 6.681 ms |
| Radix direct | 2.574 ms | 713.6 us |
| Radix buffered, leave pending | 511.1 us | **432.4 us** |
| Packed, leave pending | 988.3 us* | 645.0 us |
| Radix buffered plus compact | 2.618 ms | **785.1 us** |
| Packed plus compact | **2.315 ms** | 1.292 ms |

`*` The packed low-cardinality row was noisy (median 691.8 us and 121% error),
but it was still clearly slower than the two bucket managers.

Radix direct mode is slower in the 42-value case because thousands of values
share each terminal. The current terminal representation keeps a value list;
removal checks its value-count cache and then locates the physical key in that
list. This is a legitimate future RadixForge optimization target, but adding an
indexed terminal representation would consume more memory and still would not
make a radix tree the simplest age-index structure.

## Build and allocation

The build data was:

| Manager | 42 distinct | 50,000 distinct | Build allocation at 50,000 distinct |
|---|---:|---:|---:|
| Current | 2.31 ms | 16.73 ms median* | 11.06 MB |
| SortedList | **2.06 ms** | 188.64 ms | 9.89 MB |
| Radix direct | 18.60 ms | **12.19 ms** | 5.58 MB |
| Packed snapshot | unstable* | unstable* | **781.55 KB** |

`*` Single-invocation build timing crossed tiered-JIT/GC phases and is not used
to choose the winner. Packed construction was improved after the first run by
replacing a temporary `HashSet` with sort-plus-linear deduplication, reducing
its measured build allocation from 2.16 MB to 781.55 KB. Its observed warm
high-cardinality iterations were about 5 ms, but the timing distribution was
multimodal, so the report does not present that as a stable mean.

## Retained managed memory

Each implementation was measured in a fresh process after a full collection.
The source strings remained alive, so the figures represent index overhead and
not the physical-key string payload.

| Manager | 42 distinct | 50,000 distinct | 50,000 distinct + 1,000 pending replacements |
|---|---:|---:|---:|
| Current | 32.59 B/record | 232.00 B/record | 227.36 B/record |
| SortedList | 32.56 B/record | 191.73 B/record | 188.21 B/record |
| Radix direct | 59.51 B/record | 112.82 B/record | 112.18 B/record |
| Radix buffered | 59.51 B/record | 112.82 B/record | 119.69 B/record |
| Packed delta | **16.01 B/record** | **16.01 B/record** | **25.21 B/record** |

Packed memory is its strongest result. The high-cardinality bucket managers
pay for one tree/list entry and one `HashSet` per distinct value.

## Complexity and fit

Let `n` be records, `d` distinct values, `r` matching value buckets, `k`
returned physical keys, and `delta` pending changes.

| Manager | Count estimate | Materialized range | Distinct-key mutation | Best fit |
|---|---|---|---|---|
| Current SortedDictionary scan | O(d) | O(d + k) | O(log d) | Existing baseline only |
| SortedList buckets | O(log d + r) | O(log d + r + k) | O(d) when inserting/removing a distinct key | Small `d` |
| RadixForge, fixed-width integer | Key-depth/subtree navigation | Navigation + O(k) | Fixed key depth plus terminal maintenance | Mutable, large `d` |
| Packed snapshot + delta | O(log n + delta) | O(log n + k + delta) | O(log n) plus average O(1) overlay | Read-mostly |

No data structure can avoid O(k) when InterfaceDB asks it to materialize `k`
physical keys. The largest architectural gain is avoiding O(d) navigation and
making count estimates cheap enough for query planning.

## Proposed InterfaceDB architecture

Introduce a typed range contract behind the existing property index, for
example:

```text
IRangeIndex<TValue>
  Add(value, physicalKey)
  Remove(value, physicalKey)
  Estimate(range)
  Search(range)
  Compact()              // no-op for immediate managers
```

Then select a strategy when an index is built or explicitly rebuilt:

- low distinct-value count: sorted buckets;
- high distinct-value count with active writes: RadixForge;
- immutable/read-mostly segment: packed snapshot.

Do not migrate structures in the middle of a query. `Auto` selection should
observe cardinality and switch only at a controlled rebuild/compaction point.
The completed cardinality sweep supports 1,024 and 4,096 distinct values as
hysteresis boundaries. Use sorted buckets through 1,024, use the declared
mutable/read-mostly workload at and above 4,096, and retain the current manager
between those bounds until a controlled rebuild. The complete InterfaceDB
transaction mix still needs to validate those initial production thresholds.

## Recommended next implementation

The next production task should be InterfaceDB's typed range-manager boundary,
not another change to the RadixForge tree:

1. keep exact lookup in `Dictionary`;
2. add a `SortedList` bucket manager and replace the current full range scan for
   known low-cardinality fields;
3. add a RadixForge adapter for high-cardinality mutable fields;
4. keep packed snapshot/delta behind an experiment flag until real read/write
   telemetry justifies its compaction policy;
5. add rebuild-only manager migration using the measured hysteresis band.

This gives InterfaceDB an immediate, low-risk improvement for its current age
query while preserving RadixForge where its architecture demonstrably helps.

## Validation and reproduction

Environment: AMD Ryzen 9 3950X, .NET SDK 10.0.301, .NET runtime 10.0.9,
BenchmarkDotNet 0.15.8, x64 RyuJIT AVX2.

The correctness gate covers compacted and pending states, duplicate-value
buckets, inclusive/exclusive/unbounded ranges, cancellation, 3,000 randomized
updates, 100 randomized final ranges, and all benchmark-adapter checks.

```powershell
dotnet build RadixForge.sln -c Release
dotnet test RadixForge.sln -c Release --no-build
dotnet run -c Release --project RadixForge.Benchmarks -- `
  --validate-interface-db-ranges
dotnet run -c Release --project RadixForge.Benchmarks -- `
  --filter "*InterfaceDbRange*"
```

Run retained-memory implementations in separate processes:

```powershell
dotnet run -c Release --project RadixForge.Benchmarks -- `
  --interface-db-range-memory packed-delta 50000 1000
```

Accepted implementation names are `current`, `sorted-list`, `radix-direct`,
`radix-buffered`, and `packed-delta`.
