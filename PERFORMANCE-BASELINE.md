# RadixForge Performance Baseline

Recorded: 2026-07-30

This is the frozen baseline for the original `RadixIndex<string,TItem>`
implementation before production performance changes.

## Source Identity

| File | SHA-256 |
|---|---|
| `RadixForge.cs` | `5BEDD7FC13EB351E0A17FDD6DB91F5D0D0152DADB179292B6B1A99979A54200B` |
| `RadixForgeNode.cs` | `FA0E19662C90060FD11937ABBDBBBBD9C22FD8D983AC94704B17DD4D12C70BB4` |
| `RadixForgeOptions.cs` | `802E69FC050A83F5FC44E34B19B279E33360C050850FB68897A48CA8E0F06FCD` |

The parent directory does not track this project in Git, so these hashes are
the immutable baseline identity.

## Environment

| Item | Value |
|---|---|
| BenchmarkDotNet | 0.15.8 |
| OS | Windows 10.0.19045 x64 |
| SDK | .NET SDK 10.0.301 |
| Runtime | .NET 10.0.9, x64 RyuJIT x86-64-v3 |
| CPU | AMD Ryzen 9 3950X, 16 cores / 32 logical processors |
| GC | Concurrent workstation |
| Job | 1 launch, 3 warmups, 8 measured iterations |

Generated artifacts:

```text
BenchmarkDotNet.Artifacts\baseline-original
```

## Correctness Gate

Before measuring:

```text
Release build:  0 warnings, 0 errors
MSTest:         60 passed, 0 failed, 0 skipped
Test duration:  approximately 2 seconds
```

The suite includes randomized reference-model comparison, high-fan-in
tombstones, deterministic concurrent final states, source-enumeration failure,
UTF-16 surrogate paths, and deep shared paths.

## Build

| Entries | Mean | Allocated |
|---:|---:|---:|
| 10,000 | 84.38 ms | 37.99 MB |
| 50,000 | 397.33 ms | 184.75 MB |

The operation includes `AddRange` followed by `Compact`.

## Query

| Operation | Mean | Allocated |
|---|---:|---:|
| Exact hit, repeated hot key | 552.2 ns | 1,488 B |
| Exact miss | 163.3 ns | 736 B |
| Exact hit, rotating 1,000 keys | 1.345 us | 1,488 B |
| Prefix returning 50, hot prefix | 39.24 us | 117,488 B |
| Prefix returning 50, rotating 100 prefixes | 47.25 us | 117,488 B |
| Prefix returning 5,000 | 4.872 ms | 11,656,856 B |
| Empty prefix returning 50,000 | 55.613 ms | 116,292,645 B |

The rotating batches are the more realistic baselines for selective exact and
prefix access because they reduce repeated cache locality on one tree path.

## Normal Mutations

| Operation | Mean | Allocated |
|---|---:|---:|
| Add 5,000 pending | 28.87 ms | 22.25 MB |
| Add 5,000 and compact | 27.36 ms | 22.25 MB |
| Remove 5,000 and compact | 41.02 ms | 21.57 MB |

Each iteration starts from a compacted 50,000-entry index. Setup allocation and
time are excluded.

## Full Replacement Churn

| Operation | Mean | Allocated |
|---|---:|---:|
| Replace all 25,000 values and compact | 506.2 ms | 201.47 MB |

## High-Fan-In Collision

The collision workload stores 10,000 unique physical keys at the exact value
`"active"` and removes the upper 5,000 in reverse insertion order.

| Operation | Mean | Allocated |
|---|---:|---:|
| Exact query with 5,000 pending reverse tombstones | 145.6 ms | 118.23 KB |
| Remove 5,000 in reverse order and compact | 454.5 ms | 2.00 MB |

These results expose the repeated terminal-list scans and repeated tombstone
matching that must be removed.

## Retained Managed Memory

Fresh-process deterministic probes:

