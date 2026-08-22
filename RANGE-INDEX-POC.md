# Ordered Range Index Proof of Concept

Date: 2026-08-22

Status: benchmarked proof of concept on `codex/range-poc`. The API is not on
`main` and has not been published to NuGet.

The production-shaped follow-up using InterfaceDB's duplicate-value buckets,
physical string keys, update flow, and candidate-set materialization is in
[`INTERFACEDB-RANGE-MANAGER-POC.md`](INTERFACEDB-RANGE-MANAGER-POC.md).

## Recommendation

Keep the ordered range operations as a RadixForge capability, because they
reuse the existing adaptive radix tree and make broad range counts and scans
dramatically faster than InterfaceDB's current full `SortedDictionary` scan.
Do not position the ART as the fastest possible dedicated range-only index.

For InterfaceDB, choose by workload:

- keep `Dictionary` for exact equality;
- use RadixForge for `StartsWith`, or where one mutable index should serve
  exact, prefix, and range predicates;
- prefer a packed sorted snapshot with batched delta/merge handling for a
  range-only, read-heavy property;
- use a balanced tree only when immediate individual mutations matter more
  than read locality and memory.

The next architecture experiment for InterfaceDB should therefore be a
production-shaped packed snapshot plus small mutation overlays, compared
end-to-end with this ART range implementation. A B+ tree is not justified by
the current in-memory 50,000-entry result; it becomes relevant for paging,
persistence, or datasets large enough that cache and page fan-out dominate.

`System.Index` and `System.Range` do not change this decision. They describe
positions and slices after a collection is already addressable; they do not
maintain value order, locate value bounds, or provide a range index.

## What the POC Adds

