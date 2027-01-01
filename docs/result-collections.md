# Choosing a result collection in 10.8.0

**Upgrade all callers together.** RadixForge still targets .NET 10. This release removes the five implicit-list signatures. Rebuild applications and dependent libraries that call them. An old binary can fail at runtime if only its RadixForge DLL is replaced.

## Keep duplicates or request distinct results

```csharp
using RadixForge;

using var index = new RadixIndex<string, int>(RadixKeyCodecs.Utf16Ordinal);
index.Add("blue", 7);
index.Add("blue", 7);
index.Add("black", 8);

IReadOnlyList<int> matches = index.FindByPrefix<List<int>>("bl"); // three entries
IReadOnlySet<int> ids = index.FindByPrefix<HashSet<int>>("bl");  // 7 and 8
ISet<int> editable = index.FindExact<HashSet<int>>("blue");
editable.IntersectWith(ids); // changes only this snapshot

var encoded = index.FindByPrefix<HashSet<int>>("blue", encodedPrefixLength: 4);
var range = index.FindInRange<HashSet<int>>(RadixKeyRange.All<string>());

using var text = new AdaptiveGramIndex<int>();
text.Upsert(7, "blue sky");
var hits = text.FindContaining<HashSet<int>>("sky", maxResults: 10);
```

The short forms require a reference type implementing `ICollection<TItem>` with a public parameterless constructor. Use `List<TItem>` wherever the former list behavior is required. A set uses its own equality rules and cannot promise list order. Each query returns the actual collection. Assigning it to a read-only interface restricts the operations available through that variable. It does not freeze the object or clone the items.

## Choose a comparer or custom constructor

```csharp
using var codes = new RadixIndex<string, string>(RadixKeyCodecs.Utf16Ordinal);
codes.Add("a", "red");
codes.Add("ab", "RED");

var colors = codes.FindByPrefix<HashSet<string>>("a",
    static size => new HashSet<string>(size, StringComparer.OrdinalIgnoreCase));
```

All snapshot methods accept a factory after the search input, including after the byte length for the encoded-prefix form. On substring queries the factory precedes the optional limit and cancellation token. A factory can supply a custom collection without a parameterless constructor. Return a fresh, writable, empty collection. A null, read-only or nonempty result causes `InvalidOperationException`. The factory receives the number of visible values before deduplication for radix queries. Substring search supplies a capacity hint to avoid an extra counting pass. A limit counts visible matches before a set merges equal values.

## Costs and concurrency

- For ordinary queries RadixForge writes straight into the result. Buffered removal counts are applied before the destination sees each value. The additions then follow. Setting an explicit item comparer can require sorting. Ordinary lists sort in place. Other destinations can require temporary pooled sorting space to present values in the same order.
- The factory, equality checks and insertion code can run under the index read lock. Keep them short. Avoid reentering, writing to or disposing the same index from these operations. If a callback fails, discard any partially filled collection it retained.
- Prefer count or existence methods for just a number or a yes/no answer. Visitors remain appropriate for side effects, projections and existing buffers. An asynchronous consumer should use an independent snapshot before doing slow work.

## Compiler diagnostics

Omitting the type and factory fails type inference. Choose a concrete collection even when the variable receiving it is typed as an interface. The NuGet package includes two C# build diagnostics.

- **RF0001** catches immediate conversion of a fresh list result to a second list or set. Choose the final result directly and preserve the comparer.
- **RF0002** catches a newly constructed list or set followed by an identity visitor that adds each value and immediately returns the collection. Call the corresponding generic query. This visitor pattern already traverses once. The new call makes the destination explicit and removes the callback from the caller.

The checks leave projections, pre-existing collections and genuine visitor work available. They do not attempt to track arbitrary code across methods.
