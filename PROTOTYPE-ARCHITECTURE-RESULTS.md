# Index Architecture Prototype Results

Date: 2026-08-21

Status: prototype investigation and productionization complete. RadixForge now
uses the selected adaptive byte architecture.

## Decision

Proceed with a **path-compressed adaptive byte radix core** on .NET 10. Keep
key interpretation outside the tree in explicit canonical codecs.

For the default .NET string facade, encode UTF-16 code units in big-endian
order. This preserves all `StringComparer.Ordinal` behavior, including
unpaired surrogates and ordinal ordering. Offer strict UTF-8 only as an
explicit alternative with different semantics.

Do not promote the bitwise Patricia prototype or the specialized character
radix to a second production core. Keep them as benchmark controls. Continue
using `Dictionary<TKey,TValue>` for exact-only InterfaceDB indexes; the radix
core earns its place only where ordered prefixes or encoded ranges are needed.

The selected design was subsequently implemented as the production
`RadixIndex<TKey,TItem>` core with public codecs, multi-value semantics,
concurrency, removal, counts, snapshots, visitors, and buffered mutation.

## What Was Prototyped

- A UTF-16 path-compressed character radix with sorted compact child arrays.
- A path-compressed adaptive byte radix with lazy Node4, Node16, Node48, and
  Node256 child storage.
- A compressed binary Patricia/crit-bit tree over a prefix-free bit encoding.
- Strict UTF-8, exact UTF-16 big-endian, signed `Int32`, and unsigned `UInt32`
  canonical encodings.
- Exact lookup, replacement, removal, prefix count, and direct prefix-value
  traversal for each applicable prototype.

The lazy-child refinement was material. It reduced the UTF-8 byte radix from
184.096 to 128.096 retained bytes per key and the character radix from 173.676
to 133.676 bytes per key. It also improved build and broad-prefix traversal.

## String Results

These are 50,000 distinct, one-value, ordinal string keys. Exact lookup rotates
through 1,000 keys. Prefix workloads return 50 or 5,000 values and compute the
same checksum. Lower is better.

| Implementation | Exact | Prefix 50 | Prefix 5,000 | Build | Build allocation | Retained/key |
|---|---:|---:|---:|---:|---:|---:|
| Current `RadixForge` | 385.24 ns | 7,221.7 ns | 705.421 us | 89.987 ms | 42.34 MB | 887.875 B |
| Path-compressed characters | 243.74 ns | 438.6 ns | 45.852 us | 8.921 ms | 7.83 MB | 133.676 B |
| Adaptive bytes + UTF-8, end to end | 261.87 ns | 480.0 ns | 40.213 us | 8.823 ms | 6.85 MB | 128.096 B |
| Adaptive bytes + UTF-16, end to end | 270.86 ns | 482.7 ns | 40.026 us | 10.273 ms | 7.71 MB | 144.254 B |
| Patricia + UTF-8 | 345.08 ns | 698.8 ns* | 60.965 us* | 13.515 ms | 8.01 MB | 168.003 B |
| PrefixLookup 0.1.17 | 252.59 ns | 896.0 ns | 69.413 us | 29.042 ms | 16.73 MB | 225.585 B |
| KTrie 3.0.1 | 342.73 ns | 6,357.8 ns | 945.947 us | 115.738 ms | 47.08 MB | 924.956 B |
| `Dictionary<string,int>` | 18.54 ns | n/a | n/a | 1.443 ms | 1.40 MB | 29.326 B |

`*` Patricia prefix timings use pre-encoded keys; its exact and build figures
include UTF-8 encoding. The final UTF-16 facade prefix figures include encoding
and allocate no managed memory.

Against the current production tree, the recommended UTF-16 facade was about
30% faster for exact lookup, 15.0 times faster for a 50-result prefix, 17.6
times faster for a 5,000-result prefix, and 8.8 times faster to build. It used
82% less build allocation and 84% less retained memory per key.

Those ratios are an architectural lower bound, not a promise for a production
replacement. The prototypes store one `int` and omit locks, multi-value
storage, overlays, and compaction. Their prefix methods aggregate values
directly, while the current tree, KTrie, and PrefixLookup expose iterators.
This deliberately measures the visitor-style API the production core should
provide; materializing result collections will add unavoidable output cost.

The specialized character radix wins a narrow prefix by roughly 9%, but the
adaptive byte radix wins the broad prefix by roughly 13% and supports every
canonical key type through one engine. That trade is not large enough to
justify maintaining two production tree implementations.

## Why UTF-16 Is the Default String Codec

Strict UTF-8 is compact and was slightly faster on this mostly ASCII dataset,
but it is not an exact replacement for .NET ordinal strings:

- it rejects unpaired UTF-16 surrogates that a .NET `string` may contain;
- UTF-8 lexicographic order follows Unicode scalar order, while ordinal .NET
  comparison follows UTF-16 code-unit order;
- for example, U+10000 sorts before U+E000 under UTF-16 ordinal comparison but
  after U+E000 when their UTF-8 bytes are compared.

Big-endian UTF-16 is injective for every .NET string, preserves string-prefix
boundaries, and has the same lexicographic ordering as
`StringComparer.Ordinal`. The validator now checks these properties, including
the supplementary/BMP boundary and unpaired surrogates.

