# Adaptive Radix Index Roadmap

Updated: 2026-08-22

## Completed foundation

- [x] Freeze and benchmark the original character-per-node implementation.
- [x] Compare KTrie 3.0.1, PrefixLookup 0.1.17, dictionary, sorted-array, and
  list-scan controls on one dataset.
- [x] Prototype path-compressed character, adaptive-byte, and Patricia trees.
- [x] Inspect .NET 10 JIT behavior for span comparison and bit extraction.
- [x] Select one codec-driven adaptive byte architecture.
- [x] Remove .NET 8 and target .NET 10 only.
- [x] Implement path compression and Node4/16/48/256 adaptive children.
- [x] Add canonical ordinal UTF-16 and order-preserving integer codecs.
- [x] Publish a custom `IRadixKeyCodec<TKey>` contract.
- [x] Add generic, duplicate-capable multi-value terminals.
- [x] Inline the common one-value terminal and promote lazily to a list.
- [x] Add exact/prefix counts, snapshots, lazy enumeration, and visitors.
- [x] Make direct-mode visitors allocation-free in measured workloads.
- [x] Preserve ordinal-ignore-case, surrogate, removal, and ordering behavior
  in the generic production API.
- [x] Add concurrent direct and buffered mutation modes, overlays, compaction,
  pending counts, automatic thresholds, clear, and disposal.
- [x] Replace the old character-per-node implementation with
  `RadixIndex<TKey,TItem>`.
- [x] Pass the original suite plus generic codec/adaptive-radix tests.
- [x] Record final production read, build, memory, and mutation measurements.
- [x] Adopt RadixForge consistently as the package, assembly, namespace,
  solution, project, test, and benchmark identity.
- [x] Remove the obsolete string-only compatibility façade before publication.
- [x] Add task- and audience-oriented Markdown documentation with validated
  examples.

## Release blockers

The remaining owner decision is intentionally not guessed:

- [x] Choose the MIT license for the original 1.x releases.
- [x] Supply the public repository URL and project URL.
- [x] Create the public GitHub repository.

Release preparation:

- [x] Add repository metadata.
- [x] Add license and package license metadata.
- [x] Add GitHub CI for build, tests, pack, validation, and a clean-consumer
  smoke test.
- [ ] Publish the first preview and verify the uploaded package.

## Post-preview candidates

These are useful extensions, not blockers for the core prefix-index package:

- [ ] Add a caller-owned destination/copy API for snapshot-like retrieval
  without creating a new result list.
- [ ] Evaluate a struct-based visitor to remove delegate invocation overhead
  for extreme aggregate workloads.
- [ ] Add explicit longest-prefix-match and stored-key enumeration APIs if
  demand justifies the surface area.
- [ ] Add reverse-key indexing as an opt-in InterfaceDB layer for `EndsWith`;
  do not put two directions into every radix index.
- [ ] Evaluate exact-only dictionary routing in InterfaceDB so radix trees are
  created only for properties that enable prefix behavior.
- [ ] Evaluate unique-value specialization only after InterfaceDB end-to-end
  profiles show value multiplicity is uncommon and terminal overhead matters.
- [ ] Consider additional built-in codecs such as `Guid` only after defining
  and documenting the desired ordering semantics.
- [ ] Re-run competitor comparisons when runtime or package versions change.

## Ordered range proof of concept

- [x] Add inclusive, exclusive, one-sided, and unbounded ART traversal on an
  isolated branch.
- [x] Replace range-count traversal with two subtree order-statistic ranks.
- [x] Compare the current full scan, binary-bounded `SortedList`,
  `SortedSet.GetViewBetween`, packed sorted arrays, and RadixForge on common
  read, build, mutation, allocation, and retained-memory workloads.
- [x] Differentially validate all adapters and both RadixForge mutation modes.
- [ ] Owner decision: merge the RadixForge range API after reviewing
  `RANGE-INDEX-POC.md`.
- [ ] Prototype a packed snapshot plus mutation-delta index inside InterfaceDB
  before selecting the dedicated numeric range-index architecture.

## Explicit non-goals

- Contains, fuzzy, tokenized, stemmed, wildcard, ranked, or linguistic search.
- Replacing `Dictionary` for exact-only one-value lookup.
- A claim that RadixForge is the fastest dedicated range-only collection.
- Culture-sensitive string ordering.
- Persisting data or integrating storage concerns into the collection.

## Acceptance status

- 109 tests pass on .NET 10.
- Release build succeeds with zero warnings and errors.
- The public API baseline is tracked.
- Prototype and competitor checksum validators pass.
- The range validator compares all five implementations over 1,000 randomized
  ranges. The full after-run completed all 167 cases, including all 135
  historical rows.
- Production exact, prefix, build, retained-memory, and mutation results are
  recorded in `PRODUCTION-BENCHMARKS.md`.
- Direct prefix visitors allocate no managed memory in the 50- and
  5,000-result measurements.
- The production tree retains 171.2 bytes per one-value string key, 24% below
  PrefixLookup and 81% below KTrie in the measured dataset.
- The old character-per-node production architecture is no longer active.
