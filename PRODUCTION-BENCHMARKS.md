# RadixForge 10.7.0 performance results

Measured on 1 January 2027. [Run-level timings](benchmarks/10.7.0/timings.csv) ·
[Retained-memory samples](benchmarks/10.7.0/retained.csv) ·
[Reproduction script](RadixForge.Benchmarks/Measure-Release.ps1)

## Choosing among the measured libraries

Dictionary was fastest for exact hits and used the least memory.
PrefixLookup was fastest for both prefix sizes. Among the three prefix
indexes, RadixForge had the lowest median build time and retained the
least managed memory. It replaced 5,000 keys faster than KTrie. Its
iterators allocated 568 B for 50 paths and 872 B for 5,000 paths.
PrefixLookup recorded no allocation for either query.

| Operation | RadixForge 10.7.0 | PrefixLookup 0.1.17 | KTrie 3.0.1 | .NET Dictionary |
| --- | ---: | ---: | ---: | ---: |
| Retrieve one path (ns) | 275.5 | 207.3 | 359.9 | 42.30 |
| Enumerate 50 paths (µs) | 1.405 | 0.878 | 6.301 | — |
| Enumerate 5,000 paths (µs) | 116.9 | 69.35 | 929.9 | — |
| Build 50,000 pairs (ms) | 28.62 | 39.71 | 95.67 | 1.585 |
| Replace 5,000 keys (ms) | 3.307 | — | 6.012 | 1.140 |
| Retained bytes per pair | 171.2 | 234.6 | 925.0 | 29.3 |

The times in the table are medians of three independent run means. The row label
gives the unit. Lower is better. Dashes identify operations
with no comparable implementation. In particular, `Dictionary` has no
native prefix lookup and PrefixLookup 0.1.17 exposes no matching removal API.

### What the libraries did

Each library accepts the same 50,000 unique .NET string keys and associated
string paths in the same order. The comparison uses ordinal case-sensitive
matching, one path per key and one caller. Inputs are created before timing.
Every implementation uses its own public string API.

- **Build.** Create an index and insert one pair at a time. RadixForge
  uses direct mutation with the UTF-16 ordinal codec. Dictionary is
  pre-sized to the known entry count. No build uses a bulk loader.
- **Exact hit.** Retrieve a stored path for each of 1,000 rotating keys.
  The query strings have equal contents and distinct references from the
  stored keys. RadixForge enumerates its single value. The other adapters
  use their indexers.
- **Prefix.** Enumerate all paths in 100 different 50-result prefixes
  and in one 5,000-result prefix. RadixForge uses `EnumerateByPrefix`,
  KTrie reads the value of each pair from `EnumerateByPrefix`, and
  PrefixLookup uses `SearchValues`. There is no ordering requirement,
  filtering, result cap or result materialization in the timed loop.
- **Replacement.** Start each iteration with a fresh index and replace
  5,000 keys. Each operation removes the existing mapping and inserts the
  new key with the same path. RadixForge removes the key and value pair.
  KTrie and Dictionary remove by unique key. All three finish with 50,000
  mappings. The fixture uses every seventh original key for the changes.

The timed reads consume the same two varying ID digits of every returned
path. Outside the timer, validation retrieves all 50,000 paths and compares
the complete contents of every prefix result against an independent scan.
Sorting for that check preserves duplicates. Replacement validation verifies
the removed, new and untouched keys. The [validator](RadixForge.Benchmarks/CompetitiveBenchmarkValidator.cs)
must pass before results are used.

The prior integer prototype could conceal extra zero values in its sum.
On this positive-ID fixture, PrefixLookup 0.1.17 returned 600 extra zeros
across the narrow prefixes and 611 for the broad prefix. We omit those
integer prefix timings. The string-path fixture returns the exact expected
values without adapter-specific filtering. Count-only calls, visitor
callbacks, pre-encoded keys and internal prototypes receive no competing
score. Older scores that used a different workload cannot serve as a
before-and-after comparison.

### How much the runs varied

Each interval gives the smallest and largest **run mean** in the same
units as the first table. These are observations on one workstation.

| Operation | RadixForge 10.7.0 | PrefixLookup 0.1.17 | KTrie 3.0.1 | .NET Dictionary |
| --- | ---: | ---: | ---: | ---: |
| Retrieve one path (ns) | 274.3–278.3 | 205.2–223.5 | 333.6–410.0 | 36.25–44.78 |
| Enumerate 50 paths (µs) | 1.394–1.419 | 0.866–0.915 | 6.076–6.414 | — |
| Enumerate 5,000 paths (µs) | 116.9–120.0 | 68.76–73.73 | 790.5–982.2 | — |
| Build 50,000 pairs (ms) | 27.06–32.24 | 32.81–40.09 | 88.07–102.4 | 1.530–1.741 |
| Replace 5,000 keys (ms) | 3.136–3.457 | — | 5.748–6.267 | 1.125–1.153 |