| Scenario | Result |
|---|---:|
| 50,000-entry build time | 457.75 ms |
| Retained bytes, 50,000 entries | 161,229,560 B |
| Retained bytes per entry | 3,224.59 B |
| Initial retained bytes, 25,000-entry churn | 81,349,520 B |
| Retained after replacing all 25,000 values | 81,350,432 B |
| Retained growth after replacement | 912 B / 0.0011% |
| Full replacement time | 585.94 ms |

The original implementation releases historical branches successfully after
compaction. Optimizations must preserve that property.

## Baseline Findings

1. Prefix traversal allocates roughly 2.3 KB per returned physical key,
   dominated by per-node traversal machinery rather than the output list.
2. Exact snapshots allocate 736 to 1,488 bytes even for zero or one result.
3. High-fan-in terminal values and reverse-ordered tombstones produce
   quadratic behavior.
4. Build and retained memory are substantially better than InterfaceDB's
   eager prefix-key-set structure, but absolute node memory remains high.
5. Replacement compaction correctly returns retained memory to the current
   live-tree size.

## Comparison Rule

Every optimized result must use:

- the same benchmark project and data generators;
- the same runtime, machine, power plan, and job configuration;
- a separate artifact directory;
- the optimized production source hashes;
- a passing 60-test-or-greater correctness gate.

## Accepted Optimization: Phase 2

Recorded: 2026-07-30

Generated artifacts:

```text
BenchmarkDotNet.Artifacts\optimized-phase2
```

Correctness gate:

```text
Release build:  0 warnings, 0 errors
MSTest:         64 passed, 0 failed, 0 skipped
```

Optimized source identity:

| File | SHA-256 |
|---|---|
| `RadixForge.cs` | `3490C391622D8124183C4B54FE8B1B5244F0E57EDE93A0908A3F979F096F1B15` |
| `RadixForgeNode.cs` | `F103B56175469D78F5F8B2718723C73D8A09BF8D42E07BDDE9A4245EE23B8849` |
| `RadixForgeOptions.cs` | `802E69FC050A83F5FC44E34B19B279E33360C050850FB68897A48CA8E0F06FCD` |
| `RadixForgeValueMultiset.cs` | `2EE4CA6B711960BEDCAA5CBF16C70F988F7C791B2243A6DDEFB617604C4338D9` |
| `RadixForgeTraversalFrame.cs` | `2D4DE15895BECBB54A6543085E03E4A29909378D1DD4A43807253EFEB75F02D8` |

### Before and After

Lower latency and allocation are better. Percentages are reductions from the
original baseline.

| Operation | Original | Optimized | Time reduction | Allocation reduction |
|---|---:|---:|---:|---:|
| Build and compact 10,000 | 84.38 ms / 37.99 MB | 20.33 ms / 15.12 MB | 75.9% | 60.2% |
| Build and compact 50,000 | 397.33 ms / 184.75 MB | 139.09 ms / 74.10 MB | 65.0% | 59.9% |
| Exact hit, hot key | 552.2 ns / 1,488 B | 146.42 ns / 64 B | 73.5% | 95.7% |
| Exact miss | 163.3 ns / 736 B | 16.77 ns / 0 B | 89.7% | 100.0% |
| Exact hit, rotating 1,000 keys | 1.345 us / 1,488 B | 477.29 ns / 64 B | 64.5% | 95.7% |
| Prefix 50, hot prefix | 39.24 us / 117,488 B | 9.567 us / 1,280 B | 75.6% | 98.9% |
| Prefix 50, rotating prefixes | 47.25 us / 117,488 B | 6.127 us / 1,280 B | 87.0% | 98.9% |
| Prefix returning 5,000 | 4.872 ms / 11,656,856 B | 1.007 ms / 102,216 B | 79.3% | 99.1% |
| Empty prefix returning 50,000 | 55.613 ms / 116,292,645 B | 12.957 ms / 1,020,201 B | 76.7% | 99.1% |
| Add 5,000 pending | 28.87 ms / 22.25 MB | 10.681 ms / 10.37 MB | 63.0% | 53.4% |
| Add 5,000 and compact | 27.36 ms / 22.25 MB | 9.928 ms / 10.37 MB | 63.7% | 53.4% |
| Remove 5,000 and compact | 41.02 ms / 21.57 MB | 18.307 ms / 8.82 MB | 55.4% | 59.1% |
| Replace all 25,000 and compact | 506.2 ms / 201.47 MB | 208.2 ms / 89.16 MB | 58.9% | 55.7% |
| High-fan-in query with 5,000 tombstones | 145.6 ms / 118.23 KB | 644.7 us / 558.26 KB | 99.6% | -372.2% |
| Remove 5,000 high-fan-in values | 454.5 ms / 2.00 MB | 6.079 ms / 2.98 MB | 98.7% | -49.0% |