- `RadixKeyRange.Between`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`,
  `LessThanOrEqual`, and `All` factories;
- `CountInRange`, `FindInRange`, and `VisitInRange` on
  `RadixIndex<TKey,TItem>`;
- inclusive, exclusive, one-sided, and unbounded ranges;
- ordering defined by lexicographically comparing canonical codec bytes;
- order-statistic counts computed from maintained subtree counts;
- bounded iterative traversal that queues only child-byte intervals capable
  of intersecting the query;
- direct and buffered mutation visibility, duplicate values, item comparers,
  concurrency, disposal, and long encoded keys.

No InterfaceDB source was changed by this POC.

## Complexity

Let `N` be total values, `D` distinct keys, `R` returned values, `K` encoded
key length, and `A` the fixed byte alphabet (at most 256).

| Structure | Count | Visit | Individual mutation | Shape |
|---|---:|---:|---:|---|
| Current full sorted-dictionary scan | `O(D)` | `O(D + R)` | `O(log D)` | pointer tree + value buckets |
| RadixForge ART | `O(AK)` = `O(K)` for fixed `A` | `O(K + visited nodes + R)` | approximately `O(K)` | path-compressed Node4/16/48/256 |
| `SortedList` + binary bounds | `O(log D + B)`* | `O(log D + B + R)` | `O(D)` | contiguous key/value arrays |
| `SortedSet.GetViewBetween` | `O(log N + R)` | `O(log N + R)` | `O(log N)` | red-black tree |
| Packed sorted array | `O(log N)` | `O(log N + R)` | `O(N)` individually; `O(N + M log M)` batch merge | contiguous entries |
| B+ tree, not prototyped | `O(log_B N)` with counts | `O(log_B N + R)` | `O(log_B N)` | high-fan-out pages |

`*` The benchmarked `SortedList` sums bucket counts because duplicate values
per key are supported. With exactly one value per key, count can be the
difference between the two binary-search positions. Prefix sums can also make
count constant after lookup, at the cost of update work or a rebuild.

## Read Results

Dataset: 50,000 distinct `Int32` keys in randomized insertion order. Narrow
ranges return 50 values and broad ranges return 5,000. Count and visitor rows
execute rotating query batches. Lower is better.

| Implementation | Count 50 | Count 5,000 | Visit 50 | Visit 5,000 | Query allocation |
|---|---:|---:|---:|---:|---:|
| Packed sorted array | 39.03 ns | 37.33 ns | 65.31 ns | 2.488 us | 0 B |
| `SortedList` + binary bounds | 216.54 ns | 10.052 us | 349.22 ns | 21.316 us | 0 B |
| RadixForge ART | 497.52 ns | 335.04 ns | 1.911 us | 40.761 us | 0 B measured |
| `SortedSet.GetViewBetween` | 674.76 ns | 50.003 us | 715.42 ns | 52.879 us | 376 B |
| Current full `SortedDictionary` scan | 551.707 us | 472.709 us | 469.538 us | 567.185 us | 296 B |

The focused rank checkpoint reduced RadixForge's narrow count from 858.50 to
502.36 ns and its broad count from 2.165 us to 322.39 ns. The final full run
measured 497.52 and 335.04 ns. Relative to the current full scan, final ART
count is about 1,109 times faster for 50 results and 1,411 times faster for
5,000 results. ART visitation is about 246 times faster for 50 results and
13.9 times faster for 5,000 results.

The packed array remains about 12.7 times faster than ART for narrow counts,
9.0 times faster for broad counts, 29.3 times faster for narrow visits, and
16.4 times faster for broad visits. Its advantage is contiguous memory and
two binary bounds, not a faster comparison instruction.

## Build, Mutation, and Memory

Build creates 50,000 entries. Mutation replaces 5,000 of 50,000 entries.
Packed mutation is one explicit batch rebuild; the other mutable structures
perform individual remove/add operations. BenchmarkDotNet build rows with
very short iterations were noisy, so build figures are directional. Mutation
and retained-memory results are the stronger decision evidence.

| Implementation | Build | Build allocation | Replace 5,000 | Mutation allocation | Retained bytes/entry |
|---|---:|---:|---:|---:|---:|
| Packed sorted array | 15.18 ms | 0.38 MB | 0.793 ms batch | 0.87 MB | 8.00 B |
| `SortedSet` | 15.34 ms | 2.67 MB | 1.310 ms | 0.23 MB | 48.00 B |
| RadixForge direct | 12.83 ms | 5.58 MB | 1.427 ms | 0.56 MB | 112.82 B |
| RadixForge buffered + compact | 29.01 ms | 13.46 MB | 3.076 ms | 2.32 MB | not separately retained |
| Full-scan `SortedDictionary` | 22.43 ms* | 6.10 MB | 2.939 ms | 0.61 MB | 128.00 B |
| `SortedList` | 184.27 ms | 4.93 MB | 34.247 ms | 0.34 MB | 87.73 B |

`*` The dictionary build run changed tiers during its measured iterations and
had a very wide confidence interval. It should not be used for a close build
comparison. Its query, mutation, and retained-memory conclusions are clear.

The packed prototype does not offer cheap immediate single-entry mutation.
Its measured win depends on batching 5,000 replacements into one copy/merge.
That is exactly why a snapshot-plus-delta design is the next relevant
InterfaceDB prototype rather than simply using a raw sorted array.

## Feature Gaps and Caveats

| Capability | RadixForge | Sorted dictionary/list | Sorted set | Packed prototype |
|---|:---:|:---:|:---:|:---:|
| Exact lookup | yes | yes | yes | yes |
| Prefix lookup | yes | no | no | no |
| Ordered range | yes | custom bounds/scan | native view | custom bounds |
| Duplicate key/value occurrences | yes | yes | no for identical pair | build-only; mutation needs work |
| Immediate individual mutation | yes | yes | yes | expensive |
| Efficient batched replacement | buffered | no specialization | no specialization | yes |
| Allocation-free measured range read | yes in direct mode | `SortedList` only | no | yes |
| Compact contiguous layout | no | partial for `SortedList` | no | yes |
| Thread-safe public API | yes | caller-supplied | caller-supplied | not in POC |
| Pluggable canonical key codecs | yes | comparer-based | comparer-based | `Int32` POC only |

The comparison controls are deliberately small benchmark implementations, not
drop-in production libraries. In particular, the packed prototype still needs
concurrency, duplicate/tombstone semantics, atomic publication, and delta
management before InterfaceDB can use it.

## Historical Regression Check

The final run executed all 135 pre-existing cases plus the 32 new range cases,
167 in total. All 135 historical rows matched the before-run identities. Of
the 22 existing RadixForge rows, 21 remained within 10% in the full run. The
one apparent 17.3% slowdown was a case-insensitive 5,000-result prefix row
with a confidence interval wider than the difference; its focused rerun was
100.96 us versus the 101.79 us baseline.

A focused rerun also reduced the apparent build change from +8.0% to -2.8%.
Finally, an immediately adjacent checkout of the unchanged baseline measured
652.7 ns and 55.52 us for the two direct prefix visitor checks, versus 654.4
ns and 54.91 us for the POC. Their confidence intervals overlap and all four
measurements allocate 0 B. The evidence therefore shows no material existing
exact/prefix regression from the additive range implementation.

## Correctness and Reproduction

The release gate currently contains 109 tests. New coverage includes direct
and buffered ranges, inclusive/exclusive/unbounded bounds, duplicates,
empty/prefix string keys, signed integers, Node256 byte fan-out, long encoded
bounds, item sorting, visitor failure cleanup, randomized differential tests,
and concurrent readers/writers.

The dedicated range validator also compares all five implementations over
1,000 randomized ranges and validates every fixed benchmark checksum. The
existing production competitor and architecture-prototype validators still
pass.

Final BenchmarkDotNet environment:

- .NET SDK 10.0.301 and .NET 10.0.9 x64 RyuJIT x86-64-v3;
- BenchmarkDotNet 0.15.8;
- Windows 10 on AMD Ryzen 9 3950X, 16 cores / 32 logical processors;
- concurrent workstation GC;
- one launch, three warmups, eight measured iterations.

Artifacts:

- before all historical benchmarks:
  `BenchmarkDotNet.Artifacts/range-poc-before-2026-08-22`;
- range read checkpoint:
  `BenchmarkDotNet.Artifacts/range-poc-read-checkpoint-2026-08-22`;
- optimized count checkpoint:
  `BenchmarkDotNet.Artifacts/range-poc-rank-checkpoint-2026-08-22`;
- range build/mutation checkpoint:
  `BenchmarkDotNet.Artifacts/range-poc-write-checkpoint-2026-08-22`;
- final historical and range rerun:
  `BenchmarkDotNet.Artifacts/range-poc-after-2026-08-22`;
- focused POC regression rerun:
  `BenchmarkDotNet.Artifacts/range-poc-after-targeted-2026-08-22`;
- immediately adjacent unchanged-baseline visitor rerun:
  `BenchmarkDotNet.Artifacts/range-poc-baseline-adjacent-2026-08-22`.