### Memory cost

| Managed bytes allocated per operation | RadixForge 10.7.0 | PrefixLookup 0.1.17 | KTrie 3.0.1 | .NET Dictionary |
| --- | ---: | ---: | ---: | ---: |
| Retrieve one path | 272 | 0 | 0 | 0 |
| Enumerate 50 paths | 568 | 0 | 128 | — |
| Enumerate 5,000 paths | 872 | 0 | 128 | — |
| Build 50,000 pairs | 9,432,424 | 18,439,136 | 49,368,008 | 1,466,240 |
| Replace 5,000 keys | 782,880 | — | 5,906,144 | 0 |

The allocation table shows median managed bytes allocated during a complete
operation. The prefix rows measure one fully enumerated query. The build
and replacement rows measure the entire batch. A zero means no allocation
at the measurement resolution. Avoid extrapolating to a snapshot API.

For retained memory, each implementation ran in its own fresh process
three times per pass. The source array, strings and resulting index stay
alive. The probe measures the change in `GC.GetTotalMemory` across the build
after forced collections and divides by 50,000. The reported median excludes
the input strings already present before building. It does not measure total
process memory or peak working set.

## What changed since 10.6.0

The next tables compare only RadixForge versions. Both use identical workload
sources. Negative percentages indicate less time. B denotes managed bytes
allocated per measured operation.

| Workload | 10.6.0 | 10.7.0 | Time change | Previous B | Current B |
| --- | ---: | ---: | ---: | ---: | ---: |
| Direct, newest first (ms) | 431.0 | 9.699 | -97.7% | 0 | 0 |
| Direct, oldest first (ms) | 35.03 | 32.88 | -6.1% | 0 | 0 |
| Direct, random order (ms) | 261.7 | 222.8 | -14.9% | 0 | 0 |
| Buffered, newest first (ms) | 467.2 | 19.52 | -95.8% | 2,069,016 | 2,068,736 |
| Buffered, oldest first (ms) | 40.76 | 15.46 | -62.1% | 2,069,016 | 2,068,736 |
| Buffered, random order (ms) | 272.1 | 18.99 | -93.0% | 2,069,016 | 2,613,888 |
| Replace one random ID (µs) | 47.90 | 37.14 | -22.5% | 0 | 0 |
| Match at the start (ns) | 6,262 | 83.52 | -98.7% | 1 | 0 |
| Match at the end (µs) | 5.636 | 5.579 | -1.0% | 1 | 0 |
| Candidates but no match (ms) | 1.875 | 1.930 | +3.0% | 128 | 0 |
| Missing gram after drain (ns) | 2,877 | 14.03 | -99.5% | 0 | 0 |
| ASCII key hit (ns) | 180.2 | 188.9 | +4.9% | 0 | 0 |
| Multilingual key hit (ns) | 354.6 | 185.9 | -47.6% | 0 | 0 |

A buffered drain in random order used about 532 KiB more temporary
memory for the 16,384-ID batch. Direct removal can still shift many
values. Early hits and missing trigrams after a drain saw the biggest
time reductions. The median time increased for ASCII hits and for a
substring with candidates but no match. The run ranges overlap for
both, so neither is a demonstrated improvement.

As a separate check, six fresh processes loaded both versions in
independent .NET assembly load contexts and called the same public
benchmark methods. Each process warmed both versions, then ran 11
four-sample blocks alternating ABBA and BAAB. Each block compares
the mean time for the two calls to each version, with the same number
of operations per sample. The median of the six process medians was
+0.3% for candidates without a match, +0.4% for ASCII and +0.6% for
a last hit. Variability was substantial, especially for the last hit.
These checks support no clear speed change for those three cases.
Multilingual hits and random replacement improved in all six processes.
These [paired checks](benchmarks/10.7.0/paired-checks.csv) are separate
from the BenchmarkDotNet scores above.

### Run means from low to high