The two high-fan-in operations intentionally trade bounded hash-table
allocation for the removal of quadratic scans. Their latency improved by
approximately 226 times and 75 times respectively, while temporary allocation
increased by 440 KB and 0.98 MB. This is accepted for the current pass, but
the allocation remains visible for future tuning.

### New Count-Only Operations

These APIs did not exist in the original implementation:

| Operation | Mean | Allocated |
|---|---:|---:|
| `CountExact`, rotating 1,000 keys | 323.52 ns | 0 B |
| `CountByPrefix`, rotating prefixes returning 50 | 45.19 ns | 0 B |
| `CountByPrefix`, empty prefix returning 50,000 | 12.61 ns | 0 B |

The count-only operations use maintained subtree counts and apply the visible
main/add/remove overlay without constructing a result snapshot.

### Retained Managed Memory

Fresh-process optimized probes:

| Scenario | Original | Optimized | Result |
|---|---:|---:|---:|
| 50,000-entry build time | 457.75 ms | 183.72 ms | 59.9% lower |
| Retained bytes, 50,000 entries | 161,229,560 B | 45,193,928 B | 72.0% lower |
| Retained bytes per entry | 3,224.59 B | 903.88 B | 72.0% lower |
| Initial retained bytes, 25,000-entry churn | 81,349,520 B | 22,945,888 B | 71.8% lower |
| Retained after full replacement | 81,350,432 B | 22,946,248 B | 71.8% lower |
| Retained growth after replacement | 912 B | 360 B | no historical-tree retention |
| Full replacement time | 585.94 ms | 290.99 ms | 50.3% lower |

### Implemented Changes

- Lazy child and terminal collections.
- Single-child storage with promotion to `SortedDictionary` at the second
  child and demotion after removal.
- Explicit deterministic subtree traversal without per-node LINQ reversal.
- Snapshot capacity pre-sizing from maintained subtree counts.
- Direct case-sensitive exact lookup and empty-overlay fast paths.
- Hash-based multisets for high-fan-in terminal counts and tombstone masking.
- Batched terminal removal during compaction.
- Allocation-free `CountExact` and `CountByPrefix` APIs.

### Interpretation

The phase-two build satisfies the performance-hardening gates targeted by this
pass:

- broad-query allocation is now close to the output collection size;
- high-fan-in latency is no longer quadratic in the measured workload;
- retained memory improved substantially and replacement still releases old
  branches;
- realistic rotating exact and prefix queries improved rather than regressed.

This does not by itself complete InterfaceDB adoption. Forward and reverse
index direction, manager-owned enablement, store-level consistency, lifecycle,
and end-to-end InterfaceDB benchmarks remain separate integration work.

## Accepted Optimization: Allocation Cleanup

Recorded: 2026-08-21

This pass uses the accepted phase-two implementation as its comparison point.
It removes transient path collections from mutations, removes per-character
candidate lists from case-insensitive lookup, and sizes high-fan-in temporary
multisets from known counts.

Generated artifacts:

```text
BenchmarkDotNet.Artifacts\validation-before-2026-08-21
BenchmarkDotNet.Artifacts\case-insensitive-before-2026-08-21
BenchmarkDotNet.Artifacts\validation-after-2026-08-21
BenchmarkDotNet.Artifacts\validation-after-prefix-rerun-2026-08-21
```

