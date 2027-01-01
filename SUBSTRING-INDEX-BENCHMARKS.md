# Ordinal substring measurements for RadixForge 10.7.0

## What was measured

Each implementation counts every matching string in a deterministic
100,000-row corpus. `AdaptiveGramIndex<int>.CountContaining` uses an index
built and compacted during setup. The other implementation loops over the
same strings and counts `value.Contains(needle, StringComparison.Ordinal)`.
Both methods return one integer. The validator checks the two answers
against the expected count for every timed query. The measurement
excludes data generation, index construction and compaction.

| Ordinal count | Matches | RadixForge (µs) | Direct scan (µs) |
| --- | ---: | ---: | ---: |
| Rare literal | 1 | 1.859 | 1,052 |
| 1% of rows | 1,000 | 24.55 | 843.3 |
| 9% of rows | 9,000 | 120.5 | 873.3 |
| Broad literal | 100,000 | 1,136 | 1,135 |
| Two code units | 100,000 | 805.8 | 658.6 |

### Variation and allocation

| Query | Index range (µs) | Scan range (µs) | Index allocation (B) | Scan allocation (B) |
| --- | ---: | ---: | ---: | ---: |
| Rare literal | 1.810–2.061 | 974.6–1,245 | 0 | 0 |
| 1% of rows | 24.22–29.36 | 782.2–1,371 | 0 | 0 |
| 9% of rows | 111.7–132.6 | 742.1–1,218 | 0 | 0 |
| Broad literal | 701.3–1,270 | 726.6–1,388 | 0 | 0 |
| Two code units | 617.3–1,013 | 607.6–779.1 | 0 | 0 |

All times are in microseconds per count. The first table uses the median
of three independent BenchmarkDotNet run means. The ranges give the smallest
and largest run means. Allocations are median managed bytes per count.
Small values can reflect pooled scratch or amortized measurement overhead.

## Why the results differ

The corpus uses a different literal on every hundredth row. That leaves
nine rows in each hundred for the separate `ten-percent-token` literal.
The previous table described that query as 10%. The fixture is unchanged
and validation now asserts 9,000 matches.

- `record-00054321` matches one row. A rare trigram rules out most rows
  before the index verifies the full literal.
- `one-percent-token` and `ten-percent-token` match 1,000 and 9,000 rows.
  Both require verification against the original strings.
- Every row contains `record-` and `or`. A query shorter than three UTF-16
  code units scans. Very dense candidates can also switch to a scan.
  Under these conditions a direct loop can be faster.

The one-result shortcut added in 10.7.0 applies to existence checks and
one-result queries. This table counts **all** matches, so those gains do
not apply here. Snapshots also allocate storage for the returned values.

## Reproduce

See the [full release procedure](PRODUCTION-BENCHMARKS.md#reproduce),
[per-run timings](benchmarks/10.7.0/timings.csv),
[benchmark source](RadixForge.Benchmarks/AdaptiveGramIndexBenchmarks.cs)
and [validation](RadixForge.Benchmarks/AdaptiveGramIndexBenchmarkValidator.cs).
To run only the two count implementations from a Release build, use
PowerShell from the repository root.

```powershell
$bench = 'RadixForge.Benchmarks/bin/Release/net10.0/RadixForge.Benchmarks.dll'
dotnet $bench --validate-grams
if ($LASTEXITCODE) { throw 'The count workloads differ.' }
dotnet $bench --filter '*AdaptiveGramIndexBenchmarks.*'
```

### Background

RadixForge 1.1.0 introduced the adaptive trigram design. Packed 48-bit
UTF-16 keys select sparse postings or dense bitmaps. A mutable overlay
and tombstones preserve pending edits until compaction. The architecture
study considered suffix arrays, full-text libraries, FM indexes, signatures,
Roaring, Aho-Corasick and other trigram layouts. Those experiments have
different query contracts and receive no score in this comparison.