## Numeric Results

Signed `Int32` values are transformed by flipping the sign bit and writing the
result most-significant byte first. Lexicographic byte order then equals signed
numeric order. A byte prefix describes a power-of-two numeric partition; it is
not a decimal-text prefix.

| Workload | Dictionary | Adaptive byte radix | Patricia | Sorted array | Dictionary scan |
|---|---:|---:|---:|---:|---:|
| Exact hit | 5.031 ns | 44.75 ns | 193.99 ns | n/a | n/a |
| One high-byte partition, about 195 values | n/a | 2.462 us | 3.134 us | 146.55 ns | 50.173 us |
| Build 50,000 keys | 733.2 us | 8.110 ms | 18.104 ms | n/a | n/a |

This confirms that the radix is not a universal collection replacement.
`Dictionary` remains the right exact-lookup control, and a sorted contiguous
array is excellent for immutable range scans. The adaptive radix is useful
when prefix/range partitions and mutation must coexist: it was about 20 times
faster than scanning a dictionary for the measured partition, but about 17
times slower than the pre-sorted array.

## Bit Shifting and .NET 10 JIT Findings

The original bit-shifting idea is technically sound, but an index cannot use a
full 16-bit character or 32-bit integer as one dense branch without creating
an impractical 65,536- or 4,294,967,296-way fanout. The useful radix digit here
is eight bits. Fixed-width values are emitted most-significant byte first, so
each level consumes one meaningful byte and preserves range order.

The disassembly shows that low-level arithmetic is not the bottleneck:

- span equality uses the runtime `SpanHelpers.SequenceEqual` implementation,
  including AVX2 byte comparisons on longer segments;
- division of the Patricia bit index by nine was strength-reduced to a magic
  multiply rather than a hardware divide;
- variable bit extraction used the BMI2 `sarx` instruction.

Patricia won an artificial one-hot-key microbenchmark (30.78 ns versus about
43.3 ns for the radix controls), but lost when 1,000 keys rotated through the
cache: 305.20 ns versus 236.05 ns for pre-encoded string keys, and 193.99 ns
versus 44.75 ns for integer keys. Its node-per-critical-bit pointer chasing and
branch/cache behavior outweighed its cheap shifts. Hand-written IL is therefore
not the next optimization; memory layout and traversal shape matter more.

BenchmarkDotNet could not report code size for the adaptive byte method in
this diagnoser run, so no byte-radix assembly claim is based on missing output.

## Correctness Evidence

The prototype validator differentially checks:

- 10,000 generated strings plus empty, embedded-NUL, accented, Greek, emoji,
  prefix-of-another-key, and invalid-surrogate cases;
- 50,000 signed integers including both extrema and sign boundaries;
- exact hits and misses, replacement, removal, prefix counts, prefix sums, and
  signed integer ordering;
- all benchmark adapter checksums and counts against common expected results.

The standalone package also retains its 78 production correctness and stress
tests. All projects now target only .NET 10.

## Productionization Result

The winning architecture has now been implemented as the production
`RadixIndex<TKey,TItem>` core and placed behind the historical
`RadixIndex<string,TItem>` API. It includes:

- generic values, duplicate/multi-value terminals, and inline one-value
  storage;
- the public `IRadixKeyCodec<TKey>` sizing/encoding contract;
- canonical UTF-16 ordinal/ignore-case, byte, character, and signed/unsigned
  integer codecs;
- iterative path splitting, removal, merging, and pooled visitor traversal;
- Node4/16/48/256 child promotion and demotion;
- exact/prefix counts, snapshots, lazy enumeration, and allocation-free
  direct-mode visitors in measured workloads;
- direct and buffered mutation, compaction, item comparers, concurrency,
  clearing, and disposal;
- 96 correctness and stress tests plus the prototype and competitor validators;
- tracked public API, XML documentation, package validation, and final
  production benchmarks.

The production API measured 304.6 ns exact, 672.5 ns for 50 visited values,
55.72 us for 5,000 values, 12.23 ms to build 50,000 values, and 171.2 retained
bytes per value. Direct prefix visitor rows allocated no managed memory. Full
results and comparison caveats are in `PRODUCTION-BENCHMARKS.md`.

Caller-owned `CopyTo`, key enumeration, range-bound convenience APIs, reverse
InterfaceDB indexing, and frozen layouts are optional post-preview work rather
than release blockers. Exact-only InterfaceDB properties should remain
dictionary-backed.

## Reproduction

Final BenchmarkDotNet reports are under:

- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-final-exact`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-final-prefix`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-final-build`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-final-mutation`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-final-utf16-e2e-prefix`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-final-utf16-e2e-mutation`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-lazy-numeric-build`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-lazy-numeric-range`
- `BenchmarkDotNet.Artifacts/prototype-architecture-2026-08-21-disassembly`

Environment: .NET SDK 10.0.301, .NET 10.0.9 x64 RyuJIT x86-64-v3,
BenchmarkDotNet 0.15.8, Windows 10, AMD Ryzen 9 3950X. Retained-memory values
were recorded in a fresh process for each implementation.