Correctness gate:

```text
Release build:  0 warnings, 0 errors
MSTest:         64 passed, 0 failed, 0 skipped
```

Optimized source identity:

| File | SHA-256 |
|---|---|
| `RadixForge.cs` | `44430B9938EF94C828079313C900E23ECA34DAC8A1CDAA94ADAE6697874A1F27` |
| `RadixForgeNode.cs` | `97D610F7260B50453FA9C9E4B9F936CD884552E0DCBB32FDBE0E18B794418991` |
| `RadixForgeOptions.cs` | `802E69FC050A83F5FC44E34B19B279E33360C050850FB68897A48CA8E0F06FCD` |
| `RadixForgeValueMultiset.cs` | `0A0DB37D514DE12F0139B60E253653220ED97BD3E5A9B1E1ADAD855816605DCE` |
| `RadixForgeTraversalFrame.cs` | `2D4DE15895BECBB54A6543085E03E4A29909378D1DD4A43807253EFEB75F02D8` |
| `RadixForgeCaseInsensitiveQueryBenchmarks.cs` | `7E983879A5B9E1FAD60A3B74C91BF7727497B9706E66A06D601C3B52226AADE7` |

### Phase-Two Versus Allocation Cleanup

Lower latency and allocation are better. Percentages are reductions from the
immediately preceding validation run on the same machine and runtime.

| Operation | Before | After | Time reduction | Allocation reduction |
|---|---:|---:|---:|---:|
| Build and compact 10,000 | 20.249 ms / 15.12 MB | 7.872 ms / 9.32 MB | 61.1% | 38.4% |
| Build and compact 50,000 | 147.012 ms / 74.09 MB | 99.664 ms / 45.10 MB | 32.2% | 39.1% |
| Add 5,000 pending | 10.528 ms / 10.37 MB | 2.800 ms / 4.91 MB | 73.4% | 52.7% |
| Add 5,000 and compact | 11.550 ms / 10.37 MB | 3.299 ms / 4.91 MB | 71.4% | 52.7% |
| Remove 5,000 and compact | 21.809 ms / 8.82 MB | 12.839 ms / 5.20 MB | 41.1% | 41.0% |
| Replace all 25,000 and compact | 205.930 ms / 89.16 MB | 150.0 ms / 43.77 MB | 27.2% | 50.9% |
| High-fan-in query with 5,000 tombstones | 644.6 us / 558.26 KB | 562.3 us / 238.32 KB | 12.8% | 57.3% |
| Remove 5,000 high-fan-in values | 6.226 ms / 2.98 MB | 4.734 ms / 888.84 KB | 24.0% | approximately 70.9% |

### Case-Insensitive Query Coverage

The persistent benchmark suite now includes mixed-case exact and prefix
lookups. `OperationsPerInvoke` normalization reports the cost per individual
lookup.

| Operation | Before | After | Time reduction | Allocation reduction |
|---|---:|---:|---:|---:|
| Exact snapshot, rotating keys | 2.846 us / 5.58 KB | 1.152 us / 448 B | 59.5% | approximately 92.2% |
| Exact count, rotating keys | 1.421 us / 2.76 KB | 687.3 ns / 192 B | 51.6% | approximately 93.2% |
| Prefix snapshot returning 50 | 7.137 us / 4.64 KB | 6.808 us / 1,664 B | 4.6% | approximately 65.0% |
| Prefix count returning 50 | 644.1 ns / 1.70 KB | 266.4 ns / 192 B | 58.6% | approximately 89.0% |

Case-sensitive selective queries remained effectively flat or improved in the
full validation. The 5,000-result prefix case measured 1.242 ms in that run,
compared with 1.005 ms before the change. A separate three-launch rerun was
multimodal at 1.089 ms with a 99.9% interval of 0.986-1.193 ms, which includes
the previous result. No production query path changed for this case, so the
available evidence does not establish a regression. Allocation remained
102,216 bytes.

