# String search patterns

RadixForge uses .NET strings as ordered UTF-16 code-unit sequences. It is a
good fit when the query is “equal to this key” or “starts with this prefix.”

`Utf16OrdinalIgnoreCase` shares a bounded cache of 4,096 character mappings
across indexes. The table uses about 16 KiB when first needed. It holds only
individual non-ASCII code units and their verified uppercase equivalents.
It never retains an input string. Two characters can use the same slot.
When that happens the codec checks the original character and recomputes
the mapping on a miss. Supplementary characters and unpaired surrogates
stay on the existing UTF-16 path. The ordinal case-sensitive codec is
unchanged.

## Autocomplete candidates

```csharp
using RadixForge;

using var products = new RadixIndex<string, Product>(
    RadixKeyCodecs.Utf16OrdinalIgnoreCase,
    itemEqualityComparer: ProductIdComparer.Instance);

products.Add("camera", new Product(1, "Camera"));
products.Add("camera bag", new Product(2, "Camera bag"));
products.Add("camping stove", new Product(3, "Camping stove"));

IReadOnlyList<Product> suggestions = products.FindByPrefix<List<Product>>("CAM");

public sealed record Product(int Id, string DisplayName);

public sealed class ProductIdComparer : IEqualityComparer<Product>
{
    public static ProductIdComparer Instance { get; } = new();

    public bool Equals(Product? x, Product? y) => x?.Id == y?.Id;

    public int GetHashCode(Product value) => value.Id;
}
```

RadixForge retrieves candidates; ranking remains an application decision. Sort
or score a small returned candidate set by popularity, recency, or another
business rule.

## Command and symbol lookup

```csharp
using var commands = new RadixIndex<string, Action>(
    RadixKeyCodecs.Utf16OrdinalIgnoreCase);

commands.Add("cache.clear", ClearCache);
commands.Add("cache.compact", CompactCache);
commands.Add("customer.create", CreateCustomer);

IReadOnlyList<Action> cacheCommands = commands.FindByPrefix<List<Action>>("cache.");
```

Hierarchical separators such as `.`, `/`, or `:` have no special treatment;
they are ordinary key characters. This makes command groups, path-like names,
and namespaces natural prefix keys.

## Exact and prefix values can coexist

```csharp
index.Add("cat", exactCat);
index.Add("catalog", catalog);
index.Add("cater", cater);

IReadOnlyList<Item> exact = index.FindExact<List<Item>>("cat");
IReadOnlyList<Item> descendants = index.FindByPrefix<List<Item>>("cat");
```

The exact query returns only values stored at `cat`. The prefix query also
returns values below `catalog` and `cater`.

## Empty prefixes

An empty string is a valid key and prefix:

```csharp
int total = index.CountByPrefix(string.Empty);
IReadOnlyList<Item> all = index.FindByPrefix<List<Item>>(string.Empty);
```

Prefer `Count` when only the total visible value count is needed. A full empty
prefix snapshot necessarily copies every matching value reference.

## What this is not

`FindByPrefix<List<Item>>("term")` does not match `"long term"`, misspellings, word stems,
or arbitrary substrings. For suffix lookup, maintain a separate index over
reversed keys only when the application needs it. For full-text behavior, use
a dedicated search engine.