| Workload | 10.6.0 | 10.7.0 |
| --- | ---: | ---: |
| Direct, newest first (ms) | 430.6–447.7 | 9.446–12.99 |
| Direct, oldest first (ms) | 34.70–36.90 | 32.85–34.37 |
| Direct, random order (ms) | 240.4–272.8 | 217.6–225.6 |
| Buffered, newest first (ms) | 433.8–490.5 | 14.19–20.75 |
| Buffered, oldest first (ms) | 39.85–46.42 | 13.70–16.81 |
| Buffered, random order (ms) | 244.7–281.2 | 18.32–22.56 |
| Replace one random ID (µs) | 42.83–51.70 | 33.99–44.07 |
| Match at the start (ns) | 6,250–6,569 | 81.43–90.45 |
| Match at the end (µs) | 5.509–5.663 | 5.518–6.242 |
| Candidates but no match (ms) | 1.857–2.060 | 1.766–2.481 |
| Missing gram after drain (ns) | 2,874–2,961 | 13.96–20.19 |
| ASCII key hit (ns) | 168.4–182.1 | 175.9–213.4 |
| Multilingual key hit (ns) | 300.0–452.8 | 181.8–224.6 |

### Workloads and limits

- **Shared key.** Start with 16,384 distinct string values under a single
  key. Supply different string instances with equal contents, then remove
  every value in the specified order. Direct mutation keeps no pending
  edits. Buffered mutation includes automatic replay every 4,096 removals.
  Each run verifies that the index and removal buffer are empty.
- **Random replacement.** At a steady population of 16,384 values under
  one key, remove and add back one seeded random ID. The times are per
  replacement. Arbitrary direct removal can still require linear search
  or shifting the remaining values. Repeated drains can still be quadratic.
  Grouping a replay of q removals at one key with d values takes expected
  O(d + q) work for well-distributed equality hashes. Separate replays can
  revisit surviving values.
- **Substring existence.** Use 262,145 strings and 4,095 temporary entries
  that are removed before timing. The first three substring cases check
  existence. They include a first hit, a last hit and a query whose
  trigrams occur without the full literal. The fourth counts matches of
  an absent trigram. A bounded early check can shorten the first case.
  The full search remains necessary when that check finds no verified hit.
  See the separate [count-versus-scan results](SUBSTRING-INDEX-BENCHMARKS.md)
  for all five count workloads.
- **Ordinal ignore case.** Rotate through 16,384 shuffled string keys.
  ASCII and multilingual keys are measured separately. The non-ASCII BMP
  mapping table is shared across indexes and adds about 16 KiB once used.
  The timing covers warm lookups. Cold initialization is outside the loop.

## Environment and interpretation

- Windows 10 22H2 x64, AMD Ryzen 9 3950X, 16 cores and 32 logical processors
- .NET SDK 10.0.403, runtime 10.0.14 x64, concurrent workstation GC
- BenchmarkDotNet 0.15.8, Release builds, one launch per case per pass,
  three warmups and eight measured iterations
- KTrie 3.0.1, PrefixLookup 0.1.17 and the .NET 10 Dictionary

Each independent pass includes every selected workload. The summary uses
the median of the means BenchmarkDotNet reports after its default outlier
handling. The [CSV](benchmarks/10.7.0/timings.csv) includes all eight
unadjusted workload times per operation, plus the adjusted result samples,
sample count, mean, standard deviation and managed allocation. A blank
result sample indicates that fewer than eight samples contributed to the
reported mean. All CSV times are in nanoseconds. The first 39 rows cover version 10.6.0.
The remaining 120 rows cover the new release and its controls.

Several build, replacement and shared-key removal cases use one batch per
iteration for a repeatable starting state. Some fell below BenchmarkDotNet's
recommended 100 ms minimum. Treat short batches and small differences as
directional. Desktop activity, JIT compilation, GC, text distribution and
API choice all affect the measurements. The test does not measure persistence,
remote calls or concurrent writers.

## Reproduce

Use PowerShell 7.4 or later and the .NET 10 SDK from a clean checkout of
`v10.7.0`. Pick a new output directory. The script builds in Release, runs
the tests, checks adapter equivalence and then times the selected methods.
Use `-ValidateOnly` to check the inputs and selection without timing.

```powershell
./RadixForge.Benchmarks/Measure-Release.ps1 -OutputDirectory ../measure-107 -Runs 3
```

For the version comparison, use a separate checkout of `v10.6.0`. Copy only
the two benchmark files into its benchmark project. The production source
in the earlier checkout must stay unchanged.

```powershell
$older = '../RadixForge-106'
git worktree add --detach $older v10.6.0
foreach ($file in 'IndexLookupBenchmarks.cs', 'SharedKeyRemovalBenchmarks.cs') {
    Copy-Item -LiteralPath "RadixForge.Benchmarks/$file" -Destination "$older/RadixForge.Benchmarks/"
}
./RadixForge.Benchmarks/Measure-Release.ps1 -OutputDirectory ../measure-106 -SourceRoot $older -ChangesOnly -Runs 3
```

The [comparison fixture](RadixForge.Benchmarks/BenchmarkData.cs) defines
the key, value and replacement inputs. The [wider harness](RadixForge.Benchmarks/README.md)
also contains development experiments outside this release comparison.
