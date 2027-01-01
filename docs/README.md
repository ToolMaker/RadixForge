# RadixForge documentation

[10.8.0 migration and custom collections](result-collections.md)

RadixForge is a .NET 10 in-memory secondary-index library for exact, prefix,
ordered range, and literal ordinal substring lookup. `RadixIndex` accepts any
key type that can be encoded into stable bytes and stores multiple values under
one key. `AdaptiveGramIndex` associates one searchable string with each stable
item identifier.

## Choose your perspective

| If you are… | Start here |
|---|---|
| Publishing a fork, package or managed service | [Public credit and limited branding exemptions](attribution.md) |
| Evaluating or installing the package | [Getting started](getting-started.md) |
| Building autocomplete, name lookup, command search, or prefix grouping | [String search](string-search.md) |
| Accelerating literal `string.Contains` over a live collection | [Substring search](substring-search.md) |
| Maintaining indexes over objects owned by another store | [Secondary indexes](secondary-indexes.md) |
| Indexing IDs, network-like partitions, byte paths, or binary identifiers | [Numeric and binary keys](numeric-and-binary-keys.md) |
| Counting or retrieving ordered intervals | [Ordered range search](range-search.md) |
| Supporting a record, tuple, or application-specific key | [Custom codecs](custom-codecs.md) |
| Choosing between immediate and batched mutation | [Mutation and lifecycle](mutation-and-lifecycle.md) |
| Designing safe concurrent and allocation-sensitive queries | [Concurrency and query shapes](concurrency-and-query-shapes.md) |
| Deciding whether RadixForge is the right collection | [Performance and selection](performance-and-selection.md) |
| Looking for a method or overload | [API cheat sheet](api-cheat-sheet.md) |

## Suggested reading paths

For an ordinary application, read **Getting started**, then choose **String
search** for prefixes or **Substring search** for contains queries.

For a secondary index, read **Secondary indexes**,
**Ordered range search**, **Custom codecs**, **Concurrency and query shapes**,
and **Performance and selection**.

For infrastructure and systems code, read **Numeric and binary keys**, **Custom
codecs**, and **Concurrency and query shapes**.

## Important boundaries

RadixForge is not a full-text engine. Its contains index is literal and ordinal;
it intentionally does not provide fuzzy, tokenized, stemmed, ranked, wildcard,
or culture-sensitive search. It is also not intended to beat
`Dictionary<TKey,TValue>` for exact-only one-value lookup. Its value is a
focused set of mutable secondary-index query shapes with removal and
concurrency.
