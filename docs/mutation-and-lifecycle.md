# Mutation, compaction, and lifecycle

RadixForge supports direct and buffered mutation. Direct mode is the default
and the simplest choice for most applications.

## Direct mode

```csharp
using var index = new RadixIndex<string, Customer>(
    RadixKeyCodecs.Utf16Ordinal,
    new RadixIndexOptions
    {
        MutationMode = RadixIndexMutationMode.Direct
    });
```

Adds and removals update the main adaptive radix tree immediately. Pending
counts remain zero and `Compact()` returns the default result. Prefer this mode
unless you need a separate buffer for changes.

One key can have many values. Removal takes the first equal occurrence,
including when distinct objects compare equal. If the frequency cache proves
that a value is unique and it is last, common equality comparers can avoid
the search. Other removals can still search or shift the whole value list.

## Buffered mode

```csharp
using var index = new RadixIndex<string, Customer>(
    RadixKeyCodecs.Utf16Ordinal,
    new RadixIndexOptions
    {
        MutationMode = RadixIndexMutationMode.Buffered,
        AutomaticCompactionThreshold = 20_000
    });
```

Buffered mode maintains:

```text
visible values = main tree - removal tombstones + pending additions
```

Queries always see the visible combined state. `PendingAdditionCount` and
`PendingRemovalCount` expose overlay size. `Compact()` folds both overlays into
the main tree and reports how many additions and removals were applied.
It walks the removal tree first, then the addition tree. Each walk reuses
a key buffer and visits values in the original traversal order.

When one key has at least 128 pending removals, compaction identifies the
matching positions before moving the survivors. Repeated values consume
one matching occurrence at a time. Consecutive removals can use a single
range operation. A mixed group can require a temporary frequency table
and a rented buffer of positions. For a well-distributed equality hash,
one such replay takes expected O(d + q) work for d stored values and q
removals at that key. Separate compactions may revisit the same values.
Keep equality and hash codes stable while values are indexed.

The default automatic threshold is 4,096 pending operations. Set it to zero to
disable automatic compaction and compact explicitly at a boundary controlled
by your application.

## Batch insertion

```csharp
var added = index.AddRange(
    customers.Select(customer => (customer.Name, customer)));
```

`AddRange` enumerates and encodes its complete input before taking the write
lock. Source-enumeration or codec exceptions therefore do not leave a partial
batch. Short keys share pooled blocks of up to 64 KiB. A key larger than
one block gets its own array. The batch can span many blocks. The index
clears pooled key storage before returning it, including on an encoding
failure. The collection still expects stable, well-behaved item comparers.

## Clear and disposal

`Clear()` removes committed values, pending additions, and removal tombstones
while keeping the index reusable.

`Dispose()` is idempotent, clears owned references, and disposes the internal
lock. Later operations throw `ObjectDisposedException`. Do not dispose the
index while another caller is using it or while a lazy enumerator is active.

## Owning the lifecycle

Create an index once per coherent indexed dataset, not once per query. In a
hosted application, let the service that owns the source records also own and
dispose their indexes.
