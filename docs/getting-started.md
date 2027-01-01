# Getting started

## Requirements and installation

**Upgrading from 10.7 or earlier?** [Choose a result collection and rebuild all consumers](result-collections.md).

**Before installing RadixForge 10.8.0**, read the
[RadixForge Source-Available License 2.5](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/LICENSE.txt).

**Compiled binaries.** Section 3A prohibits reverse engineering,
decompiling or disassembling compiled RadixForge binaries, including
modified or embedded copies, and attempts to recover source from them.
Mandatory legal rights remain protected. You may still read, modify,
build and test lawfully obtained source, use the public API and run
ordinary functional and performance tests.

**Visible credit.** Section 4A covers public forks and public offerings
of RadixForge itself, including renamed or repackaged builds. Private forks
and applications that only use the library as a component need no public
RadixForge credit.

One readable credit on the offering's main landing page covers the
website. A footer works. Give credit in each public package or marketplace
listing you control. If the offering uses another product owned by Ernie
Gunning that incorporates RadixForge, a visible credit for that product
also satisfies the RadixForge branding requirement in the same location.
See the [placement guide](https://github.com/ToolMaker/RadixForge/blob/v10.8.0/docs/attribution.md#where-to-display-it).

Required written credits in repository READMEs, distributions and
documentation still name RadixForge and Ernie Gunning. Preserve the
copyright notice and full license. Section 4B allows additional branding
exemptions only by separate written agreement with Ernie Gunning.
Neither credit nor an exemption grants hosting permission.

RadixForge 10.5.0 retains [License 2.4](https://github.com/ToolMaker/RadixForge/blob/v10.5.0/LICENSE.txt).
Earlier releases keep their original terms.

Where the law allows, RadixForge comes without warranties and you cannot
recover damages for failures, including data loss, recovery costs or
downtime. Test with your workload, keep independent backups and verify
recovery. Non-consumer businesses may have to reimburse Ernie Gunning for
certain third-party claims they cause. Sections 5 to 9 explain the limits,
your rights and South African law.

You can embed RadixForge in commercial software, databases and SaaS on
any infrastructure. Offering RadixForge itself as a hosted or managed
indexing service requires a separate written license from Ernie Gunning.

RadixForge 10.8.0 targets .NET 10 (`net10.0`).

```powershell
dotnet add package RadixForge --version 10.8.0
```

The package includes XML documentation and `LICENSE.txt`. You can also
[download the source](https://github.com/ToolMaker/RadixForge/archive/refs/tags/v10.8.0.zip)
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

IReadOnlyList<Customer> exact = index.FindExact<List<Customer>>("Alan Turing");
IReadOnlyList<Customer> prefix = index.FindByPrefix<List<Customer>>("Al");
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