### Retained Managed Memory

| Scenario | Before | After | Result |
|---|---:|---:|---:|
| Retained bytes, 50,000 entries | 45,193,928 B | 45,193,904 B | unchanged |
| Retained bytes per entry | 903.87856 B | 903.87808 B | unchanged |
| Retained growth after replacing 25,000 values | 360 B | 336 B | no historical-tree retention |

### Implemented Changes

- Add and remove operations now retraverse the key to update subtree counts
  instead of allocating a path list for every mutation.
- Case-insensitive traversal pushes distinct upper/lower/original branches
  directly instead of allocating a character list at every key position.
- Tombstone filtering and node count rebuilding pre-size equality multisets and
  avoid intermediate removal snapshots where they are not needed.
- The obsolete path-entry type was removed.
- A persistent mixed-case BenchmarkDotNet workload was added.

## Public Preview Competitive Validation

Recorded: 2026-08-21

The public-preview implementation was measured in one harness against KTrie
3.0.1, PrefixLookup 0.1.17, and relevant BCL-style alternatives. All workloads
use 50,000 unique ASCII keys with one value per key so that the common semantic
subset is comparable. RadixForge locking remains enabled; the
competitors are not credited with concurrent-write guarantees they do not
provide.

Generated artifacts:

```text
BenchmarkDotNet.Artifacts\competitive-read-2026-08-21
BenchmarkDotNet.Artifacts\competitive-build-2026-08-21
BenchmarkDotNet.Artifacts\competitive-mutation-2026-08-21
```

Environment:

| Item | Value |
|---|---|
| BenchmarkDotNet | 0.15.8 |
| KTrie | 3.0.1 |
| PrefixLookup | 0.1.17 |
| OS | Windows 10.0.19045 x64 |
| SDK | .NET SDK 10.0.301 |
| Runtime | .NET 10.0.9, x64 RyuJIT x86-64-v3 |
| CPU | AMD Ryzen 9 3950X, 16 cores / 32 logical processors |
| GC | Concurrent workstation |
| Job | 1 launch, 3 warmups, 8 measured iterations |

Correctness gate:

```text
Release build:  0 warnings, 0 errors
MSTest net8.0:  78 passed, 0 failed, 0 skipped
MSTest net10.0: 78 passed, 0 failed, 0 skipped
Competitor validator: passed
```

Current source identity:

| File | SHA-256 |
|---|---|
| `RadixForge.cs` | `2A5C5B7BF46F4B9020378BFCA84F61422CFB75D82D953674FB893823EA170CCD` |
| `RadixForgeKeyNormalizer.cs` | `2760B6341200FCF80EFFD4A1B1C03F9BC95BCF72AAD6C53EF21522AB4E437509` |
| `RadixForgeNode.cs` | `C012EBCE669A66A899305A10ACB1938803B72F76F6663A6D3F164C4DBABB5A68` |
| `RadixForgeOptions.cs` | `B2DBA87081005D8414F5CE8AAD0CA3A1753B3F0DA290F421361F69FB787F08AE` |
| `CompetitiveReadBenchmarks.cs` | `1EF1857A5FB38235CCCCDF1C92633F6AA76F2A94B6620D3A0F6639FF27D8BE84` |
| `CompetitiveBuildBenchmarks.cs` | `EE58718EA64CCA31BAB0BAF48BD696D0BD6D91E9240F9BF1784C3350C212C70E` |
| `CompetitiveMutationBenchmarks.cs` | `97491062F65D9EA4653CF0F20E8ACE6DA7F6AED388C3F931078457F8A39DE33C` |

### Read Results

The two prefix rows enumerate all matching values. The count-only row is a
separate maintained-subtree-count operation.

