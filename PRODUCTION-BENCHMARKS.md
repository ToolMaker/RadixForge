# Production Performance Results

Updated: 2026-08-21

## Scope

These are the release-candidate measurements for the feature-complete
production adaptive radix implementation, not the minimal architecture
prototype. Production measurements include:

- public UTF-16 codec dispatch and encoding;
- path-compressed Node4/16/48/256 traversal;
- generic and duplicate-capable values;
- subtree counts;
- `ReaderWriterLockSlim` synchronization;
- inline one-value terminals with list promotion;
- the public visitor API.

The common dataset contains 50,000 distinct ordinal strings and one `int`
value per key. Exact lookup rotates over 1,000 keys. Prefix workloads visit 50
or 5,000 values and compute the same checksum.

## Environment

- Windows 10 22H2
- AMD Ryzen 9 3950X, 16 physical / 32 logical cores
- .NET SDK 10.0.301
- Runtime .NET 10.0.9, x64 RyuJIT x86-64-v3
- BenchmarkDotNet 0.15.8
- Concurrent workstation GC
- KTrie 3.0.1
- PrefixLookup 0.1.17

## String reads

| Operation | Production radix | PrefixLookup | KTrie | Dictionary |
|---|---:|---:|---:|---:|
| Exact count hit | 304.6 ns | 241.7 ns | 389.1 ns | 17.8 ns |
| Prefix visitor, 50 values | 672.5 ns | 843.1 ns | 5,437 ns | n/a |
| Prefix visitor, 5,000 values | 55.72 µs | 64.93 µs | 880.05 µs | n/a |
| Managed allocation per visitor query | 0 B | 0 B measured | 128 B | n/a |

The radix was 20% faster than PrefixLookup on the 50-value prefix and 14%
faster on the 5,000-value prefix. PrefixLookup was 21% faster on exact lookup.
KTrie was slower in every measured read. Dictionary remains overwhelmingly
better for exact-only one-value lookup.

The production prefix visitor invokes an `Action<TItem>` for every value. The
competitor packages use their public iterators. The checksum and visited value
count are identical, but the API mechanism is not identical; use the iterator
benchmark group when an application specifically needs `IEnumerable<T>`.

## Build and retained memory

| Operation | Production radix | Minimal UTF-16 prototype | PrefixLookup | KTrie |
|---|---:|---:|---:|---:|
| Build 50,000 | 12.23 ms | 9.69 ms | 28.67 ms | 110.65 ms |
| Build allocation | 9.0 MB | 7.71 MB | 16.73 MB | 47.08 MB |
| Retained bytes/value | 171.2 B | 144.3 B | 225.6 B | 925.0 B |

The production layers cost about 2.54 ms and 1.29 MB over the minimal
prototype at build time. They buy thread safety, generic and duplicate values,
removal, counts, snapshots, buffered overlays, disposal, and a supported
public API.

## Mutation

The replacement workload removes 5,000 existing string/value pairs and adds
5,000 replacements to a 50,000-value direct index.

| Implementation | Time | Allocation |
|---|---:|---:|
| Production radix | 2.91 ms | 1.21 MB |
| KTrie | 20.09 ms | 10.07 MB |
| Dictionary control | 1.00 ms | 0 B |

PrefixLookup 0.1.17 exposes no removal API in the benchmarked public surface
and is omitted. The mutation group uses `InvocationCount=1`; BenchmarkDotNet
warns that these iterations are shorter than its preferred 100 ms minimum, so
the figures are directional. The gap is large and repeated, but mutation
latency should be rechecked for a specific deployment workload.

## Architecture prototype reference

The minimal UTF-16 adaptive-byte prototype measured 265.2 ns exact, 441.7 ns
for 50 values, and 36.65 µs for 5,000 values in the same final reference run.
The production implementation intentionally does more work. The remaining gap
is the cost of production semantics rather than a fallback to the old
character-per-node architecture.

## Reproduce

From the repository root:

```powershell
dotnet build RadixForge.sln -c Release
dotnet test RadixForge.sln `
  -c Release --no-build

dotnet run -c Release --no-build --project `
  RadixForge.Benchmarks -- `
  --filter "*PrototypeStringReadBenchmarks.*RadixForge*" `
           "*PrototypeBuildBenchmarks.Build_RadixForge*" `
           "*PrototypeBuildBenchmarks.Build_PrefixLookup*" `
           "*PrototypeBuildBenchmarks.Build_KTrie*"

dotnet run -c Release --no-build --project `
  RadixForge.Benchmarks -- `
  --prototype-memory radix-forge
```

Run retained-memory implementations in separate processes. Benchmark results
are written beneath the benchmark project's `BenchmarkDotNet.Artifacts`
directory unless `RADIX_FORGE_BENCHMARK_ARTIFACTS` overrides the path.

## Interpretation

This library should be marketed as a concurrent mutable multi-value radix
secondary index, not as the fastest possible dictionary. Its competitive case
is the combination of prefix speed, build/memory efficiency, removal, typed
codecs, counts, and concurrency. Exact-only users should choose a hash-based
collection.
