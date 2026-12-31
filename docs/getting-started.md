# Getting started

## Requirements and installation

RadixForge 10.0.0 targets .NET 10 (`net10.0`). You can embed it in
commercial and cloud applications. Offering RadixForge itself as a
hosted indexing service requires a separate written license. See the
[license](https://github.com/ToolMaker/RadixForge/blob/v10.0.0/LICENSE.txt).

```powershell
dotnet add package RadixForge --version 10.0.0
```

The package includes XML documentation and `LICENSE.txt`. You can also
[download the source](https://github.com/ToolMaker/RadixForge/archive/refs/tags/v10.0.0.zip)
and run `dotnet build RadixForge/RadixForge.csproj -c Release` from
the extracted repository with the .NET 10 SDK.

Choose `RadixIndex<TKey,TItem>` for exact, prefix, and ordered range queries.
Choose `AdaptiveGramIndex<TItem>` for literal ordinal contains queries.

## Your first index

Choose a key codec when constructing the index. The codec defines equality,
ordering, and what a prefix means.

```csharp
using RadixForge;

using var index = new RadixIndex<string, Customer>(
    RadixKeyCodecs.Utf16Ordinal);

var ada = new Customer(1, "Ada Lovelace");
var alan = new Customer(2, "Alan Turing");
var grace = new Customer(3, "Grace Hopper");

index.Add(ada.Name, ada);
index.Add(alan.Name, alan);
index.Add(grace.Name, grace);

IReadOnlyList<Customer> exact = index.FindExact("Alan Turing");
IReadOnlyList<Customer> prefix = index.FindByPrefix("Al");
int prefixCount = index.CountByPrefix("Al");

index.Remove(alan.Name, alan);

public sealed record Customer(int Id, string Name);
```

`RadixIndex<TKey,TItem>` is disposable because it owns a lock and strong
references to its indexed values. Keep one index for its useful lifetime and
dispose it when its owner shuts down.

## Core semantics

- `Add` inserts one value; it does not replace an existing value.
- One key may map to many values.
- Adding the same key/value pair twice stores two visible occurrences.
- `Remove(key, value)` removes one matching occurrence.
- `FindExact` and `FindByPrefix` return stable snapshots.
- Counts avoid constructing a result list.
- Prefix ordering follows the encoded key order.
- Null reference-type keys throw `ArgumentNullException`.

## Choosing a string codec

Use `Utf16Ordinal` for case-sensitive .NET ordinal behavior:

```csharp
using var caseSensitive = new RadixIndex<string, int>(
    RadixKeyCodecs.Utf16Ordinal);
```

Use `Utf16OrdinalIgnoreCase` when keys should share the same ordinal-ignore-case
equivalence rules as the .NET runtime:

```csharp
using var ignoreCase = new RadixIndex<string, int>(
    RadixKeyCodecs.Utf16OrdinalIgnoreCase);
```

The ignore-case codec is not culture-sensitive. If your application requires
linguistic collation, accent folding, tokenization, or fuzzy matching, prepare
a separate normalized search key or use a search engine.

## Next steps

- [String search patterns](string-search.md)
- [Literal substring search](substring-search.md)
- [Multi-value secondary indexes](secondary-indexes.md)
- [Query API and concurrency choices](concurrency-and-query-shapes.md)
- [API cheat sheet](api-cheat-sheet.md)