| Operation | RadixForge | KTrie | PrefixLookup | BCL/reference best |
|---|---:|---:|---:|---:|
| Ordinal exact hit | 335.92 ns | 314.46 ns | 230.82 ns | Dictionary: 19.25 ns |
| Ordinal prefix, 50 values | 11.769 us / 3,136 B | 6.288 us / 128 B | 0.936 us / 0 B | Sorted array: 0.481 us / 0 B |
| Ordinal prefix, 5,000 values | 1.168 ms / 262,472 B | 0.909 ms / 128 B | 0.067 ms / 0 B | Sorted array: 0.035 ms / 0 B |
| Ordinal prefix count, 50 values | 45.45 ns / 0 B | n/a | n/a | n/a |
| Ignore-case exact hit | 373.54 ns | 340.28 ns | 251.06 ns | Dictionary: 43.98 ns |
| Ignore-case prefix, 50 values | 11.774 us / 3,136 B | 6.114 us / 128 B | 0.967 us / 0 B | Sorted array: 1.373 us / 0 B |
| Ignore-case prefix, 5,000 values | 1.142 ms / 262,504 B | 0.910 ms / 128 B | 0.068 ms / 0 B | Sorted array: 0.111 ms / 0 B |
| Ignore-case prefix count, 50 values | 68.29 ns / 0 B | n/a | n/a | n/a |

### Build, Mutation, and Retained Memory

| Operation | RadixForge | KTrie | PrefixLookup | BCL/reference best |
|---|---:|---:|---:|---:|
| Ordinal build, 50,000 | 71.794 ms / 45.10 MB direct | 87.976 ms / 47.08 MB | 33.662 ms / 17.58 MB | Dictionary: 1.567 ms / 1.40 MB |
| Ignore-case build, 50,000 | 71.691 ms / 49.30 MB direct | 89.088 ms / 47.08 MB | 39.566 ms / 17.58 MB | Dictionary: 2.137 ms / 1.40 MB |
| Replace 5,000 of 50,000 | 6.432 ms / 1.126 MB direct | 6.060 ms / 5.906 MB | no removal API | Dictionary: 1.059 ms / 0 B |
| Retained bytes, 50,000 | 45,193,880 B direct | 46,247,824 B | 11,728,160 B | Sorted array: 806,696 B |
| Retained bytes per entry | 903.88 B | 924.96 B | 234.56 B | Sorted array: 16.13 B |

Buffered RadixForge replacement measured 11.290 ms and 7.624 MB with
explicit final compaction. The default 4,096-operation automatic threshold
measured 10.269 ms and 8.737 MB. Direct mode is therefore the default
recommendation for steady-state individual updates; buffered mode is for
callers that benefit from overlay/batch behavior.

### Semantic Limits of the Comparison

- The common benchmark intentionally uses one value per unique key. KTrie and
  PrefixLookup do not exercise RadixForge's multi-value semantics.
- KTrie's ignore-case benchmark uses a custom ASCII-only character comparer;
  the generated dataset is ASCII. RadixForge's separate correctness
  gate validates runtime-compatible ordinal ignore-case across the full BMP
  and supplementary-plane examples.
- PrefixLookup exposes no removal operation, so it is omitted from replacement
  churn.
- The sorted array is a compact read-only baseline and pays no dynamic-update
  maintenance cost in the read benchmarks.
- Dictionary is the correct control for exact one-value lookup, not a prefix
  implementation.

### Competitive Conclusion

RadixForge is not the fastest general-purpose trie and should not be
marketed as one. Dictionary dominates exact one-value lookup, and PrefixLookup
or a sorted array dominates this read-heavy one-value prefix workload.

The credible package niche is a concurrent, mutable, multi-value secondary
index with explicit removal, snapshot reads, allocation-free exact/prefix
counts, and a choice of direct or compactable buffered mutation. In that niche,
direct replacement latency is close to KTrie while allocating much less, and
retained memory is slightly lower than KTrie. The next performance experiment
with the greatest expected value is path compression plus a lower-allocation
prefix enumerator; it should be treated as a measured post-preview change, not
as a prerequisite for publishing an honest preview.
