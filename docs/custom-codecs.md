# Custom key codecs

Implement `IRadixKeyCodec<TKey>` when a domain key has a stable canonical byte
representation.

## Composite tenant/document example

```csharp
using System.Buffers.Binary;
using RadixForge;

public readonly record struct TenantDocumentKey(
    uint TenantId,
    uint DocumentId);

public sealed class TenantDocumentCodec
    : IRadixKeyCodec<TenantDocumentKey>
{
    public int GetEncodedLength(TenantDocumentKey key) => 8;

    public int Encode(
        TenantDocumentKey key,
        Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt32BigEndian(
            destination,
            key.TenantId);
        BinaryPrimitives.WriteUInt32BigEndian(
            destination[4..],
            key.DocumentId);
        return 8;
    }
}

using var documents = new RadixIndex<TenantDocumentKey, Document>(
    new TenantDocumentCodec());

documents.Add(new TenantDocumentKey(7, 100), first);
documents.Add(new TenantDocumentKey(7, 101), second);
documents.Add(new TenantDocumentKey(8, 100), third);

IReadOnlyList<Document> tenantSeven = documents.FindByPrefix<List<Document>>(
    new TenantDocumentKey(7, 0),
    encodedPrefixLength: sizeof(uint));
```

## Codec contract

A production codec must satisfy all of these rules:

1. `GetEncodedLength` returns the exact number of bytes `Encode` will write.
2. `Encode` writes exactly that number and returns it.
3. Equal application keys always produce identical bytes.
4. The codec is deterministic and safe for concurrent callers.
5. The byte layout preserves any ordering or prefix relationship the
   application intends to query.
6. The encoded representation does not depend on mutable global state,
   current culture, machine endianness, or process-specific hash codes.

RadixForge checks the reported/written length contract. It cannot prove that
your equality, ordering, or prefix semantics are correct.

## Layout decisions

- Write fixed-width numeric components most-significant byte first.
- Flip the sign bit for signed components when natural signed ordering matters.
- Place the component used for partition queries first.
- Define unambiguous boundaries for variable-length components—use fixed
  widths, escaped terminators, or explicit lengths.
- Version long-lived encoded formats if persisted data or cross-process
  compatibility will depend on them.

## Test a codec as a public contract

At minimum, test:

- equal and unequal keys;
- minimum, zero, and maximum numeric values;
- lexicographic order against expected domain order;
- every supported encoded-prefix length;
- empty and unusually large components;
- concurrent encoding;
- incorrect destination or length behavior where applicable.
