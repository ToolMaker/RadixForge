# RadixForge documentation

RadixForge is a .NET 10 in-memory secondary index for exact, prefix, and
ordered range lookup.
It accepts any key type that can be encoded into a stable byte sequence and can
store multiple values—including duplicate values—under the same key.

## Choose your perspective

| If you are… | Start here |
|---|---|
| Evaluating or installing the package | [Getting started](getting-started.md) |
| Building autocomplete, name lookup, command search, or prefix grouping | [String search](string-search.md) |
| Maintaining indexes over objects owned by another store | [Secondary indexes](secondary-indexes.md) |
| Indexing IDs, network-like partitions, byte paths, or binary identifiers | [Numeric and binary keys](numeric-and-binary-keys.md) |
| Counting or retrieving ordered intervals | [Ordered range search](range-search.md) |
| Supporting a record, tuple, or application-specific key | [Custom codecs](custom-codecs.md) |
| Choosing between immediate and batched mutation | [Mutation and lifecycle](mutation-and-lifecycle.md) |
| Designing safe concurrent and allocation-sensitive queries | [Concurrency and query shapes](concurrency-and-query-shapes.md) |
| Deciding whether RadixForge is the right collection | [Performance and selection](performance-and-selection.md) |
| Looking for a method or overload | [API cheat sheet](api-cheat-sheet.md) |

## Suggested reading paths

For an ordinary application, read **Getting started**, **String search**, and
**Mutation and lifecycle**.

For an InterfaceDB-style secondary-index layer, read **Secondary indexes**,
**Ordered range search**, **Custom codecs**, **Concurrency and query shapes**,
and **Performance and selection**.

For infrastructure and systems code, read **Numeric and binary keys**, **Custom
codecs**, and **Concurrency and query shapes**.

## Important boundaries

RadixForge is not a full-text engine. It intentionally does not provide fuzzy,
contains, tokenized, stemmed, ranked, wildcard, or culture-sensitive search.
It is also not intended to beat `Dictionary<TKey,TValue>` for exact-only,
one-value lookup. Its value is the combination of mutable prefix lookup,
multi-value semantics, typed codecs, prefix/range counts, removal, and
concurrency.
