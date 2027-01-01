# Numeric and binary key spaces

RadixForge is byte-oriented, not character-only. Built-in codecs support
fixed-width integer types, `char`, `byte[]`, and `ReadOnlyMemory<byte>`.

## Integer keys

```csharp
using RadixForge;

using var ids = new RadixIndex<int, Order>(RadixKeyCodecs.Int32);

ids.Add(int.MinValue, minimumOrder);
ids.Add(-10, negativeOrder);
ids.Add(0, zeroOrder);
ids.Add(42, fortyTwo);
ids.Add(int.MaxValue, maximumOrder);

Order exact = ids.FindExact<List<Order>>(42).Single();
IReadOnlyList<Order> ordered = ids.FindByPrefix<List<Order>>(0, encodedPrefixLength: 0);
```

Signed codecs flip the sign bit and encode the most-significant byte first.
Lexicographic encoded order therefore matches the natural signed integer
order.

## What a numeric prefix means

An integer prefix is a leading-byte partition, not a decimal text prefix:

```csharp
// Int32 encodes to four bytes. Match the partition sharing the first byte.
int count = ids.CountByPrefix(0, encodedPrefixLength: 1);
```

Valid prefix lengths range from zero through the encoded key length. A
zero-byte prefix represents the entire key space. These overloads are useful
for high-byte sharding, hierarchical binary IDs, and composite codecs. They do
not implement arbitrary numeric interval queries.

## Raw bytes

```csharp
using var packets = new RadixIndex<byte[], Packet>(RadixKeyCodecs.ByteArray);

packets.Add([0x01, 0x10, 0xFF], packetA);
packets.Add([0x01, 0x20, 0xAA], packetB);

IReadOnlyList<Packet> group = packets.FindByPrefix<List<Packet>>([0x01]);
```

The index owns the encoded key bytes produced during `Add`; mutating a caller's
`byte[]` after insertion does not move the indexed entry. Query arrays are read
only for the duration of the call.

Use `ReadOnlyMemory<byte>` when your application already represents keys as
memory. A `ReadOnlySpan<byte>` cannot be used as `TKey` because spans are
stack-only types; a custom caller-facing wrapper can still feed memory into an
`IRadixKeyCodec<TKey>`.

## Composite binary keys

Encode the most important partition first. For `(tenant, document)` keys,
writing the tenant as the first four bytes lets this query return one tenant's
documents:

```csharp
IReadOnlyList<Document> tenantDocuments = documents.FindByPrefix<List<Document>>(
    new TenantDocumentKey(tenantId, 0),
    encodedPrefixLength: sizeof(uint));
```

See [Custom codecs](custom-codecs.md) for the complete codec.
